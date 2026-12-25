using System.Globalization;
using System.Security.Cryptography;
using Janus.Domain.Catalog;
using Janus.Domain.Subscriptions;

namespace Janus.Domain.Passes;

/// <summary>Réponses d'un contrôle de titre numérique. Valeurs contractuelles, communes au serveur et à l'application du contrôleur.</summary>
public static class PassReasons
{
    /// <summary>Titre valable.</summary>
    public const string Valid = "VALID";
    /// <summary>Ce n'est pas un titre.</summary>
    public const string Unreadable = "UNREADABLE";
    /// <summary>Titre d'une autre société.</summary>
    public const string OtherOrganization = "OTHER_ORGANIZATION";
    /// <summary>Signature du serveur fausse : titre fabriqué ou modifié.</summary>
    public const string Forged = "FORGED";
    /// <summary>Titre ou support bloqué.</summary>
    public const string Blocked = "BLOCKED";
    /// <summary>Support à renouveler : le téléphone n'a pas vu le réseau depuis trop longtemps.</summary>
    public const string CredentialExpired = "CREDENTIAL_EXPIRED";
    /// <summary>Code sans heure signée, ou signé par un autre téléphone.</summary>
    public const string WrongDevice = "WRONG_DEVICE";
    /// <summary>Code trop ancien : capture d'écran, ou écran figé.</summary>
    public const string Stale = "STALE";
    /// <summary>L'abonnement n'a pas commencé.</summary>
    public const string NotStarted = "NOT_STARTED";
    /// <summary>L'abonnement est fini.</summary>
    public const string Expired = "EXPIRED";
    /// <summary>Abonnement des dimanches et jours fériés, un autre jour.</summary>
    public const string DayNotCovered = "DAY_NOT_COVERED";
    /// <summary>Ligne ou section non comprise.</summary>
    public const string PlaceNotCovered = "PLACE_NOT_COVERED";

    /// <summary>Toutes les valeurs.</summary>
    public static IReadOnlyList<string> All { get; } =
        [Valid, Unreadable, OtherOrganization, Forged, Blocked, CredentialExpired, WrongDevice, Stale, NotStarted, Expired, DayNotCovered, PlaceNotCovered];
}

/// <summary>Réponse d'un contrôle. Le titre n'est rendu que si sa signature est bonne : un texte fabriqué ne s'affiche jamais.</summary>
/// <param name="Reason">Réponse (<see cref="PassReasons"/>).</param>
/// <param name="Ticket">Titre authentique, ou null.</param>
public sealed record PassInspectionResult(string Reason, PassTicket? Ticket)
{
    /// <summary>Titre valable.</summary>
    public bool Accepted => Reason == PassReasons.Valid;
}

/// <summary>Ce dont un contrôle a besoin : rien de tout cela n'est secret.</summary>
/// <param name="OrganizationCode">Société du contrôleur.</param>
/// <param name="ServerKeys">Clés publiques du serveur ; deux pendant un remplacement.</param>
/// <param name="BlockedCodes">Supports bloqués.</param>
/// <param name="Holidays">Jours fériés.</param>
/// <param name="Clock">Journée de service.</param>
public sealed record PassInspectionMaterial(
    string OrganizationCode, IReadOnlyList<string> ServerKeys, IReadOnlySet<string> BlockedCodes, HolidayCalendar Holidays, ServiceDayClock Clock);

/// <summary>
/// Contrôle d'un titre numérique (ADR-017 §2.2) : fonction pure, la même que dans l'application du contrôleur. Arrêt à la première
/// condition remplie.
/// </summary>
public static class PassInspection
{
    /// <summary>Le téléphone renouvelle son code à cet intervalle.</summary>
    public static readonly TimeSpan RefreshEvery = TimeSpan.FromSeconds(15);
    /// <summary>Écart accepté entre l'heure du code et celle du contrôle.</summary>
    public static readonly TimeSpan Tolerance = TimeSpan.FromSeconds(45);

    /// <summary>Code affiché par un téléphone : le titre, l'heure, et la signature des deux.</summary>
    public static string Present(string signedTicket, DateTimeOffset at, ECDsa deviceKey)
    {
        var text = string.Create(CultureInfo.InvariantCulture, $"{signedTicket}{PassTicketFormat.Separator}{at.ToUnixTimeSeconds()}");
        return $"{text}{PassTicketFormat.Separator}{PassKeys.Sign(text, deviceKey)}";
    }

