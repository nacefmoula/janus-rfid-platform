using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

namespace Janus.Edge.Identity;

/// <summary>
/// Identité d'un équipement (ADR-012) : son jeton, son certificat client avec la clé privée qu'il a tirée lui-même, et la clé qui
/// signe les listes. La clé privée ne quitte jamais l'équipement ; sur du matériel réel, elle vit dans son module de sécurité.
/// </summary>
public sealed class EquipmentIdentity : IDisposable
{
    /// <summary>Crée l'identité.</summary>
    /// <param name="token">Jeton qui va avec le certificat.</param>
    /// <param name="tokenExpiresAt">Fin de validité du jeton.</param>
    /// <param name="certificate">Certificat client, avec sa clé privée (possédé par l'identité).</param>
    /// <param name="listsPublicKey">Clé publique qui signe les listes.</param>
    /// <param name="lastSequence">Dernier passage de cet équipement reçu par la plateforme.</param>
    public EquipmentIdentity(string token, DateTimeOffset tokenExpiresAt, X509Certificate2 certificate, string listsPublicKey, long lastSequence = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        ArgumentNullException.ThrowIfNull(certificate);
        ArgumentException.ThrowIfNullOrWhiteSpace(listsPublicKey);
        Token = token;
        TokenExpiresAt = tokenExpiresAt;
        Certificate = certificate;
        ListsPublicKey = listsPublicKey;
        LastSequence = Math.Max(0, lastSequence);
    }

    /// <summary>Jeton de l'équipement.</summary>
    public string Token { get; }
    /// <summary>Fin de validité du jeton.</summary>
    public DateTimeOffset TokenExpiresAt { get; }
    /// <summary>Certificat client, avec sa clé privée.</summary>
    public X509Certificate2 Certificate { get; }
    /// <summary>Clé publique qui signe les listes.</summary>
    public string ListsPublicKey { get; }
    /// <summary>
    /// Dernier passage reçu par la plateforme au moment où ces identifiants ont été donnés : avec un disque neuf, la suite de la borne
    /// reprend après lui, et un passage manquant se voit encore.
    /// </summary>
    public long LastSequence { get; }

    /// <summary>Fin de validité de l'identité : celle du jeton ou du certificat, la plus proche.</summary>
    public DateTimeOffset ExpiresAt
    {
        get
        {
            var certificateEnd = new DateTimeOffset(Certificate.NotAfter.ToUniversalTime(), TimeSpan.Zero);
            return certificateEnd < TokenExpiresAt ? certificateEnd : TokenExpiresAt;
        }
    }

    /// <summary>Date à partir de laquelle l'équipement demande son renouvellement : aux deux tiers de la vie du plus court des deux.</summary>
    public DateTimeOffset RenewFrom
    {
        get
        {
            var start = new DateTimeOffset(Certificate.NotBefore.ToUniversalTime(), TimeSpan.Zero);
            return start + (ExpiresAt - start) * 2 / 3;
        }
    }

    /// <summary>
    /// Document à garder pour le prochain démarrage. Il contient la clé privée et le jeton : il ne va que dans un fichier lisible par
    /// le seul compte de l'équipement.
    /// </summary>
    public string Export()
    {
        using var key = Certificate.GetECDsaPrivateKey() ?? throw new CryptographicException("The equipment certificate has no private key.");
        return JsonSerializer.Serialize(new Document(Token, TokenExpiresAt, Certificate.ExportCertificatePem(), key.ExportPkcs8PrivateKeyPem(), ListsPublicKey, LastSequence), Json);
    }

    /// <summary>Relit un document écrit par <see cref="Export"/>.</summary>
    /// <exception cref="CryptographicException">Document illisible ou incomplet.</exception>
    public static EquipmentIdentity Import(string document)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(document);
        try
        {
            var content = JsonSerializer.Deserialize<Document>(document, Json) ?? throw new CryptographicException("The equipment identity is empty.");
            using var pem = X509Certificate2.CreateFromPem(content.Certificate, content.PrivateKey);
            return new EquipmentIdentity(content.Token, content.TokenExpiresAt, WithPersistedKey(pem), content.ListsPublicKey, content.LastSequence);
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            throw new CryptographicException("The equipment identity cannot be read.", ex);
        }
    }

    // SChannel (Windows) ne présente pas un certificat dont la clé n'existe qu'en mémoire : le passage par PKCS#12 la range.
    internal static X509Certificate2 WithPersistedKey(X509Certificate2 certificate) =>
        X509CertificateLoader.LoadPkcs12(certificate.Export(X509ContentType.Pkcs12), password: null, X509KeyStorageFlags.Exportable);

    /// <summary>
    /// Connexion HTTP d'un équipement : TLS 1.2 ou 1.3, certificat client présenté, et serveur accepté seulement si son certificat
    /// vient de l'autorité donnée.
    /// </summary>
    /// <param name="identity">Identité ; null avant le premier certificat.</param>
    /// <param name="serverAuthority">Autorité du serveur, installée avec le logiciel ; null : autorités du système.</param>
    public static SocketsHttpHandler CreateHandler(EquipmentIdentity? identity, X509Certificate2? serverAuthority)
    {
        var options = new SslClientAuthenticationOptions
        {
            EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
            CertificateRevocationCheckMode = X509RevocationMode.NoCheck
        };
        if (identity is not null)
            options.ClientCertificates = [identity.Certificate];
        if (serverAuthority is not null)
        {
            options.CertificateChainPolicy = new X509ChainPolicy
            {
                TrustMode = X509ChainTrustMode.CustomRootTrust,
                RevocationMode = X509RevocationMode.NoCheck
            };
            options.CertificateChainPolicy.CustomTrustStore.Add(serverAuthority);
        }
        // Une redirection n'est jamais suivie : elle emporterait le jeton ailleurs.
        return new SocketsHttpHandler { SslOptions = options, AllowAutoRedirect = false, UseCookies = false };
    }

    /// <summary>Tire une clé et prépare la demande de certificat. Le nom est donné pour information : l'autorité écrit le sien.</summary>
    internal static (ECDsa Key, string RequestPem) NewRequest(string name)
    {
        var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var subject = new X500DistinguishedNameBuilder();
        subject.AddCommonName(name);
        return (key, new CertificateRequest(subject.Build(), key, HashAlgorithmName.SHA256).CreateSigningRequestPem());
    }

    /// <inheritdoc />
    public void Dispose() => Certificate.Dispose();

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true };

    private sealed record Document(string Token, DateTimeOffset TokenExpiresAt, string Certificate, string PrivateKey, string ListsPublicKey, long LastSequence = 0);
}
