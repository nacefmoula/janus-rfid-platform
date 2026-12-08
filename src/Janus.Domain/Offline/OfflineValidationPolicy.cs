using Janus.Domain.Validations;

namespace Janus.Domain.Offline;

/// <summary>
/// Règle de décision hors ligne à 9 étapes (ADR-009 §2.3, DT §11.1 tableau 20), évaluée par la borne
/// sur l'image de la carte. Arrêt à la première condition remplie :
/// 1 authentification, 2 opposition, 2 bis compteur qui recule, 3 expiration, 4 anti-retour,
/// 5 actions de recharge (puis suite), 6 titre, 7 correspondance, 8 porte-monnaie, 9 solde insuffisant.
/// </summary>
/// <remarks>
/// Fonction pure : aucune horloge, aucun état. L'heure est celle du contexte de passage.
/// La règle en ligne <see cref="ValidationPolicy"/> reste inchangée pour <c>POST /api/validations</c>.
/// </remarks>
public static class OfflineValidationPolicy
{
    /// <summary>Calcule la décision et les écritures carte d'un passage.</summary>
    /// <param name="read">Carte présentée : authentification et image.</param>
    /// <param name="passage">Contexte du passage.</param>
    /// <param name="lists">Listes appliquées par la borne.</param>
    /// <param name="fareGrid">Grille tarifaire en vigueur.</param>
    /// <param name="settings">Paramètres de la règle.</param>
    /// <param name="lastKnownCardCounter">
    /// Dernier compteur de transactions connu de la borne pour cette carte, ou null si elle ne l'a jamais vue
    /// (voir <see cref="CardCounterPolicy"/>).
    /// </param>
    public static OfflineValidationResult Decide(
        CardReadResult read,
        PassageContext passage,
        EdgeLists lists,
        FareGrid fareGrid,
        OfflineRuleSettings settings,
        long? lastKnownCardCounter)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(passage);
        ArgumentNullException.ThrowIfNull(lists);
        ArgumentNullException.ThrowIfNull(fareGrid);
        ArgumentNullException.ThrowIfNull(settings);

        var flags = BaseFlags(passage, lists, settings);

        // 1. Authentification.
        if (read.Status == CardAuthenticationStatus.SecureModuleUnavailable)
            return Rejected(OfflineValidationReasons.SamUnavailable, card: null, [], flags);
        if (read.Status != CardAuthenticationStatus.Authenticated || read.Card is null)
            return Rejected(OfflineValidationReasons.CardNotAuthenticated, card: null, [], flags);
        var card = read.Card;

        // Le compteur qui recule est marqué quel que soit le motif de refus : l'anomalie doit remonter.
        var rewound = CardCounterPolicy.Compare(read.TransactionCounter ?? 0, lastKnownCardCounter) == CardCounterCheck.Rewound;
        if (rewound)
            flags |= OfflinePassageMarkers.CounterRewind;

        // 2. Opposition de la carte ou de l'équipement.
        if (lists.IsCardOpposed(card.CardUid))
            return Rejected(OfflineValidationReasons.CardOpposed, card, [], flags);
        if (lists.IsEquipmentOpposed(passage.EquipmentId))
            return Rejected(OfflineValidationReasons.EquipmentOpposed, card, [], flags);

        // 2 bis. Compteur qui recule : carte remise à un état antérieur, son contenu n'est pas fiable.
        if (rewound)
            return Rejected(OfflineValidationReasons.CardCounterRewind, card, [], flags);

        // 3. Expiration de la carte ou du profil (fin de validité exclue).
        if (IsExpired(card, passage.OccurredAt))
            return Rejected(OfflineValidationReasons.CardExpired, card, [], flags);

        // 4. Anti-retour, lu sur la carte : vaut d'une borne à l'autre.
        if (IsWithinAntiPassback(card, passage.OccurredAt, settings.AntiPassbackWindow))
            return Rejected(OfflineValidationReasons.AlreadyValidated, card, [], flags);

        // 5. Actions de recharge en attente, appliquées avant de choisir l'usage.
        var applied = SelectApplicableActions(card, lists, settings.WalletCapMillimes, out var deferredByCap);
        if (deferredByCap)
            flags |= OfflinePassageMarkers.ActionDeferredByCap;

        // 6. Titre valable pour la zone de montée.
        var contract = card.Contracts.FirstOrDefault(c => c.Covers(passage.ZoneId, passage.OccurredAt));
        if (contract is not null)
            return Accepted(OfflineValidationReasons.ContractValid, PassageUsage.Contract, card, passage, applied, flags, contractIndex: contract.Index);

        // 7. Correspondance gratuite.
        if (IsTransfer(card, passage, settings.TransferWindow))
            return Accepted(OfflineValidationReasons.Transfer, PassageUsage.Transfer, card, passage, applied, flags);

