using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Janus.Domain.Passes;
using Janus.Domain.Sales;
using Janus.Domain.Subscriptions;

namespace Janus.Domain.EdgeSync;

/// <summary>
/// Contenu des listes d'une borne (ADR-012, ADR-010 §7.2) : un instantané complet, sans solde, sans prix et sans nom.
/// </summary>
/// <param name="Organization">Code de la société : une borne refuse les listes d'une autre.</param>
/// <param name="Version">Version, toujours croissante : une borne refuse de revenir en arrière.</param>
/// <param name="IssuedAt">Émission, en secondes depuis 1970.</param>
/// <param name="Cards">Cartes en opposition.</param>
/// <param name="Equipment">Équipements révoqués.</param>
/// <param name="Holidays">Jours fériés de la société (yyyy-MM-dd).</param>
/// <param name="TimeZone">Fuseau de la journée de service (IANA).</param>
/// <param name="ServiceDayEndMinutes">Fin de la journée de service, en minutes après minuit.</param>
public sealed record EquipmentLists(
    string Organization,
    long Version,
    long IssuedAt,
    IReadOnlyList<string> Cards,
    IReadOnlyList<string> Equipment,
    IReadOnlyList<string> Holidays,
    string TimeZone,
    int ServiceDayEndMinutes)
{
    /// <summary>Clés publiques des titres numériques (ADR-022) ; vide si la plateforme n'en signe pas.</summary>
    public IReadOnlyList<string> PassKeys { get; init; } = [];

    /// <summary>Supports de titres numériques bloqués.</summary>
    public IReadOnlyList<string> BlockedPasses { get; init; } = [];

    /// <summary>Listes au format de la règle de validation.</summary>
    public SubscriptionLists ToSubscriptionLists() => new(
        Version, DateTimeOffset.FromUnixTimeSeconds(IssuedAt), Cards, Equipment,
        new HolidayCalendar(Holidays.Select(day => DateOnly.ParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture))));

    /// <summary>De quoi vérifier un titre numérique sans réseau.</summary>
    public PassInspectionMaterial ToPassMaterial() => new(
        Organization, PassKeys, BlockedPasses.ToHashSet(StringComparer.Ordinal), ToSubscriptionLists().Holidays, ToServiceDayClock());

    /// <summary>Journée de service de la société.</summary>
    public ServiceDayClock ToServiceDayClock() => ServiceDayClock.Create(TimeZone, TimeSpan.FromMinutes(ServiceDayEndMinutes));
}

/// <summary>Refus de listes par une borne : elle garde celles qu'elle a.</summary>
public sealed class SignedListsException : Exception
{
    /// <summary>Crée l'exception.</summary>
    public SignedListsException() { }
    /// <summary>Crée l'exception avec un message.</summary>
    public SignedListsException(string message) : base(message) { }
    /// <summary>Crée l'exception avec un message et une cause.</summary>
    public SignedListsException(string message, Exception innerException) : base(message, innerException) { }

    /// <summary>Raison du refus.</summary>
    public SignedListsRefusal Refusal { get; init; }
}

/// <summary>Ce qui a fait refuser des listes : la suite n'est pas la même.</summary>
public enum SignedListsRefusal
{
    /// <summary>Document illisible ou mal formé.</summary>
    Unreadable = 0,
    /// <summary>Signature d'une autre clé : la plateforme en a changé, ou ce n'est pas elle. De nouveaux identifiants apportent sa clé.</summary>
    Signature,
    /// <summary>Listes d'une autre société.</summary>
    Organization,
    /// <summary>Plus anciennes que celles en service.</summary>
    Older,
    /// <summary>Émises dans le futur : l'horloge de la borne retarde.</summary>
    Clock
}

/// <summary>
/// Signature des listes : JWS compact (RFC 7515), ES256, avec un en-tête fixe. L'algorithme n'est jamais lu dans le document : une
/// borne n'accepte que cet en-tête, à l'octet près.
/// </summary>
public static class SignedLists
{
    /// <summary>Avance d'horloge acceptée entre la plateforme et une borne.</summary>
    public static readonly TimeSpan ClockTolerance = TimeSpan.FromMinutes(5);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly string Header = Base64Url.EncodeToString("""{"alg":"ES256","typ":"janus-lists"}"""u8);

    /// <summary>Signe des listes.</summary>
    public static string Sign(EquipmentLists lists, ECDsa key)
    {
        ArgumentNullException.ThrowIfNull(lists);
        ArgumentNullException.ThrowIfNull(key);
        var signed = $"{Header}.{Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(lists, Json))}";
        return $"{signed}.{Base64Url.EncodeToString(key.SignData(Encoding.ASCII.GetBytes(signed), HashAlgorithmName.SHA256))}";
    }

    /// <summary>Ouvre des listes reçues : signature, société, version et heure d'émission.</summary>
    /// <param name="document">Document reçu.</param>
    /// <param name="publicKey">Clé publique de la plateforme (SubjectPublicKeyInfo en base64), connue de la borne.</param>
    /// <param name="organization">Société de la borne.</param>
    /// <param name="lastVersion">Dernière version acceptée par la borne.</param>
    /// <param name="now">Heure de la borne.</param>
    /// <exception cref="SignedListsException">Listes refusées.</exception>
    public static EquipmentLists Open(string document, string publicKey, string organization, long lastVersion, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(document);
        var parts = document.Split('.');
        if (parts.Length != 3 || !string.Equals(parts[0], Header, StringComparison.Ordinal))
            throw new SignedListsException("The lists are not in the expected signed format.");
        using var key = SaleJournalKeys.Import(publicKey) ?? throw new SignedListsException("The platform key of this terminal is not a P-256 public key.");
        var lists = Read(parts, key);
        if (!string.Equals(lists.Organization, organization, StringComparison.Ordinal))
            throw new SignedListsException("These lists belong to another organization.") { Refusal = SignedListsRefusal.Organization };
        if (lists.Version < lastVersion)
            throw new SignedListsException("These lists are older than the ones already applied.") { Refusal = SignedListsRefusal.Older };
        if (lists.IssuedAt > (now + ClockTolerance).ToUnixTimeSeconds())
            throw new SignedListsException("These lists were issued in the future: check the clock of the terminal.") { Refusal = SignedListsRefusal.Clock };
        return lists;
    }

    private static EquipmentLists Read(string[] parts, ECDsa key)
    {
        try
        {
            if (!key.VerifyData(Encoding.ASCII.GetBytes($"{parts[0]}.{parts[1]}"), Base64Url.DecodeFromChars(parts[2]), HashAlgorithmName.SHA256))
                throw new SignedListsException("The signature of the lists is not the platform's.") { Refusal = SignedListsRefusal.Signature };
            return JsonSerializer.Deserialize<EquipmentLists>(Base64Url.DecodeFromChars(parts[1]), Json) ?? throw new SignedListsException("The lists are empty.");
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            throw new SignedListsException("The lists cannot be read.", ex);
        }
    }
}
