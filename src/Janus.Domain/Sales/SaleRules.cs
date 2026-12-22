using System.Globalization;
using Janus.Domain.Cards;
using Janus.Domain.Catalog;
using Janus.Domain.Offline;
using Janus.Domain.Subscriptions;

namespace Janus.Domain.Sales;

/// <summary>Contrat déjà écrit sur une carte : emplacement et dernière journée couverte.</summary>
/// <param name="Index">Emplacement (0 à 3).</param>
/// <param name="LastServiceDay">Dernière journée couverte.</param>
public sealed record CardContractSlot(int Index, DateOnly LastServiceDay);

/// <summary>Règles de vente au guichet (lot 7.2a, ADR-010 §2.2, §2.5 et §2.7 ; décisions G5 à G7).</summary>
public static class SaleRules
{
    /// <summary>Plafond d'un montant de vente : celui des prix de la grille (1 000 TND).</summary>
    public const int MaxAmountMillimes = PriceGridRules.MaxAmountMillimes;

    /// <summary>Délai maximal entre la journée de la vente et la première journée de l'abonnement (G6).</summary>
    public const int MaxStartDelayDays = 30;

    /// <summary>
    /// La première journée est-elle permise ? Jamais avant la journée de la vente, au plus tard 30 journées après (G6).
    /// </summary>
    public static bool IsStartAllowed(DateOnly saleDay, DateOnly firstServiceDay) =>
        firstServiceDay >= saleDay && firstServiceDay <= saleDay.AddDays(MaxStartDelayDays);

    /// <summary>
    /// Prix attendu d'un abonnement : le prix de la grille, toujours 0 pour un profil à gratuité, même si la grille dit
    /// autre chose (S2).
    /// </summary>
    public static int ExpectedSubscriptionPrice(string profileNature, int gridPriceMillimes) =>
        profileNature == ProfileNatures.Free ? 0 : gridPriceMillimes;

    /// <summary>
    /// Un emplacement est libre si aucun contrat n'y est encore en cours ou à venir le jour de la vente : un contrat
    /// terminé (dernière journée avant la vente) se remplace, un contrat en cours ou à venir jamais (G7).
    /// </summary>
    public static bool IsSlotFree(IEnumerable<CardContractSlot> contracts, int index, DateOnly saleDay)
    {
        ArgumentNullException.ThrowIfNull(contracts);
        return !contracts.Any(c => c.Index == index && c.LastServiceDay >= saleDay);
    }

    /// <summary>
    /// Première journée d'un abonnement reconstitué après perte ou vol (ADR-010 §2.7) : au prorata, à partir de la journée de
    /// la reconstitution, ou à la première journée d'origine si elle est encore à venir. La dernière journée ne change pas.
    /// </summary>
    public static DateOnly ReconstitutionFirstDay(DateOnly saleDay, DateOnly originalFirstServiceDay) =>
        originalFirstServiceDay > saleDay ? originalFirstServiceDay : saleDay;

    /// <summary>Premier emplacement libre de la carte le jour de la vente ; null si la carte est pleine (le guichet refuse : card_full).</summary>
    public static int? ChooseSlot(IEnumerable<CardContractSlot> contracts, DateOnly saleDay)
    {
        ArgumentNullException.ThrowIfNull(contracts);
        var list = contracts.ToList();
        for (var index = 0; index < CardLayout.MaxContracts; index++)
        {
            if (IsSlotFree(list, index, saleDay))
                return index;
        }
        return null;
    }
}

/// <summary>Profil du catalogue vu par une vente : identifiant, nature et fin d'année en vigueur le jour de la vente.</summary>
/// <param name="Id">Identifiant.</param>
/// <param name="Nature">Nature (<see cref="ProfileNatures"/>).</param>
/// <param name="ActiveOnSaleDay">Version en vigueur active le jour de la vente.</param>
/// <param name="EndOfYear">Fin d'année en vigueur (scolaire et universitaire).</param>
public sealed record SaleProfileFact(int Id, string Nature, bool ActiveOnSaleDay, EndOfYear? EndOfYear);

