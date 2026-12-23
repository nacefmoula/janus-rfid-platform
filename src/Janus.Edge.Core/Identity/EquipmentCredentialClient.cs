using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Janus.Edge.Upload;

namespace Janus.Edge.Identity;

/// <summary>
/// Demande des identifiants d'un équipement (ADR-012), par la route réelle <c>POST /api/equipment/me/credentials</c> : la première
/// fois avec le jeton de l'enrôlement, puis avec les identifiants en cours. Une réponse perdue ne coupe rien : les précédents restent
/// valables un court délai, et il suffit de recommencer.
/// </summary>
/// <param name="http">Client HTTP (non possédé) ; pour un renouvellement, il présente le certificat en cours.</param>
public sealed class EquipmentCredentialClient(HttpClient http)
{
    private const string Path = "/api/equipment/me/credentials";

    /// <summary>Tire une nouvelle clé, demande son certificat et un nouveau jeton.</summary>
    /// <param name="equipmentCode">Code de l'équipement.</param>
    /// <param name="token">Jeton en cours.</param>
    /// <param name="cancellationToken">Annulation.</param>
    /// <exception cref="EdgePlatformUnavailableException">Réseau ou plateforme indisponible : à recommencer.</exception>
    /// <exception cref="EdgePlatformException">Demande refusée, ou certificat qui n'est pas celui de la clé demandée.</exception>
    public async Task<EquipmentIdentity> RequestAsync(string equipmentCode, string token, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(equipmentCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        var (key, certificateRequest) = EquipmentIdentity.NewRequest(equipmentCode);
        using (key)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(Path, UriKind.Relative))
            {
                Content = JsonContent.Create(new RequestBody(certificateRequest), options: PlatformHttp.Json)
            };
            var body = await PlatformHttp.SendAsync(http, request, token,
                content => content.ReadFromJsonAsync<ResultBody>(PlatformHttp.Json, cancellationToken), cancellationToken).ConfigureAwait(false);
            if (body.Token is not { Length: > 0 } issued || body.Certificate is not { Length: > 0 } certificate || body.ListsPublicKey is not { Length: > 0 } listsKey)
                throw new EdgePlatformException("The answer of the platform is incomplete.");
            return new EquipmentIdentity(issued, body.TokenExpiresAt, Bind(certificate, key), listsKey);
        }
    }

    // Un certificat d'une autre clé ne servirait à rien : il est refusé ici, avant d'oublier les identifiants en cours.
    private static X509Certificate2 Bind(string certificatePem, ECDsa key)
    {
        try
        {
            using var certificate = X509Certificate2.CreateFromPem(certificatePem);
            using var bound = certificate.CopyWithPrivateKey(key);
            return X509CertificateLoader.LoadPkcs12(bound.Export(X509ContentType.Pkcs12), password: null);
        }
        catch (Exception ex) when (ex is ArgumentException or CryptographicException)
        {
            throw new EdgePlatformException("The certificate received does not match the key of this equipment.", ex);
        }
    }

    private sealed record RequestBody(string CertificateRequest);

    private sealed record ResultBody(string? Token, DateTimeOffset TokenExpiresAt, string? Certificate, string? ListsPublicKey);
}
