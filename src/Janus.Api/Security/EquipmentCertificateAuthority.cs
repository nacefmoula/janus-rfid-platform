using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Janus.Api.Configuration;

namespace Janus.Api.Security;

/// <summary>Certificat client émis à un équipement.</summary>
/// <param name="Pem">Certificat, au format PEM.</param>
/// <param name="Thumbprint">Empreinte SHA-256, en hexadécimal majuscule.</param>
/// <param name="SerialNumber">Numéro de série, en hexadécimal.</param>
/// <param name="NotAfter">Fin de validité.</param>
public sealed record IssuedCertificate(string Pem, string Thumbprint, string SerialNumber, DateTimeOffset NotAfter);

/// <summary>
/// Autorité des équipements (ADR-012) : une autorité privée, qui ne signe que des certificats clients de bornes et de guichets.
/// L'équipement garde sa clé privée et n'envoie qu'une demande signée (PKCS#10) ; rien de ce que la demande contient n'est repris,
/// sauf la clé publique : le nom vient de l'enrôlement, les usages et les dates viennent d'ici.
/// </summary>
public sealed class EquipmentCertificateAuthority : IDisposable
{
    /// <summary>Longueur maximale d'une demande de certificat (une demande P-256 fait moins de 600 caractères).</summary>
    public const int MaxRequestLength = 4096;

    private const string ClientAuthenticationOid = "1.3.6.1.5.5.7.3.2";
    private const string P256Oid = "1.2.840.10045.3.1.7";
    private const int SerialBytes = 16;

    /// <summary>Avance donnée au début de validité : l'horloge d'une borne peut retarder.</summary>
    private static readonly TimeSpan ClockSkew = TimeSpan.FromMinutes(5);

    private readonly X509Certificate2 _authority;
    private readonly ECDsa _key;
    private readonly int _lifetimeDays;

    /// <summary>Charge l'autorité ; en Development et sans fichier, en crée une qui vit le temps du processus.</summary>
    /// <exception cref="InvalidOperationException">Fichier illisible, clé d'un autre type ou certificat qui n'est pas celui d'une autorité.</exception>
    public EquipmentCertificateAuthority(EquipmentTlsSettings settings, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _lifetimeDays = settings.CertificateLifetimeDays;
        (_authority, _key) = settings is { AuthorityCertificatePath: { } certificate, AuthorityKeyPath: { } key }
            ? Load(certificate, key)
            : Create(timeProvider.GetUtcNow());
    }

    /// <summary>Certificat de l'autorité, au format PEM (public).</summary>
    public string AuthorityPem => _authority.ExportCertificatePem();