/// <summary>Grille en vigueur le jour de la vente.</summary>
/// <param name="Version">Version.</param>
/// <param name="NewCardFeeMillimes">Frais de nouvelle carte.</param>
/// <param name="PriceMillimes">Prix du couple produit et profil de la vente ; null s'il n'est pas vendu.</param>
public sealed record SaleGridFact(int Version, int NewCardFeeMillimes, int? PriceMillimes);

/// <summary>Justificatif cité par une attribution de profil.</summary>
/// <param name="HolderId">Porteur du justificatif.</param>
/// <param name="Justifies">Justifie-t-il le profil le jour de la vente (<see cref="Holders.HolderProofRules.Justifies"/>) ?</param>
/// <param name="LastValidDay">Dernière journée justifiée.</param>
public sealed record SaleProofFact(long HolderId, bool Justifies, DateOnly LastValidDay);

/// <summary>Vente d'origine d'une reconstitution.</summary>
/// <param name="ProductCode">Produit.</param>
/// <param name="LastServiceDay">Dernière journée couverte.</param>
/// <param name="CardUid">Carte écrite par la vente d'origine (lot 7.2b-2).</param>
/// <param name="AlreadyReconstituted">Une autre vente a-t-elle déjà reconstitué cette vente d'origine (lot 7.2b-2) ?</param>
public sealed record SaleOriginalFact(string ProductCode, DateOnly LastServiceDay, string CardUid, bool AlreadyReconstituted);

/// <summary>Faits chargés par la plateforme sous les verrous du guichet et de la carte, pour l'inspection d'une vente.</summary>
public sealed record SaleFacts
{
    /// <summary>Journée de service de la vente, calculée par la plateforme.</summary>
    public required DateOnly SaleDay { get; init; }
    /// <summary>Chaînage de la vente.</summary>
    public required SaleChainVerdict Chain { get; init; }
    /// <summary>Résultat du sceau de l'écriture carte (<see cref="SaleCardSealStatuses"/>).</summary>
    public required string CardSealStatus { get; init; }
    /// <summary>La carte est-elle émise dans l'organisation ?</summary>
    public required bool CardKnown { get; init; }
    /// <summary>Porteur déjà lié à la carte.</summary>
    public long? LinkedHolderId { get; init; }
    /// <summary>Carte remplacée connue de l'organisation.</summary>
    public bool ReplacedCardKnown { get; init; }
    /// <summary>Carte remplacée déclarée perdue ou volée (lot 7.2b-2, H12 : une simple opposition ne suffit plus).</summary>
    public bool ReplacedCardDeclared { get; init; }
    /// <summary>Carte que la carte de la vente remplace, d'après sa vente d'émission reçue ; null sinon (lot 7.2b-2, H12).</summary>
    public string? CardReplacesUid { get; init; }
    /// <summary>Porteur lié à la carte remplacée.</summary>
    public long? ReplacedCardHolderId { get; init; }
    /// <summary>
    /// État de la carte à l'heure de la vente (<see cref="CardBlockStates"/>), calculé par
    /// <see cref="CardBlockRules.StateAt"/> ; utilisable par défaut.
    /// </summary>
    public string CardStateAtSale { get; init; } = CardBlockStates.Usable;
    /// <summary>Profil de la vente dans le catalogue ; null s'il est inconnu.</summary>
    public SaleProfileFact? Profile { get; init; }
    /// <summary>Durée du produit de la vente ; null s'il est inconnu.</summary>
    public int? ProductDurationDays { get; init; }
    /// <summary>Grille en vigueur ; null s'il n'y en a pas.</summary>
    public SaleGridFact? Grid { get; init; }
    /// <summary>Justificatif cité ; null s'il n'y en a pas.</summary>
    public SaleProofFact? Proof { get; init; }
    /// <summary>Contrats déjà vendus sur la carte.</summary>
    public IReadOnlyList<CardContractSlot> CardContracts { get; init; } = [];
    /// <summary>Vente d'origine d'une reconstitution ; null si elle n'est pas reçue.</summary>
    public SaleOriginalFact? Original { get; init; }
}