    /// <summary>Contrôle un code lu sur la ligne et dans la section données.</summary>
    public static PassInspectionResult Decide(string? code, PassInspectionMaterial material, string lineCode, string sectionCode, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(material);
        if (code is not { Length: > 0 and <= PassTicketFormat.MaxLength })
            return new(PassReasons.Unreadable, null);
        var fields = code.Split(PassTicketFormat.Separator);
        if (PassTicketFormat.Read([.. fields.Take(PassTicketFormat.FieldCount)]) is not var (ticket, signedText, signature))
            return new(PassReasons.Unreadable, null);
        if (ticket.OrganizationCode != material.OrganizationCode)
            return new(PassReasons.OtherOrganization, null);
        if (!material.ServerKeys.Any(k => Signed(signedText, signature, k)))
            return new(PassReasons.Forged, null);
        if (material.BlockedCodes.Contains(ticket.CredentialCode))
            return new(PassReasons.Blocked, ticket);
        if (now >= ticket.ExpiresAt)
            return new(PassReasons.CredentialExpired, ticket);
        return new(DevicePart(code, fields, ticket, now) ?? Rights(ticket, material, lineCode, sectionCode, now), ticket);
    }

    // Papier : le code s'arrête à la signature du serveur. Téléphone : l'heure et sa signature suivent.
    private static string? DevicePart(string code, string[] fields, PassTicket ticket, DateTimeOffset now)
    {
        if (ticket.Kind == PassKinds.Paper)
            return fields.Length == PassTicketFormat.FieldCount ? null : PassReasons.WrongDevice;
        if (fields.Length != PassTicketFormat.FieldCount + 2 || !PassTicketFormat.TrySeconds(fields[^2], out var at)
            || !Signed(code[..code.LastIndexOf(PassTicketFormat.Separator)], fields[^1], ticket.DeviceKey))
            return PassReasons.WrongDevice;
        return (now - at).Duration() > Tolerance ? PassReasons.Stale : null;
    }

    private static string Rights(PassTicket ticket, PassInspectionMaterial material, string lineCode, string sectionCode, DateTimeOffset now)
    {
        var today = material.Clock.ServiceDayOf(now);
        if (today < ticket.FirstServiceDay)
            return PassReasons.NotStarted;
        if (today > ticket.LastServiceDay)
            return PassReasons.Expired;
        if (ticket.Variant == ProductVariants.SundaysAndHolidays && today.DayOfWeek != DayOfWeek.Sunday && !material.Holidays.IsHoliday(today))
            return PassReasons.DayNotCovered;
        return PassPerimeter.Covers(ticket.Perimeter, lineCode, sectionCode) ? PassReasons.Valid : PassReasons.PlaceNotCovered;
    }

    private static bool Signed(string text, string signature, string point)
    {
        using var key = PassKeys.ImportPoint(point);
        return key is not null && PassKeys.Verify(text, signature, key);
    }
}

/// <summary>Règles des supports (ADR-017 §2, décisions 4 et 5).</summary>
public static class PassCredentialRules
{
    /// <summary>Durée de validité par défaut du titre gardé dans un téléphone, en heures.</summary>
    public const int DefaultMobileHours = 48;
    /// <summary>Durée maximale.</summary>
    public const int MaxMobileHours = 72;
    /// <summary>Changements de téléphone permis dans la période.</summary>
    public const int MaxDeviceChanges = 3;
    /// <summary>Période du compte des changements.</summary>
    public static readonly TimeSpan DeviceChangePeriod = TimeSpan.FromDays(30);

    /// <summary>Peut-on passer le titre sur un autre téléphone ?</summary>
    /// <param name="earlierDevices">Première remise à chacun des téléphones précédents.</param>
    /// <param name="now">Maintenant.</param>
    public static bool CanChangeDevice(IEnumerable<DateTimeOffset> earlierDevices, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(earlierDevices);
        // Le premier téléphone n'est pas un changement.
        return earlierDevices.Order().Skip(1).Count(at => at > now - DeviceChangePeriod) < MaxDeviceChanges;
    }
}

/// <summary>Autocollant d'un bus : un numéro, ni signature ni adresse (ADR-017 §2, décision 8).</summary>
public static class VehicleSticker
{
    /// <summary>Version du format.</summary>
    public const string Prefix = "JV1";

    /// <summary>Texte de l'autocollant.</summary>
    public static string Write(string organizationCode, string vehicleCode) => $"{Prefix}{PassTicketFormat.Separator}{organizationCode}{PassTicketFormat.Separator}{vehicleCode}";
}
