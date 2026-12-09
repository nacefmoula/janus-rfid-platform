using System.Globalization;
using Janus.Domain.Offline;
using Janus.Domain.Subscriptions;
using Janus.Domain.Validations;

namespace Janus.Domain.EdgeSync;

/// <summary>
/// Codes texte du contrat de montée v2 (ADR-009 §4.1, ADR-010 §7.1) et leur correspondance avec le domaine.
/// Valeurs contractuelles, figées par test : une borne déployée les envoie telles quelles. Les codes v1
/// retirés au lot 7.0b (ACTION_APPLIED, TRANSFER, WALLET, ZONE_DEFAULTED…) restent dans les lignes déjà
/// enregistrées, mais ne sont plus acceptés.
/// </summary>
public static class EdgeContractCodes
{
    /// <summary>Seul type d'événement accepté par les lots (entre dans <see cref="ValidationPayloadFingerprint"/>).</summary>
    public const string EventType = ValidationEventTypes.TransportValidation;

    /// <summary>Seule source de décision du modèle hybride.</summary>
    public const string DecisionSourceCard = "CARD";

    /// <summary>État « en cours » : reconnu, mais jamais remontable.</summary>
    public const string StatusInProgress = "IN_PROGRESS";

    /// <summary>
    /// Raison enregistrée dans <c>Validations</c> pour une écriture carte abandonnée : le voyageur a vu le
    /// signal rouge, quelle que soit la décision que la borne voulait appliquer.
    /// </summary>
    public const string CardWriteAbortedReason = "CARD_WRITE_ABORTED";

    private static readonly Dictionary<string, EdgeEventKind> Kinds = new(StringComparer.Ordinal)
    {
        ["VALIDATION"] = EdgeEventKind.Validation,
        ["CARD_WRITE_ABORTED"] = EdgeEventKind.CardWriteAborted,
    };

    private static readonly Dictionary<string, EdgeEventStatus> Statuses = new(StringComparer.Ordinal)
    {
        ["FINAL"] = EdgeEventStatus.Final,
        ["CONFIRMED"] = EdgeEventStatus.Confirmed,
        ["ABORTED"] = EdgeEventStatus.Aborted,
    };

    private static readonly Dictionary<string, ValidationDecision> Decisions = new(StringComparer.Ordinal)
    {
        ["ACCEPTED"] = ValidationDecision.Accepted,
        ["REJECTED"] = ValidationDecision.Rejected,
    };

    private static readonly Dictionary<string, PassageUsage> Usages = new(StringComparer.Ordinal)
    {
        ["NONE"] = PassageUsage.None,
        ["CONTRACT"] = PassageUsage.Contract,
    };

    private static readonly Dictionary<string, SectionSource> SectionSources = new(StringComparer.Ordinal)
    {
        ["GPS"] = SectionSource.Gps,
        ["DRIVER"] = SectionSource.Driver,
        ["LINE_DEFAULT"] = SectionSource.LineDefault,
    };

    private static readonly Dictionary<string, SubscriptionPassageMarkers> Markers = new(StringComparer.Ordinal)
    {
        ["LISTS_STALE"] = SubscriptionPassageMarkers.ListsStale,
        ["SECTION_DEFAULTED"] = SubscriptionPassageMarkers.SectionDefaulted,
        ["COUNTER_REWIND"] = SubscriptionPassageMarkers.CounterRewind,
        ["CARD_DATA_INVALID"] = SubscriptionPassageMarkers.CardDataInvalid,
    };

    /// <summary>Format de la journée de service : date ISO 8601 (aaaa-mm-jj).</summary>
    public const string ServiceDayFormat = "yyyy-MM-dd";

    /// <summary>Code d'une nature d'événement.</summary>
    public static bool TryParseKind(string? code, out EdgeEventKind kind) => TryParse(Kinds, code, out kind);
    /// <summary>Code d'un état (« IN_PROGRESS » n'est pas analysable : voir <see cref="StatusInProgress"/>).</summary>
    public static bool TryParseStatus(string? code, out EdgeEventStatus status) => TryParse(Statuses, code, out status);
    /// <summary>Code d'une décision.</summary>
    public static bool TryParseDecision(string? code, out ValidationDecision decision) => TryParse(Decisions, code, out decision);
    /// <summary>Code d'un usage.</summary>
    public static bool TryParseUsage(string? code, out PassageUsage usage) => TryParse(Usages, code, out usage);
    /// <summary>Code d'une origine de section.</summary>
    public static bool TryParseSectionSource(string? code, out SectionSource source) => TryParse(SectionSources, code, out source);

    /// <summary>Journée de service au format aaaa-mm-jj, sans tolérance.</summary>
    public static bool TryParseServiceDay(string? text, out DateOnly day) =>
        DateOnly.TryParseExact(text, ServiceDayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out day);

    /// <summary>Combine une liste de codes de marqueurs ; faux si un code est inconnu.</summary>
    public static bool TryParseMarkers(IEnumerable<string>? codes, out SubscriptionPassageMarkers markers)
    {
        markers = SubscriptionPassageMarkers.None;
        if (codes is null)
            return true;
        foreach (var code in codes)
        {
            if (!TryParse(Markers, code, out var marker))
                return false;
            markers |= marker;
        }
        return true;
    }

    /// <summary>Code d'une nature d'événement.</summary>
    public static string Format(EdgeEventKind kind) => Kinds.First(p => p.Value == kind).Key;
    /// <summary>Code d'un état.</summary>
    public static string Format(EdgeEventStatus status) => Statuses.First(p => p.Value == status).Key;
    /// <summary>Code d'une décision.</summary>
    public static string Format(ValidationDecision decision) => Decisions.First(p => p.Value == decision).Key;
    /// <summary>Code d'un usage.</summary>
    public static string Format(PassageUsage usage) => Usages.First(p => p.Value == usage).Key;
    /// <summary>Code d'une origine de section.</summary>
    public static string Format(SectionSource source) => SectionSources.First(p => p.Value == source).Key;
    /// <summary>Journée de service au format aaaa-mm-jj.</summary>
    public static string Format(DateOnly serviceDay) => serviceDay.ToString(ServiceDayFormat, CultureInfo.InvariantCulture);

    /// <summary>Codes des marqueurs, dans l'ordre des valeurs.</summary>
    public static IReadOnlyList<string> Format(SubscriptionPassageMarkers markers) =>
        [.. Markers.Where(p => markers.HasFlag(p.Value)).OrderBy(p => (int)p.Value).Select(p => p.Key)];

    private static bool TryParse<T>(Dictionary<string, T> map, string? code, out T value)
    {
        value = default!;
        return code is not null && map.TryGetValue(code, out value!);
    }
}