/// <summary>Anomalie levée sur une vente.</summary>
/// <param name="Type">Type (<see cref="SaleAnomalyTypes"/>).</param>
/// <param name="Detail">Détail lisible, sans donnée personnelle.</param>
public sealed record SaleFinding(string Type, string? Detail);

/// <summary>Résultat de l'inspection d'une vente bien signée et chaînée.</summary>
/// <param name="Findings">Anomalies, dans l'ordre de détection.</param>
/// <param name="HolderToLink">Porteur à lier à la carte (lien posé une seule fois), ou null.</param>
public sealed record SaleInspection(IReadOnlyList<SaleFinding> Findings, long? HolderToLink);

/// <summary>
/// Inspection d'une vente bien signée et chaînée (décision G4) : fonction pure. Elle ne refuse jamais (l'argent est
/// encaissé) ; elle relève les écarts aux règles et décide du lien carte-porteur.
/// </summary>
public static class SaleInspector
{
    /// <summary>Inspecte une vente.</summary>
    public static SaleInspection Inspect(SaleJournalLine line, SaleFacts facts)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(facts);
        var findings = new List<SaleFinding>();
        void Add(string type, FormattableString? detail = null) => findings.Add(new SaleFinding(type, detail?.ToString(CultureInfo.InvariantCulture)));

        if (facts.Chain.Status == SaleChainStatus.Gap)
            Add(SaleAnomalyTypes.SequenceGap, $"missing={facts.Chain.MissingFrom}-{facts.Chain.MissingTo}");
        if (facts.CardSealStatus == SaleCardSealStatuses.Invalid)
            Add(SaleAnomalyTypes.CardSealInvalid, $"counter={line.CardCounter}, keyVersion={line.KeyVersion}");

        CheckCard(line, facts, Add);
        CheckPrice(line, facts, Add);
        if (SaleTypes.WritesContract(line.Type))
            CheckContract(line, facts, Add);

        var holder = CardHolderRules.Decide(line, facts);
        if (holder.Mismatch)
            Add(SaleAnomalyTypes.HolderMismatch, $"linked={facts.LinkedHolderId ?? facts.ReplacedCardHolderId}, sale={line.HolderId}");
        if (holder.Missing)
            Add(SaleAnomalyTypes.HolderRequired, $"profile={line.ProfileCode}");
        if (SaleTypes.AttributesProfile(line.Type))
            CheckAttribution(line, facts, holder.EffectiveHolderId, Add);

