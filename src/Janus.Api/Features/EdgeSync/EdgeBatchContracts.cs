using System.Text.Json;
using System.Text.Json.Serialization;

namespace Janus.Api.Features.EdgeSync;

/// <summary>Lot remonté par une borne : <c>POST /api/terminals/me/validation-batches</c> (ADR-009 §4.1, contrat v2 de l'ADR-010 §7.1).</summary>
/// <param name="BatchId">Identifiant du lot, généré par la borne : rejouer le même lot renvoie les mêmes résultats.</param>
/// <param name="EdgeSoftwareVersion">Version du logiciel de la borne (informatif).</param>
/// <param name="ListVersion">Version des listes appliquée au moment de l'envoi (informatif avant le lot 6B).</param>
/// <param name="ClockOffsetMs">Décalage de l'horloge de la borne mesuré à la dernière synchronisation (positif : en avance).</param>
/// <param name="Events">Événements, au plus 500.</param>
public sealed record EdgeBatchRequest(
    Guid BatchId,
    string? EdgeSoftwareVersion,
    long? ListVersion,
    long? ClockOffsetMs,
    IReadOnlyList<EdgeBatchEvent>? Events);

/// <summary>
/// Événement d'un lot, contrat v2 (lot 7.0b, ADR-010 §7.1) : un passage journalisé par la borne, terminé.
/// Aucun montant, aucun solde, aucune action. Un événement qui porte un champ du contrat v1 est refusé
/// (INVALID, <c>legacy_format</c>).
/// </summary>
public sealed record EdgeBatchEvent
{
    /// <summary>Identifiant d'idempotence (entre dans l'empreinte du payload).</summary>
    public Guid EventId { get; init; }
    /// <summary>UID de la carte (entre dans l'empreinte du payload).</summary>
    public string? CardUid { get; init; }
    /// <summary>Heure du passage selon le véhicule (entre dans l'empreinte du payload).</summary>
    public DateTimeOffset? OccurredAt { get; init; }
    /// <summary>Toujours TRANSPORT_VALIDATION (entre dans l'empreinte du payload).</summary>
    public string? EventType { get; init; }
    /// <summary>Toujours CARD.</summary>
    public string? DecisionSource { get; init; }
    /// <summary>Séquence monotone du calculateur.</summary>
    public long Sequence { get; init; }
    /// <summary>VALIDATION ou CARD_WRITE_ABORTED.</summary>
    public string? Kind { get; init; }
    /// <summary>FINAL, CONFIRMED ou ABORTED (IN_PROGRESS : refusé, la borne le garde).</summary>
    public string? Status { get; init; }
    /// <summary>ACCEPTED ou REJECTED.</summary>
    public string? Decision { get; init; }
    /// <summary>Raison de la borne (règle en 6 étapes).</summary>
    public string? Reason { get; init; }
    /// <summary>CONTRACT si accepté, NONE sinon.</summary>
    public string? Usage { get; init; }
    /// <summary>Emplacement de l'abonnement utilisé : obligatoire si accepté, absent sinon.</summary>
    public int? ContractIndex { get; init; }
    /// <summary>Guichet de la vente de l'abonnement utilisé : obligatoire si accepté, absent sinon.</summary>
    public string? ContractSaleEquipmentId { get; init; }
    /// <summary>Numéro de vente de l'abonnement utilisé : obligatoire si accepté, absent sinon.</summary>
    public long? ContractSaleNumber { get; init; }
    /// <summary>Journée de service calculée par la borne, aaaa-mm-jj.</summary>
    public string? ServiceDay { get; init; }
    /// <summary>Compteur lu sur la carte avant écriture.</summary>
    public long? CardCounterRead { get; init; }
    /// <summary>Dernier compteur connu de la borne pour cette carte.</summary>
    public long? LastKnownCardCounter { get; init; }
    /// <summary>Compteur de la carte après écriture (preuve, fichier 06).</summary>
    public long? CardTransactionCounter { get; init; }
    /// <summary>Sceau de transaction v2 de la carte (preuve, fichier 06), 16 caractères hexadécimaux.</summary>
    public string? CardTransactionMac { get; init; }
    /// <summary>Version de la clé de sceau.</summary>
    public byte? KeyVersion { get; init; }
    /// <summary>Marqueurs de la borne : LISTS_STALE, SECTION_DEFAULTED, COUNTER_REWIND, CARD_DATA_INVALID.</summary>
    public IReadOnlyList<string>? Markers { get; init; }
    /// <summary>Version des listes au moment du passage.</summary>
    public long ListVersion { get; init; }
    /// <summary>Ligne de montée.</summary>
    public string? LineId { get; init; }
    /// <summary>Section de montée.</summary>
    public string? SectionId { get; init; }
    /// <summary>GPS, DRIVER ou LINE_DEFAULT.</summary>
    public string? SectionSource { get; init; }
    /// <summary>Raison de l'abandon de l'écriture carte.</summary>
    public string? AbortReason { get; init; }
    /// <summary>Champs hors contrat v2, gardés pour reconnaître un événement v1 (<see cref="LegacyFieldNames"/>).</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? AdditionalFields { get; init; }

    /// <summary>Champs propres au contrat v1 (porte-monnaie, zone) : leur présence rend l'événement INVALID.</summary>
    public static IReadOnlyList<string> LegacyFieldNames { get; } =
    [
        "fareMillimes", "fareGridVersion", "debitMillimes", "walletBeforeMillimes", "walletAfterMillimes",
        "appliedActionNumbers", "appliedActionNumber", "zoneId", "zoneSource",
    ];

    /// <summary>L'événement porte-t-il un champ du contrat v1 ?</summary>
    public bool HasLegacyFields =>
        AdditionalFields is { Count: > 0 } extra && extra.Keys.Any(k => LegacyFieldNames.Contains(k, StringComparer.OrdinalIgnoreCase));
}

/// <summary>Réponse à un lot : un résultat par événement, dans l'ordre de la requête.</summary>
/// <param name="BatchId">Lot.</param>
/// <param name="Replayed">Vrai si ce lot avait déjà été reçu : résultats d'origine.</param>
/// <param name="ServerTime">Heure de la plateforme, pour recaler l'horloge de la borne.</param>
/// <param name="Results">Résultats.</param>
public sealed record EdgeBatchResponse(Guid BatchId, bool Replayed, DateTimeOffset ServerTime, IReadOnlyList<EdgeEventResult> Results);

/// <summary>Résultat d'un événement.</summary>
/// <param name="EventId">Événement.</param>
/// <param name="Sequence">Séquence déclarée.</param>
/// <param name="Result">RECORDED, DUPLICATE, CONFLICT, ANOMALY ou INVALID.</param>
/// <param name="Anomalies">Anomalies enregistrées (ANOMALY, et DUPLICATE d'un événement qui en avait).</param>
/// <param name="Reason">Raison d'un INVALID ou d'un CONFLICT.</param>
public sealed record EdgeEventResult(Guid EventId, long Sequence, string Result, IReadOnlyList<string> Anomalies, string? Reason = null);
