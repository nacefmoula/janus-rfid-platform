using Janus.Domain.Offline;
using Janus.Domain.Validations;

namespace Janus.Domain.EdgeSync;

/// <summary>Nature d'un événement remonté, telle que la borne l'a journalisé.</summary>
public enum EdgeEventKind
{
    /// <summary>Passage, accepté ou refusé.</summary>
    Validation = 0,
    /// <summary>Passage refusé, mais des actions de recharge ont été écrites sur la carte (cas K12).</summary>
    ActionApplied = 1,
    /// <summary>Écriture carte abandonnée (carte retirée) : la carte n'a pas changé.</summary>
    CardWriteAborted = 2
}

/// <summary>
/// État d'un événement remonté. Un événement « en cours » n'est pas remontable : la borne ne sait pas
/// encore si la carte a été écrite (lot 6C).
/// </summary>
public enum EdgeEventStatus
{
    /// <summary>Définitif, sans écriture carte.</summary>
    Final = 0,
    /// <summary>Écriture carte validée, preuve jointe.</summary>
    Confirmed = 1,
    /// <summary>Écriture carte abandonnée.</summary>
    Aborted = 2
}

/// <summary>Résultat du contrôle du sceau de la carte par le SAM central.</summary>
public enum EdgeMacStatus
{
    /// <summary>Aucune écriture carte, donc aucun sceau.</summary>
    Absent = 0,
    /// <summary>Sceau reconnu.</summary>
    Valid = 1,
    /// <summary>Sceau refusé : le passage n'entre pas en comptabilité.</summary>
    Invalid = 2
}

/// <summary>Preuve de la carte (fichier 06) remontée pour une écriture confirmée.</summary>
/// <param name="TransactionCounter">Compteur de la carte après l'écriture.</param>
/// <param name="TransactionMac">Sceau, 16 caractères hexadécimaux majuscules.</param>
/// <param name="KeyVersion">Version de la clé de sceau.</param>
public sealed record EdgeCardProof(long TransactionCounter, string TransactionMac, byte KeyVersion);

/// <summary>
/// Passage remonté par une borne (ADR-009 §4.1), une fois le JSON analysé. L'identité de la borne
/// n'en fait pas partie : elle vient toujours du principal authentifié.
/// </summary>
public sealed record EdgePassageReport
{
    /// <summary>Identifiant d'idempotence.</summary>
    public required Guid EventId { get; init; }
    /// <summary>UID normalisé de la carte.</summary>
    public required string CardUid { get; init; }
    /// <summary>Heure du passage selon le véhicule.</summary>
    public required DateTimeOffset OccurredAt { get; init; }
    /// <summary>Séquence monotone du calculateur.</summary>
    public required long Sequence { get; init; }
    /// <summary>Nature de l'événement.</summary>
    public required EdgeEventKind Kind { get; init; }
    /// <summary>État de l'écriture carte.</summary>
    public required EdgeEventStatus Status { get; init; }
    /// <summary>Décision de la borne.</summary>
    public required ValidationDecision Decision { get; init; }
    /// <summary>Raison de la décision de la borne.</summary>
    public required string Reason { get; init; }
    /// <summary>Usage.</summary>
    public required PassageUsage Usage { get; init; }
    /// <summary>Titre utilisé.</summary>
    public int? ContractIndex { get; init; }
    /// <summary>Tarif calculé.</summary>
    public int? FareMillimes { get; init; }
    /// <summary>Version de la grille appliquée.</summary>
    public string? FareGridVersion { get; init; }
    /// <summary>Montant débité de la carte.</summary>
    public int DebitMillimes { get; init; }
    /// <summary>Compteur lu sur la carte avant toute écriture ; null si la carte n'a pas pu être lue.</summary>
    public long? CardCounterRead { get; init; }
    /// <summary>Dernier compteur connu de la borne pour cette carte au moment du passage.</summary>
    public long? LastKnownCardCounter { get; init; }
    /// <summary>Solde de la carte avant.</summary>
    public int? WalletBeforeMillimes { get; init; }
    /// <summary>Solde de la carte après, crédits d'actions compris.</summary>
    public int? WalletAfterMillimes { get; init; }
    /// <summary>Numéros des actions appliquées par ce passage.</summary>
    public IReadOnlyList<long> AppliedActionNumbers { get; init; } = [];
    /// <summary>Fichier 05 après le passage.</summary>
    public long? AppliedActionNumber { get; init; }
    /// <summary>Marqueurs posés par la borne.</summary>
    public OfflinePassageMarkers Markers { get; init; }
    /// <summary>Version des listes appliquées au moment du passage.</summary>
    public long ListVersion { get; init; }
    /// <summary>Ligne de montée.</summary>
    public required string LineId { get; init; }
    /// <summary>Zone de montée.</summary>
    public required string ZoneId { get; init; }
    /// <summary>Origine de la zone.</summary>
    public ZoneSource ZoneSource { get; init; }
    /// <summary>Preuve de la carte, pour une écriture confirmée.</summary>
    public EdgeCardProof? Proof { get; init; }
    /// <summary>Raison de l'abandon de l'écriture carte.</summary>
    public string? AbortReason { get; init; }

    /// <summary>La carte a été écrite : le passage fait avancer son compteur.</summary>
    public bool WroteCard => Status == EdgeEventStatus.Confirmed;
}
