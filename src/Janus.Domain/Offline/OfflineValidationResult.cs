using Janus.Domain.Validations;

namespace Janus.Domain.Offline;

/// <summary>Marqueurs d'un passage, remontés à la plateforme (ADR-009 §5).</summary>
[Flags]
public enum OfflinePassageMarkers
{
    /// <summary>Aucun marqueur.</summary>
    None = 0,
    /// <summary>Listes plus vieilles que l'âge maximal : mode dégradé (<c>LISTS_STALE</c>).</summary>
    ListsStale = 1,
    /// <summary>Zone de montée par défaut de la ligne (<c>ZONE_DEFAULTED</c>).</summary>
    ZoneDefaulted = 2,
    /// <summary>Une action en attente n'a pas été appliquée car elle dépasserait le plafond de la carte ; elle reste en attente.</summary>
    ActionDeferredByCap = 4,
    /// <summary>
    /// Aucun tarif pour la zone, le type de ligne et le profil (<c>FARE_NOT_FOUND</c>) : erreur de configuration
    /// de la grille ou du référentiel, à journaliser comme anomalie et remonter à la plateforme.
    /// </summary>
    FareNotFound = 8,
    /// <summary>
    /// Compteur de transactions de la carte inférieur au dernier compteur connu (<c>CARD_COUNTER_REWIND</c>) :
    /// suspicion de clone. Posé même quand un autre motif refuse déjà la carte, pour que l'anomalie remonte.
    /// </summary>
    CounterRewind = 16
}

/// <summary>Nature de l'événement que la borne doit journaliser et remonter.</summary>
public enum OfflineEventKind
{
    /// <summary>Passage, accepté ou refusé.</summary>
    Validation = 0,
    /// <summary>
    /// Passage refusé, mais des actions de recharge ont été écrites sur la carte. L'événement est
    /// obligatoire : sans lui, la plateforme ignorerait la recharge et le compte miroir dériverait.
    /// </summary>
    ActionApplied = 1
}

/// <summary>
/// Décision hors ligne et écritures à réaliser sur la carte, dans une seule transaction carte
/// (validation groupée DESFire). La règle ne fait que calculer ; la borne écrit.
/// </summary>
public sealed record OfflineValidationResult
{
    internal OfflineValidationResult(
        ValidationDecision decision,
        string reason,
        PassageUsage usage,
        CardImage? card,
        IReadOnlyList<PendingRechargeAction> appliedActions,
        int? contractIndex,
        int? fareMillimes,
        string? fareGridVersion,
        int debitMillimes,
        CardPassageRecord? newPassageRecord,
        OfflinePassageMarkers markers)
    {
        Decision = decision;
        Reason = reason;
        Usage = usage;
        ContractIndex = contractIndex;
        FareMillimes = fareMillimes;
        FareGridVersion = fareGridVersion;
        AppliedActions = appliedActions;
        NewPassageRecord = newPassageRecord;
        Markers = markers;
        DebitMillimes = debitMillimes;

        if (card is not null)
        {
            WalletBeforeMillimes = card.WalletMillimes;
            WalletAfterMillimes = card.WalletMillimes + appliedActions.Sum(a => a.AmountMillimes) - debitMillimes;
            AppliedActionNumber = appliedActions.Count > 0 ? appliedActions[^1].Number : card.LastAppliedActionNumber;
        }
    }

    /// <summary>Acceptation ou refus.</summary>
    public ValidationDecision Decision { get; }
    /// <summary>Raison (voir <see cref="OfflineValidationReasons"/>).</summary>
    public string Reason { get; }
    /// <summary>Usage fait de la carte ; <see cref="PassageUsage.None"/> pour un refus.</summary>
    public PassageUsage Usage { get; }
    /// <summary>Emplacement du titre utilisé, si l'usage est un titre.</summary>
    public int? ContractIndex { get; }
    /// <summary>Tarif calculé, si l'étape 8 a été atteinte et qu'un tarif existe.</summary>
    public int? FareMillimes { get; }
    /// <summary>Version de la grille appliquée, si l'étape 8 a été atteinte.</summary>
    public string? FareGridVersion { get; }
    /// <summary>Montant débité du porte-monnaie (0 hors usage porte-monnaie).</summary>
    public int DebitMillimes { get; }
    /// <summary>Solde de la carte avant le passage ; null si la carte n'a pas pu être lue.</summary>
    public int? WalletBeforeMillimes { get; }
    /// <summary>Solde de la carte après les crédits d'actions et le débit ; null si la carte n'a pas pu être lue.</summary>
    public int? WalletAfterMillimes { get; }
    /// <summary>Actions appliquées par ce passage, dans l'ordre.</summary>
    public IReadOnlyList<PendingRechargeAction> AppliedActions { get; }
    /// <summary>Numéro à inscrire dans le fichier 05 après ce passage ; null si la carte n'a pas pu être lue.</summary>
    public long? AppliedActionNumber { get; }
    /// <summary>Passage à ajouter au fichier 04, pour un passage accepté.</summary>
    public CardPassageRecord? NewPassageRecord { get; }
    /// <summary>Marqueurs remontés à la plateforme.</summary>
    public OfflinePassageMarkers Markers { get; }

    /// <summary>Le passage est accepté.</summary>
    public bool IsAccepted => Decision == ValidationDecision.Accepted;

    /// <summary>La carte doit être écrite : passage accepté ou action appliquée.</summary>
    public bool RequiresCardWrite => IsAccepted || AppliedActions.Count > 0;

    /// <summary>Événement à journaliser et à remonter (voir <see cref="OfflineEventKind"/>).</summary>
    public OfflineEventKind EventKind =>
        !IsAccepted && AppliedActions.Count > 0 ? OfflineEventKind.ActionApplied : OfflineEventKind.Validation;
}