        return new SaleInspection(findings, holder.LinkHolderId);
    }

    private static void CheckCard(SaleJournalLine line, SaleFacts facts, Action<string, FormattableString?> add)
    {
        if (line.Type == SaleTypes.CardIssue)
        {
            if (facts.CardKnown)
                add(SaleAnomalyTypes.CardAlreadyIssued, null);
        }
        else if (line.Type != SaleTypes.NewCardFee && !facts.CardKnown)
            add(SaleAnomalyTypes.CardUnknown, null);

        // Lot 7.2b-2 (H12) : les frais et l'émission d'une carte de remplacement exigent une déclaration de perte ou de vol.
        if (line.Type == SaleTypes.NewCardFee && !(facts.ReplacedCardKnown && facts.ReplacedCardDeclared))
            add(SaleAnomalyTypes.FeeWithoutLoss, $"replacedCardKnown={facts.ReplacedCardKnown}, declared={facts.ReplacedCardDeclared}");
        if (line.Type == SaleTypes.CardIssue && line.ReplacedCardUid is not null && !(facts.ReplacedCardKnown && facts.ReplacedCardDeclared))
            add(SaleAnomalyTypes.ReplacementWithoutLoss, $"replacedCardKnown={facts.ReplacedCardKnown}, declared={facts.ReplacedCardDeclared}");
        // Guichet guidé 1b-1 : carte bloquée à l'heure de la vente. La vente reste enregistrée (l'argent est encaissé).
        if (line.Type is SaleTypes.Subscription or SaleTypes.ProfileRenewal && facts.CardStateAtSale != CardBlockStates.Usable)
            add(SaleAnomalyTypes.CardBlocked, $"state={facts.CardStateAtSale}");
    }

    private static void CheckPrice(SaleJournalLine line, SaleFacts facts, Action<string, FormattableString?> add)
    {
        int expected;
        switch (line.Type)
        {
            case SaleTypes.Subscription:
                if (facts.Profile is null || facts.ProductDurationDays is null || facts.Grid?.PriceMillimes is not { } price)
                {
                    add(SaleAnomalyTypes.NotInGrid, $"product={line.ProductCode}, profile={line.ProfileCode}, gridVersion={facts.Grid?.Version}");
                    return;
                }
                expected = SaleRules.ExpectedSubscriptionPrice(facts.Profile.Nature, price);
                break;
            case SaleTypes.NewCardFee:
                if (facts.Grid is null)
                {
                    add(SaleAnomalyTypes.NotInGrid, $"newCardFee, gridVersion=");
                    return;
                }
                expected = facts.Grid.NewCardFeeMillimes;
                break;
            default:
                // Émission (première carte sans frais), renouvellement de profil et reconstitution : toujours à 0.
                expected = 0;
                break;
        }
        if (line.AmountMillimes != expected)
            add(SaleAnomalyTypes.PriceMismatch, $"amount={line.AmountMillimes}, expected={expected}, saleGridVersion={line.GridVersion}, gridVersion={facts.Grid?.Version}");
    }

    private static void CheckContract(SaleJournalLine line, SaleFacts facts, Action<string, FormattableString?> add)
    {
        var first = line.FirstServiceDay!.Value;
        var last = line.LastServiceDay!.Value;
        var startAllowed = SaleRules.IsStartAllowed(facts.SaleDay, first);
        if (!startAllowed)
            add(SaleAnomalyTypes.StartOutOfRange, $"saleDay={facts.SaleDay:yyyy-MM-dd}, first={first:yyyy-MM-dd}");
        if (!SaleRules.IsSlotFree(facts.CardContracts, line.ContractIndex!.Value, facts.SaleDay))
            add(SaleAnomalyTypes.SlotInUse, $"index={line.ContractIndex}");

        if (line.Type == SaleTypes.Reconstitution)
        {
            // Même produit et même dernière journée que la vente d'origine (G11) ; une vente d'origine non reçue n'est pas reconstituée.
            if (facts.Original is not { } original)
            {
                add(SaleAnomalyTypes.OriginalNotFound, $"original={line.OriginalSaleCounterCode}/{line.OriginalSaleNumber}");
                return;
            }
            if (original.ProductCode != line.ProductCode || original.LastServiceDay != last)
                add(SaleAnomalyTypes.TermMismatch, $"last={last:yyyy-MM-dd}, originalLast={original.LastServiceDay:yyyy-MM-dd}, originalProduct={original.ProductCode}");
            // Lot 7.2b-2 (H12) : une vente d'origine ne se reconstitue qu'une fois, et seulement sur la carte qui remplace la
            // carte qu'elle avait écrite.
            if (original.AlreadyReconstituted)
                add(SaleAnomalyTypes.AlreadyReconstituted, $"original={line.OriginalSaleCounterCode}/{line.OriginalSaleNumber}");
            if (!string.Equals(original.CardUid, facts.CardReplacesUid, StringComparison.Ordinal))
                add(SaleAnomalyTypes.OriginalNotReplaced, $"original={line.OriginalSaleCounterCode}/{line.OriginalSaleNumber}, replaces={(facts.CardReplacesUid is null ? "none" : "other")}");
            return;
        }

        if (!startAllowed && first < facts.SaleDay || facts.ProductDurationDays is not { } duration)
            return;
        var term = SubscriptionTerm.Compute(facts.SaleDay, first, duration, new CardProfile(line.ProfileCode!, line.ProfileLastServiceDay));
        if (!term.IsAllowed)
            add(SaleAnomalyTypes.TermMismatch, $"refusal={term.Refusal}");
        else if (term.LastServiceDay != last)
            add(SaleAnomalyTypes.TermMismatch, $"last={last:yyyy-MM-dd}, expected={term.LastServiceDay:yyyy-MM-dd}, truncated={term.TruncatedByProfile}");
    }

    private static void CheckAttribution(SaleJournalLine line, SaleFacts facts, long? holderId, Action<string, FormattableString?> add)
    {
        if (facts.Profile is not { } profile || !profile.ActiveOnSaleDay)
        {
            add(SaleAnomalyTypes.NotInGrid, $"profile={line.ProfileCode}, active={facts.Profile?.ActiveOnSaleDay}");
            return;
        }
        if (profile.Nature == ProfileNatures.Civil)
        {
            if (line.ProfileLastServiceDay is not null)
                add(SaleAnomalyTypes.TermMismatch, $"profileLast={line.ProfileLastServiceDay:yyyy-MM-dd}, expected=");
            return;
        }

        // Profil non civil : un justificatif du porteur qui couvre la journée de la vente (HolderProofRules.Justifies).
        if (facts.Proof is not { Justifies: true } proof || proof.HolderId != holderId)
        {
            add(SaleAnomalyTypes.ProofMissing, $"profile={line.ProfileCode}, proofId={line.ProofId}");
            if (profile.Nature == ProfileNatures.Free)
                return; // sans justificatif valable, la fin d'une gratuité ne se calcule pas
        }
        var expected = ProfileEndRule.LastServiceDay(profile.Nature, facts.SaleDay, profile.EndOfYear, facts.Proof?.LastValidDay);
        if (line.ProfileLastServiceDay != expected)
            add(SaleAnomalyTypes.TermMismatch, $"profileLast={line.ProfileLastServiceDay:yyyy-MM-dd}, expected={expected:yyyy-MM-dd}");
    }
}