        // 8. Porte-monnaie.
        if (!fareGrid.TryGetFare(passage.ZoneId, passage.LineTypeCode, card.ProfileCode, out var fare))
            return Rejected(OfflineValidationReasons.FareNotFound, card, applied, flags | OfflinePassageMarkers.FareNotFound,
                fareGridVersion: fareGrid.Version);
        var walletAfterCredits = card.WalletMillimes + applied.Sum(a => a.AmountMillimes);
        if (walletAfterCredits >= fare)
            return Accepted(OfflineValidationReasons.WalletDebited, PassageUsage.Wallet, card, passage, applied, flags,
                fareMillimes: fare, fareGridVersion: fareGrid.Version);

        // 9. Solde insuffisant.
        return Rejected(OfflineValidationReasons.InsufficientFunds, card, applied, flags, fare, fareGrid.Version);
    }

    private static OfflinePassageMarkers BaseFlags(PassageContext passage, EdgeLists lists, OfflineRuleSettings settings)
    {
        var flags = OfflinePassageMarkers.None;
        if (passage.OccurredAt - lists.IssuedAt > settings.MaxListAge)
            flags |= OfflinePassageMarkers.ListsStale;
        if (passage.ZoneSource == ZoneSource.LineDefault)
            flags |= OfflinePassageMarkers.ZoneDefaulted;
        return flags;
    }

    private static bool IsExpired(CardImage card, DateTimeOffset at) =>
        at >= card.CardExpiresAt || (card.ProfileExpiresAt is { } profileEnd && at >= profileEnd);

    /// <summary>
    /// Un passage inscrit sur la carte à moins d'une fenêtre d'écart, dans un sens ou dans l'autre :
    /// un passage écrit par un véhicule dont l'horloge avance bloque aussi. La marge vers le futur vaut
    /// la fenêtre anti-retour (60 s), donc reste dans la tolérance d'horloge entre véhicules (2 min).
    /// </summary>
    private static bool IsWithinAntiPassback(CardImage card, DateTimeOffset at, TimeSpan window) =>
        card.RecentPassages.Any(p => (at - p.OccurredAt).Duration() < window);

    /// <summary>
    /// Correspondance : le dernier passage payant (porte-monnaie) date de moins de la fenêtre,
    /// sur une autre ligne. La fenêtre part du passage payant : une correspondance ne la relance pas.
    /// </summary>
    private static bool IsTransfer(CardImage card, PassageContext passage, TimeSpan window)
    {
        var lastPaid = card.RecentPassages
            .Where(p => p.Usage == PassageUsage.Wallet)
            .MaxBy(p => p.OccurredAt);
        if (lastPaid is null)
            return false;
        var elapsed = passage.OccurredAt - lastPaid.OccurredAt;
        return elapsed >= TimeSpan.Zero
            && elapsed < window
            && !string.Equals(lastPaid.LineId, passage.LineId, StringComparison.Ordinal);
    }

    /// <summary>
    /// Actions à appliquer : numéros consécutifs à partir du fichier 05 + 1, arrêt au premier trou
    /// ou à la première action qui ferait dépasser le plafond (elle reste en attente).
    /// Une action de numéro inférieur ou égal au fichier 05 est ignorée : jamais appliquée deux fois.
    /// </summary>
    private static PendingRechargeAction[] SelectApplicableActions(CardImage card, EdgeLists lists, int walletCapMillimes, out bool deferredByCap)
    {
        deferredByCap = false;
        var applied = new List<PendingRechargeAction>();
        long wallet = card.WalletMillimes;
        var expected = card.LastAppliedActionNumber + 1;
        foreach (var action in lists.PendingActionsFor(card.CardUid))
        {
            if (action.Number < expected)
                continue;
            if (action.Number > expected)
                break;
            if (wallet + action.AmountMillimes > walletCapMillimes)
            {
                deferredByCap = true;
                break;
            }
            wallet += action.AmountMillimes;
            applied.Add(action);
            expected++;
        }
        return [.. applied];
    }

    private static OfflineValidationResult Accepted(
        string reason,
        PassageUsage usage,
        CardImage card,
        PassageContext passage,
        IReadOnlyList<PendingRechargeAction> applied,
        OfflinePassageMarkers flags,
        int? contractIndex = null,
        int? fareMillimes = null,
        string? fareGridVersion = null) =>
        new(ValidationDecision.Accepted, reason, usage, card, applied, contractIndex, fareMillimes, fareGridVersion,
            debitMillimes: usage == PassageUsage.Wallet ? fareMillimes ?? 0 : 0,
            newPassageRecord: new CardPassageRecord(passage.OccurredAt, passage.LineId, usage),
            flags);

    private static OfflineValidationResult Rejected(
        string reason,
        CardImage? card,
        IReadOnlyList<PendingRechargeAction> applied,
        OfflinePassageMarkers flags,
        int? fareMillimes = null,
        string? fareGridVersion = null) =>
        new(ValidationDecision.Rejected, reason, PassageUsage.None, card, applied, contractIndex: null, fareMillimes, fareGridVersion,
            debitMillimes: 0, newPassageRecord: null, flags);
}
