using System.Globalization;
using Janus.Domain.OnlineSales;
using Janus.Domain.Passes;

namespace Janus.Api.Configuration;

/// <summary>Réglages de la vente en ligne et des titres numériques (ADR-017 à ADR-019), lus et vérifiés au démarrage.</summary>
/// <param name="OrganizationCode">Société qui vend en ligne ; null : la vente en ligne est fermée.</param>
/// <param name="PublicUrl">Adresse du site, où le prestataire renvoie le voyageur.</param>
/// <param name="PassSigningKeyPath">Clé privée ECDSA P-256 qui signe les titres (PEM) ; null : clé publique de développement.</param>
/// <param name="PassHours">Durée de validité d'un titre gardé dans un téléphone.</param>
/// <param name="ExplicitModelPath">Modèle de contenu explicite ; null : toute photo attend un agent.</param>
/// <param name="PaymentProvider">Prestataire (<see cref="PaymentProviders"/>).</param>
/// <param name="FlouciPublicKey">Clé publique du compte marchand.</param>
/// <param name="FlouciPrivateKey">Clé privée du compte marchand.</param>
/// <param name="FlouciUrl">Adresse de l'API du prestataire.</param>
public sealed record OnlineSalesSettings(
    string? OrganizationCode, Uri PublicUrl, string? PassSigningKeyPath, int PassHours, string? ExplicitModelPath, string PaymentProvider,
    string? FlouciPublicKey, string? FlouciPrivateKey, Uri FlouciUrl)
{
    /// <summary>La vente en ligne est-elle ouverte ?</summary>
    public bool Enabled => OrganizationCode is not null;

    /// <summary>Ne jamais écrire les clés dans un journal.</summary>
    public override string ToString() => $"{nameof(OnlineSalesSettings)} {{ {OrganizationCode}, {PaymentProvider} }}";
}

/// <summary>Lecture fail-fast de la vente en ligne.</summary>
public static class OnlineSalesConfiguration
{
    /// <summary>Emplacement du modèle de contenu explicite dans l'image du serveur.</summary>
    public const string DefaultExplicitModel = "models/open-nsfw.onnx";

    private const string Section = "OnlineSales";

    /// <summary>
    /// Lit les réglages. Hors Development, la vente en ligne exige une clé de signature à elle, une adresse en HTTPS et un vrai
    /// prestataire : le simulateur délivrerait des titres gratuits.
    /// </summary>
    public static OnlineSalesSettings Read(IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);
        var isDev = environment.IsDevelopment();
        var organization = Text(configuration, "OrganizationCode")?.ToUpperInvariant();
        var provider = Text(configuration, "PaymentProvider")?.ToUpperInvariant() ?? PaymentProviders.Simulated;
        if (!PaymentProviders.All.Contains(provider))
            throw Error("PaymentProvider", $"must be one of: {string.Join(", ", PaymentProviders.All)}");
        var url = ReadUrl(configuration, "PublicUrl", "http://localhost:4200", httpsOnly: !isDev && organization is not null);
        var flouciUrl = ReadUrl(configuration, "Flouci:Url", "https://developers.flouci.com", httpsOnly: !isDev);
        var signingKey = ReadPath(configuration, "PassSigningKeyPath");
        var (publicKey, privateKey) = (Text(configuration, "Flouci:PublicKey"), Text(configuration, "Flouci:PrivateKey"));
        if (organization is not null)
        {
            if (!isDev && provider == PaymentProviders.Simulated)
                throw Error("PaymentProvider", "cannot be SIMULATED in non-development environments");
            if (!isDev && signingKey is null)
                throw Error("PassSigningKeyPath", "must name a PEM file in non-development environments");
            if (provider == PaymentProviders.Flouci && (publicKey is null || privateKey is null))
                throw Error("Flouci:PublicKey", "and 'OnlineSales:Flouci:PrivateKey' are required with this provider");
        }
        var bundled = Path.Combine(AppContext.BaseDirectory, DefaultExplicitModel);
        return new OnlineSalesSettings(organization, url, signingKey, ReadHours(configuration),
            ReadPath(configuration, "ExplicitModelPath") ?? (File.Exists(bundled) ? bundled : null), provider, publicKey, privateKey, flouciUrl);
    }

    private static string? Text(IConfiguration configuration, string name) => configuration[$"{Section}:{name}"]?.Trim() is { Length: > 0 } text ? text : null;

    private static string? ReadPath(IConfiguration configuration, string name) =>
        Text(configuration, name) is not { } path ? null
        : File.Exists(path) ? path
        : throw Error(name, "names a file that does not exist or cannot be read");

    private static Uri ReadUrl(IConfiguration configuration, string name, string defaultValue, bool httpsOnly) =>
        Uri.TryCreate(Text(configuration, name) ?? defaultValue, UriKind.Absolute, out var url) && (url.Scheme == Uri.UriSchemeHttps || (!httpsOnly && url.Scheme == Uri.UriSchemeHttp))
            ? url
            : throw Error(name, "must be an absolute HTTPS address");

    private static int ReadHours(IConfiguration configuration)
    {
        if (Text(configuration, "PassHours") is not { } text)
            return PassCredentialRules.DefaultMobileHours;
        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var hours) && hours is >= 1 and <= PassCredentialRules.MaxMobileHours
            ? hours
            : throw Error("PassHours", $"must be an integer between 1 and {PassCredentialRules.MaxMobileHours}");
    }

    private static InvalidOperationException Error(string name, string problem) => new($"Configuration error: '{Section}:{name}' {problem}.");
}
