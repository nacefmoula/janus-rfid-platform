using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Options;

namespace Janus.Api.Security;

/// <summary>
/// Certificat client prouvé par l'équipement pendant la connexion TLS (ADR-012). Il vient de la connexion elle-même si l'API termine
/// TLS, sinon de l'en-tête que le proxy de confiance ajoute après avoir vérifié la chaîne. L'en-tête est retiré de toute requête :
/// venu d'ailleurs, il ne compte pas (RFC 9440, §4).
/// </summary>
public static class ClientCertificate
{
    /// <summary>En-tête du proxy : certificat PEM encodé pour une adresse (<c>$ssl_client_escaped_cert</c> de nginx).</summary>
    public const string HeaderName = "X-Janus-Client-Certificate";

    private const string ItemKey = "JanusClientCertificate";
    private const string Unreadable = "UNREADABLE";

    /// <summary>
    /// Relève le certificat avant que ForwardedHeaders ne remplace l'adresse du proxy par celle du client. À appeler juste avant lui.
    /// </summary>
    public static IApplicationBuilder UseJanusClientCertificate(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var proxies = app.ApplicationServices.GetRequiredService<IOptions<ForwardedHeadersOptions>>().Value;
        return app.Use((context, next) =>
        {
            var header = context.Request.Headers[HeaderName].ToString();
            context.Request.Headers.Remove(HeaderName);
            if (context.Connection.ClientCertificate is { } direct)
                context.Items[ItemKey] = EquipmentCertificateAuthority.ThumbprintOf(direct);
            else if (header.Length > 0 && IsTrusted(context.Connection.RemoteIpAddress, proxies))
                context.Items[ItemKey] = Read(header);
            return next(context);
        });
    }

    /// <summary>Empreinte SHA-256 du certificat présenté ; null sans certificat.</summary>
    public static string? ThumbprintOf(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Items[ItemKey] as string;
    }

    private static bool IsTrusted(IPAddress? peer, ForwardedHeadersOptions proxies)
    {
        if (peer is null)
            return false;
        var address = peer.IsIPv4MappedToIPv6 ? peer.MapToIPv4() : peer;
        return proxies.KnownProxies.Contains(address) || proxies.KnownIPNetworks.Any(network => network.Contains(address));
    }

    // Un certificat illisible reste un certificat présenté : il ne sera celui d'aucun équipement.
    private static string Read(string header)
    {
        try
        {
            using var certificate = X509Certificate2.CreateFromPem(Uri.UnescapeDataString(header));
            return EquipmentCertificateAuthority.ThumbprintOf(certificate);
        }
        catch (Exception ex) when (ex is ArgumentException or CryptographicException)
        {
            return Unreadable;
        }
    }
}