/// <summary>Décision sur le lien carte-porteur d'une vente.</summary>
/// <param name="LinkHolderId">Porteur à lier maintenant (la carte n'a pas encore de porteur), ou null.</param>
/// <param name="EffectiveHolderId">Porteur de la carte après la vente, ou null (carte anonyme).</param>
/// <param name="Mismatch">La vente cite un autre porteur que celui déjà lié : le lien ne change pas.</param>
/// <param name="Missing">Le profil exige un porteur et la carte n'en a pas.</param>
public sealed record CardHolderDecision(long? LinkHolderId, long? EffectiveHolderId, bool Mismatch, bool Missing);

/// <summary>
/// Lien carte-porteur (décision G8) : posé une fois, jamais changé (table en ajout seul, un seul porteur par carte).
/// Obligatoire pour un profil scolaire, universitaire ou de gratuité, facultatif pour un civil (carte anonyme). Une carte
/// anonyme qui passe à un profil non civil reçoit alors son porteur ; une carte de remplacement est liée au porteur de la
/// carte remplacée.
/// </summary>
public static class CardHolderRules
{
    /// <summary>Le profil de cette nature exige-t-il un porteur lié ?</summary>
    public static bool RequiresHolder(string profileNature) => profileNature != ProfileNatures.Civil;

    /// <summary>Décide du lien d'une vente.</summary>
    public static CardHolderDecision Decide(SaleJournalLine line, SaleFacts facts)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(facts);
        // Les frais de nouvelle carte n'écrivent rien sur la carte : ils ne lient aucun porteur.
        if (line.Type == SaleTypes.NewCardFee)
            return new CardHolderDecision(null, facts.LinkedHolderId, false, false);

        var mismatch = line.HolderId is { } sale && facts.ReplacedCardHolderId is { } replaced && sale != replaced;
        var candidate = line.HolderId ?? facts.ReplacedCardHolderId;
        long? link = null;
        long? effective;
        if (facts.LinkedHolderId is { } linked)
        {
            mismatch |= candidate is not null && candidate != linked;
            effective = linked;
        }
        else
        {
            effective = mismatch ? null : candidate;
            // Le lien suppose une carte émise (ou émise par cette vente).
            if (facts.CardKnown || line.Type == SaleTypes.CardIssue)
                link = effective;
        }

        var missing = effective is null && facts.Profile is { } profile && RequiresHolder(profile.Nature);
        return new CardHolderDecision(link, effective, mismatch, missing);
    }
}