    /// <summary>
    /// Signe le certificat d'un équipement. Faux si la demande est illisible, n'est pas signée par la clé qu'elle contient, ou si
    /// cette clé n'est pas une clé ECDSA P-256.
    /// </summary>
    public bool TryIssue(string? requestPem, string equipmentCode, string organizationCode, DateTimeOffset now, [NotNullWhen(true)] out IssuedCertificate? issued)
    {
        issued = null;
        if (ReadPublicKey(requestPem) is not { } publicKey)
            return false;

        var subject = new X500DistinguishedNameBuilder();
        subject.AddCommonName(equipmentCode);
        subject.AddOrganizationName(organizationCode);
        var request = new CertificateRequest(subject.Build(), publicKey, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(certificateAuthority: false, hasPathLengthConstraint: false, 0, critical: true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, critical: true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid(ClientAuthenticationOid)], critical: true));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(publicKey, critical: false));
        request.CertificateExtensions.Add(X509AuthorityKeyIdentifierExtension.CreateFromCertificate(_authority, includeKeyIdentifier: true, includeIssuerAndSerial: false));

        // Un certificat ne survit pas à l'autorité qui l'a signé, et ses dates sont écrites à la seconde.
        var notAfter = Seconds(Min(now.AddDays(_lifetimeDays), _authority.NotAfter));
        var notBefore = Seconds(Max(now - ClockSkew, _authority.NotBefore));
        if (notAfter <= notBefore)
            throw new InvalidOperationException("The equipment authority has expired: renew it before issuing certificates.");
        using var certificate = request.Create(_authority.SubjectName, X509SignatureGenerator.CreateForECDsa(_key), notBefore, notAfter, NewSerial());
        issued = new IssuedCertificate(certificate.ExportCertificatePem(), ThumbprintOf(certificate), certificate.SerialNumber, notAfter);
        return true;
    }

    /// <summary>Empreinte SHA-256 d'un certificat, au format enregistré.</summary>
    public static string ThumbprintOf(X509Certificate2 certificate)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        return certificate.GetCertHashString(HashAlgorithmName.SHA256);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _authority.Dispose();
        _key.Dispose();
    }

    private static PublicKey? ReadPublicKey(string? requestPem)
    {
        if (string.IsNullOrWhiteSpace(requestPem) || requestPem.Length > MaxRequestLength)
            return null;
        try
        {
            // La signature de la demande est vérifiée ici : elle prouve que l'équipement détient la clé privée.
            var request = CertificateRequest.LoadSigningRequestPem(requestPem, HashAlgorithmName.SHA256);
            using var key = request.PublicKey.GetECDsaPublicKey();
            return key?.ExportParameters(includePrivateParameters: false).Curve.Oid.Value == P256Oid ? request.PublicKey : null;
        }
        catch (Exception ex) when (ex is ArgumentException or CryptographicException or NotSupportedException)
        {
            return null;
        }
    }

    private static (X509Certificate2 Authority, ECDsa Key) Load(string certificatePath, string keyPath)
    {
        var key = ReadKey(keyPath, "EquipmentTls:AuthorityKeyPath");
        try
        {
            var authority = X509CertificateLoader.LoadCertificateFromFile(certificatePath);
            using var publicKey = authority.GetECDsaPublicKey();
            var isAuthority = authority.Extensions.OfType<X509BasicConstraintsExtension>().Any(e => e.CertificateAuthority);
            var isIdentified = authority.Extensions.OfType<X509SubjectKeyIdentifierExtension>().Any();
            if (!isAuthority || !isIdentified || publicKey is null || !publicKey.ExportSubjectPublicKeyInfo().AsSpan().SequenceEqual(key.ExportSubjectPublicKeyInfo()))
                throw new InvalidOperationException("Configuration error: 'EquipmentTls:AuthorityCertificatePath' must be the certificate of an ECDSA authority (with a subject key identifier), and 'EquipmentTls:AuthorityKeyPath' its private key.");
            return (authority, key);
        }
        catch (CryptographicException ex)
        {
            throw new InvalidOperationException("Configuration error: 'EquipmentTls:AuthorityCertificatePath' is not a readable certificate.", ex);
        }
    }

    /// <summary>Lit une clé privée ECDSA au format PEM.</summary>
    internal static ECDsa ReadKey(string path, string settingName)
    {
        var key = ECDsa.Create();
        try
        {
            key.ImportFromPem(File.ReadAllText(path));
            return key;
        }
        catch (Exception ex) when (ex is ArgumentException or CryptographicException or IOException or UnauthorizedAccessException)
        {
            key.Dispose();
            throw new InvalidOperationException($"Configuration error: '{settingName}' must be a readable, unencrypted ECDSA private key in PEM format.", ex);
        }
    }

    private static (X509Certificate2 Authority, ECDsa Key) Create(DateTimeOffset now)
    {
        var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=Janus equipment (development only)", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(certificateAuthority: true, hasPathLengthConstraint: true, 0, critical: true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, critical: true));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, critical: false));
        using var selfSigned = request.CreateSelfSigned(now.AddYears(-10), now.AddYears(20));
        return (X509CertificateLoader.LoadCertificate(selfSigned.RawData), key);
    }

    // Un numéro de série est un entier positif : le premier bit est mis à zéro, et le premier octet n'est jamais nul.
    private static byte[] NewSerial()
    {
        var serial = RandomNumberGenerator.GetBytes(SerialBytes);
        serial[0] = (byte)((serial[0] & 0x7F) | 0x40);
        return serial;
    }

    private static DateTimeOffset Seconds(DateTimeOffset at) => DateTimeOffset.FromUnixTimeSeconds(at.ToUnixTimeSeconds());

    private static DateTimeOffset Min(DateTimeOffset a, DateTimeOffset b) => a < b ? a : b;

    private static DateTimeOffset Max(DateTimeOffset a, DateTimeOffset b) => a > b ? a : b;
}
