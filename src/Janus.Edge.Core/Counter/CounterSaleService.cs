using Janus.CardSecurity;
using Janus.Domain.Catalog;
using Janus.Domain.Offline;
using Janus.Domain.Organizations;
using Janus.Domain.Sales;
using Janus.Domain.Subscriptions;
using Janus.Edge.Hardware;

namespace Janus.Edge.Counter;

/// <summary>
/// Logiciel du guichet (ADR-010 §2.6, §2.7 et §6 ; lot 7.2b, décisions H1 à H5) : il vend, écrit la carte et tient son
/// journal signé et chaîné, avec ou sans réseau.
/// </summary>
/// <remarks>
/// <para><b>Journal avant la carte (H2).</b> La ligne de vente est construite entière, signée et inscrite « en attente »
/// avant toute écriture de la carte : numéro = dernière vente confirmée + 1, chaînage sur la dernière vente confirmée,
/// compteur de la carte = compteur lu + 1, sceau d'écriture calculé d'avance par le SAM. Puis la carte est écrite en tout
/// ou rien, et la vente confirmée. Seules les ventes confirmées sont chaînées et envoyées.</para>
/// <para><b>Carte retirée.</b> La vente reste en attente. <see cref="ResolvePending"/> relit la carte : écrite, la vente est
/// confirmée ; intacte, la même écriture est rejouée ; modifiée entre-temps, la vente est abandonnée. Une vente abandonnée
/// n'a jamais quitté le guichet : son numéro est réutilisé.</para>
/// <para><b>Contrôles (H3).</b> Le guichet refuse avant d'écrire ce que la plateforme relèverait : emplacement libre (G7),
/// début dans les 30 journées (G6), prix de la grille, justificatif d'un profil non civil, profil actif, fin réelle et prix
/// identiques à ceux affichés avant le paiement. Les règles sont celles du domaine (<see cref="SaleRules"/>,
/// <see cref="SubscriptionTerm"/>, <see cref="ProfileEndRule"/>).</para>
/// </remarks>
public sealed class CounterSaleService
{
    private readonly ICardReader _reader;
    private readonly ICounterSecureModule _secureModule;
    private readonly ICounterJournal _journal;
    private readonly ICardPersonalizer _personalizer;
    private readonly TimeProvider _timeProvider;
    private readonly ServiceDayClock _clock;

    /// <summary>Crée le logiciel d'un guichet.</summary>
    /// <param name="reader">Lecteur de cartes.</param>
    /// <param name="secureModule">SAM du guichet.</param>
    /// <param name="journal">Journal local signé.</param>
    /// <param name="personalizer">Encodeur des cartes vierges.</param>
    /// <param name="timeProvider">Horloge du guichet.</param>
    /// <param name="clock">Journée de service.</param>
    /// <param name="counterCode">Code du guichet enrôlé.</param>
    public CounterSaleService(
        ICardReader reader,
        ICounterSecureModule secureModule,
        ICounterJournal journal,
        ICardPersonalizer personalizer,
        TimeProvider timeProvider,
        ServiceDayClock clock,
        string counterCode)
    {
        _reader = reader ?? throw new ArgumentNullException(nameof(reader));
        _secureModule = secureModule ?? throw new ArgumentNullException(nameof(secureModule));
        _journal = journal ?? throw new ArgumentNullException(nameof(journal));
        _personalizer = personalizer ?? throw new ArgumentNullException(nameof(personalizer));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        if (!OrganizationCodes.IsValidTerminalCode(counterCode))
            throw new ArgumentException("Invalid counter code.", nameof(counterCode));
        CounterCode = counterCode;
    }

    /// <summary>Code du guichet.</summary>
    public string CounterCode { get; }

    // ------------------------------------------------------------------ émission

    /// <summary>
    /// Émet une carte vierge : profil attribué, scellé, sans transaction carte (compteur 0, ADR-010 §10.1). Une carte de
    /// remplacement cite la carte perdue ou volée.
    /// </summary>
    public CounterSaleOutcome IssueCard(CardIssueRequest request, CounterCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(catalog);
        if (_journal.PendingEntry() is { } pending)
            return CounterSaleOutcome.Refused(CounterRefusals.PendingSale, pending);
        var soldAt = Now();
        var saleDay = _clock.ServiceDayOf(soldAt);
        var uid = NormalizeUid(request.CardUid);
        var replaced = request.ReplacedCardUid is null ? null : NormalizeUid(request.ReplacedCardUid);
        if (catalog.ServiceDay > saleDay)
            return CounterSaleOutcome.Refused(CounterRefusals.CatalogNotUsable);
        if (replaced == uid)
            return CounterSaleOutcome.Refused(CounterRefusals.WrongCard);
        if (request.CardLastServiceDay < saleDay)
            return CounterSaleOutcome.Refused(CounterRefusals.InvalidCardLastServiceDay);
        if (_personalizer.IsPersonalized(uid))
            return CounterSaleOutcome.Refused(CounterRefusals.CardNotBlank);
        var attribution = Attribute(catalog, request.ProfileCode, request.Proof, request.HolderId, saleDay);
        if (attribution.Refusal is { } refusal)
            return CounterSaleOutcome.Refused(refusal);

        var environment = new CardEnvironmentFile(request.CardLastServiceDay, attribution.Profile!,
            _secureModule.SealEnvironment(uid, request.CardLastServiceDay, attribution.Profile!));
        var position = _journal.LastConfirmed();
        var entry = Sign(new SaleJournalLine
        {
            CounterCode = CounterCode,
            SaleNumber = position.SaleNumber + 1,
            PreviousHash = position.LineHash,
            SoldAt = soldAt,
            Type = SaleTypes.CardIssue,
            CardUid = uid,
            HolderId = attribution.HolderId,
            ProofId = attribution.ProofId,
            ProfileCode = attribution.Profile!.ProfileCode,
            ProfileLastServiceDay = attribution.Profile.LastServiceDay,
            CardLastServiceDay = request.CardLastServiceDay,
            ReplacedCardUid = replaced,
            AmountMillimes = 0,
        }) with
        { WrittenEnvironment = environment };
        if (!TryAddPending(entry, out var sequence))
            return CounterSaleOutcome.Refused(CounterRefusals.JournalUnavailable);

        try
        {
            _personalizer.Personalize(uid, environment);
        }
        catch (CardOperationException)
        {
            // Personnalisation interrompue : sans carte personnalisée, rien n'a été remis au client, la vente est abandonnée.
            if (!_personalizer.IsPersonalized(uid))
            {
                _ = TryJournal(() => _journal.Abandon(sequence, CounterAbandonReasons.CardNotPersonalized));
                return CounterSaleOutcome.Refused(CounterRefusals.CardWriteInterrupted, EntryOf(sequence));
            }
        }
        return Confirm(sequence, proof: null);
    }

    // ------------------------------------------------------------------ abonnement

    /// <summary>Devis pour la carte présente : prix et fin réelle à afficher avant le paiement (ADR-010 §2.5).</summary>
    public CounterQuote QuoteSubscription(SubscriptionRequest request, CounterCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(catalog);
        var (card, refusal) = ReadPresentCard();
        if (card is null)
            return CounterQuote.Refused(refusal!);
        card.Session.Abort();
        return Quote(card.Readout, request, catalog, _clock.ServiceDayOf(Now())).Quote;
    }

    /// <summary>
    /// Vend un abonnement sur la carte présente. Le prix et la fin réelle doivent être ceux du devis affiché : sinon la vente
    /// est refusée (<see cref="CounterRefusals.QuoteChanged"/>) et rien n'est écrit.
    /// </summary>
    public CounterSaleOutcome SellSubscription(SubscriptionRequest request, CounterCatalog catalog, int expectedAmountMillimes, DateOnly expectedLastServiceDay)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(catalog);
        if (_journal.PendingEntry() is { } pending)
            return CounterSaleOutcome.Refused(CounterRefusals.PendingSale, pending);
        var (card, readRefusal) = ReadPresentCard();
        if (card is null)
            return CounterSaleOutcome.Refused(readRefusal!);
        var soldAt = Now();
        var (quote, product) = Quote(card.Readout, request, catalog, _clock.ServiceDayOf(soldAt));
        if (!quote.IsAllowed || quote.AmountMillimes != expectedAmountMillimes || quote.LastServiceDay != expectedLastServiceDay)
        {
            card.Session.Abort();
            return CounterSaleOutcome.Refused(quote.Refusal ?? CounterRefusals.QuoteChanged);
        }

        var profile = card.Readout.Environment.Profile;
        var draft = new SaleJournalLine
        {
            CounterCode = CounterCode,
            SaleNumber = 1,
            PreviousHash = SaleJournalFormat.GenesisHash,
            SoldAt = soldAt,
            Type = SaleTypes.Subscription,
            CardUid = card.Uid,
            ProfileCode = profile.ProfileCode,
            ProfileLastServiceDay = profile.LastServiceDay,
            ProductCode = product!.Code,
            ContractIndex = quote.ContractIndex,
            FirstServiceDay = quote.FirstServiceDay,
            LastServiceDay = quote.LastServiceDay,
            AmountMillimes = quote.AmountMillimes!.Value,
            GridVersion = quote.GridVersion,
        };
        return WriteCard(card, draft, sale => (null, new SubscriptionContract(quote.ContractIndex!.Value, product.Code,
            quote.FirstServiceDay!.Value, quote.LastServiceDay!.Value, product.Perimeter, product.Variant, sale)));
    }

    // ------------------------------------------------------------------ renouvellement de profil

    /// <summary>Renouvelle le profil de la carte présente (fichier 01 réécrit et scellé, transaction carte).</summary>
    public CounterSaleOutcome RenewProfile(ProfileRenewalRequest request, CounterCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(catalog);
        if (_journal.PendingEntry() is { } pending)
            return CounterSaleOutcome.Refused(CounterRefusals.PendingSale, pending);
        var (card, readRefusal) = ReadPresentCard();
        if (card is null)
            return CounterSaleOutcome.Refused(readRefusal!);
        var soldAt = Now();
        var saleDay = _clock.ServiceDayOf(soldAt);
        var attribution = Attribute(catalog, request.ProfileCode, request.Proof, request.HolderId, saleDay);
        if ((CheckCardAndCatalog(card.Readout, catalog, saleDay) ?? attribution.Refusal) is { } refusal)
        {
            card.Session.Abort();
            return CounterSaleOutcome.Refused(refusal);
        }
        var cardLast = card.Readout.Environment.CardLastServiceDay;
        var environment = new CardEnvironmentFile(cardLast, attribution.Profile!, _secureModule.SealEnvironment(card.Uid, cardLast, attribution.Profile!));
        var draft = new SaleJournalLine
        {
            CounterCode = CounterCode,
            SaleNumber = 1,
            PreviousHash = SaleJournalFormat.GenesisHash,
            SoldAt = soldAt,
            Type = SaleTypes.ProfileRenewal,
            CardUid = card.Uid,
            HolderId = attribution.HolderId,
            ProofId = attribution.ProofId,
            ProfileCode = attribution.Profile!.ProfileCode,
            ProfileLastServiceDay = attribution.Profile.LastServiceDay,
            AmountMillimes = 0,
        };
        return WriteCard(card, draft, _ => (environment, null));
    }

    // ------------------------------------------------------------------ perte et vol

    /// <summary>
    /// Reconstitue un abonnement de la carte perdue ou volée sur la carte de remplacement présente (ADR-010 §2.7) : à 0,
    /// même produit et même dernière journée, à partir de la journée de la reconstitution. L'emplacement d'origine est repris
    /// s'il est libre ; sinon, le premier libre (guichet guidé 1b-2 : un abonnement a pu être vendu sur la nouvelle carte avant
    /// la réception d'une vente en retard de l'ancienne). Carte pleine : refus <see cref="CounterRefusals.CardFull"/>.
    /// </summary>
    public CounterSaleOutcome Reconstitute(ReconstitutionRequest request, CounterCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(request.OriginalSale);
        if (_journal.PendingEntry() is { } pending)
            return CounterSaleOutcome.Refused(CounterRefusals.PendingSale, pending);
        var (card, readRefusal) = ReadPresentCard();
        if (card is null)
            return CounterSaleOutcome.Refused(readRefusal!);
        var soldAt = Now();
        var saleDay = _clock.ServiceDayOf(soldAt);
        var product = catalog.Product(request.ProductCode);
        var slot = SaleRules.IsSlotFree(Slots(card.Readout), request.ContractIndex, saleDay)
            ? request.ContractIndex
            : SaleRules.ChooseSlot(Slots(card.Readout), saleDay);
        var refusal = CheckCardAndCatalog(card.Readout, catalog, saleDay)
            ?? (product is null ? CounterRefusals.NotInGrid
                : request.LastServiceDay < saleDay ? CounterRefusals.ContractEnded
                : slot is null ? CounterRefusals.CardFull
                : null);
        if (refusal is not null)
        {
            card.Session.Abort();
            return CounterSaleOutcome.Refused(refusal);
        }

        var first = SaleRules.ReconstitutionFirstDay(saleDay, request.OriginalFirstServiceDay);
        var profile = card.Readout.Environment.Profile;
        var draft = new SaleJournalLine
        {
            CounterCode = CounterCode,
            SaleNumber = 1,
            PreviousHash = SaleJournalFormat.GenesisHash,
            SoldAt = soldAt,
            Type = SaleTypes.Reconstitution,
            CardUid = card.Uid,
            ProfileCode = profile.ProfileCode,
            ProfileLastServiceDay = profile.LastServiceDay,
            ProductCode = product!.Code,
            ContractIndex = slot,
            FirstServiceDay = first,
            LastServiceDay = request.LastServiceDay,
            OriginalSaleCounterCode = request.OriginalSale.EquipmentId,
            OriginalSaleNumber = request.OriginalSale.SaleNumber,
            AmountMillimes = 0,
        };
        return WriteCard(card, draft, sale => (null, new SubscriptionContract(slot!.Value, product.Code, first,
            request.LastServiceDay, product.Perimeter, product.Variant, sale)));
    }

    /// <summary>
    /// Encaisse les frais de nouvelle carte d'un remplacement après perte ou vol (G5) : une vente sans écriture carte, au
    /// montant de la grille.
    /// </summary>
    public CounterSaleOutcome ChargeNewCardFee(string cardUid, string replacedCardUid, CounterCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        if (_journal.PendingEntry() is { } pending)
            return CounterSaleOutcome.Refused(CounterRefusals.PendingSale, pending);
        var soldAt = Now();
        var saleDay = _clock.ServiceDayOf(soldAt);
        var uid = NormalizeUid(cardUid);
        var replaced = NormalizeUid(replacedCardUid);
        if (catalog.ServiceDay > saleDay || catalog.Grid is not { } grid)
            return CounterSaleOutcome.Refused(CounterRefusals.CatalogNotUsable);
        if (uid == replaced)
            return CounterSaleOutcome.Refused(CounterRefusals.WrongCard);

        var position = _journal.LastConfirmed();
        var entry = Sign(new SaleJournalLine
        {
            CounterCode = CounterCode,
            SaleNumber = position.SaleNumber + 1,
            PreviousHash = position.LineHash,
            SoldAt = soldAt,
            Type = SaleTypes.NewCardFee,
            CardUid = uid,
            ReplacedCardUid = replaced,
            AmountMillimes = grid.NewCardFeeMillimes,
            GridVersion = grid.Version,
        });
        return TryAddPending(entry, out var sequence)
            ? Confirm(sequence, proof: null)
            : CounterSaleOutcome.Refused(CounterRefusals.JournalUnavailable);
    }

    // ------------------------------------------------------------------ passage de remplacement (lot 7.2b-2, H19)

    /// <summary>
    /// Émet la carte de remplacement d'après le plan de la plateforme (H19) : elle cite la carte perdue ou volée et reçoit
    /// le profil de sa dernière attribution (fin recalculée le jour de l'émission). Un nouveau justificatif remplace celui du
    /// plan s'il ne justifie plus le profil. Le porteur est celui de la carte perdue (G8).
    /// </summary>
    public CounterSaleOutcome IssueReplacementCard(CounterReplacementPlan plan, string newCardUid, CounterCatalog catalog, CounterProof? proof = null)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(catalog);
        if (plan.ReplacementCardUid is not null || HasConfirmed(e => e.Line.Type == SaleTypes.CardIssue && e.Line.ReplacedCardUid == NormalizeUid(plan.CardUid)))
            return CounterSaleOutcome.Refused(CounterRefusals.AlreadyReplaced);
        if (plan.Profile is not { } profile)
            return CounterSaleOutcome.Refused(CounterRefusals.NoReplacementProfile);
        if (profile.CardLastServiceDay is not { } cardLastServiceDay)
            return CounterSaleOutcome.Refused(CounterRefusals.InvalidCardLastServiceDay);
        var planProof = profile is { ProofId: { } proofId, HolderId: { } holderId } ? new CounterProof(holderId, proofId, profile.ProofLastValidDay) : null;
        return IssueCard(new CardIssueRequest
        {
            CardUid = newCardUid,
            ProfileCode = profile.ProfileCode,
            CardLastServiceDay = cardLastServiceDay,
            Proof = proof ?? planProof,
            HolderId = profile.HolderId,
            ReplacedCardUid = plan.CardUid,
        }, catalog);
    }

    /// <summary>
    /// Termine le passage de remplacement avec la carte de remplacement présente (H19) : chaque abonnement du plan est
    /// reconstitué, puis les frais de nouvelle carte sont encaissés, avec des numéros de vente consécutifs. Ce qui est déjà
    /// fait (vente confirmée au journal, frais déjà encaissés) n'est pas refait : après une interruption, l'agent relance le
    /// même passage. Les opérations s'arrêtent au premier refus, qui est la dernière issue rendue.
    /// </summary>
    public IReadOnlyList<CounterSaleOutcome> CompleteReplacement(CounterReplacementPlan plan, CounterCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(catalog);
        if (_journal.PendingEntry() is { } pending)
            return [CounterSaleOutcome.Refused(CounterRefusals.PendingSale, pending)];
        var (card, readRefusal) = ReadPresentCard();
        if (card is null)
            return [CounterSaleOutcome.Refused(readRefusal!)];
        card.Session.Abort();
        var lost = NormalizeUid(plan.CardUid);
        var present = card.Uid;
        // La carte présente doit être la carte de remplacement de ce plan (émise ici ou connue de la plateforme).
        if (present != plan.ReplacementCardUid
            && !HasConfirmed(e => e.Line.Type == SaleTypes.CardIssue && e.Line.CardUid == present && e.Line.ReplacedCardUid == lost))
            return [CounterSaleOutcome.Refused(CounterRefusals.WrongCard)];

        var outcomes = new List<CounterSaleOutcome>();
        foreach (var contract in plan.Contracts)
        {
            if (HasConfirmed(e => e.Line.Type == SaleTypes.Reconstitution && e.Line.CardUid == present
                && e.Line.OriginalSaleCounterCode == contract.OriginalSale.EquipmentId && e.Line.OriginalSaleNumber == contract.OriginalSale.SaleNumber))
                continue;
            var outcome = Reconstitute(contract, catalog);
            outcomes.Add(outcome);
            if (!outcome.Succeeded)
                return outcomes;
        }
        if (!plan.NewCardFeeCharged && !HasConfirmed(e => e.Line.Type == SaleTypes.NewCardFee && e.Line.ReplacedCardUid == lost))
            outcomes.Add(ChargeNewCardFee(present, lost, catalog));
        return outcomes;
    }

    /// <summary>Carte perdue ou volée que cette carte remplace, d'après une émission confirmée au journal de ce guichet ; sinon null.</summary>
    public string? ReplacedCardOf(string cardUid)
    {
        var uid = NormalizeUid(cardUid);
        return _journal.Entries.LastOrDefault(e => e.Status == CounterJournalStatus.Confirmed
            && e.Line.Type == SaleTypes.CardIssue && e.Line.CardUid == uid)?.Line.ReplacedCardUid;
    }

    /// <summary>Les frais du remplacement de cette carte perdue sont-ils confirmés au journal de ce guichet (dernière étape du passage) ?</summary>
    public bool HasChargedNewCardFee(string lostCardUid)
    {
        var lost = NormalizeUid(lostCardUid);
        return HasConfirmed(e => e.Line.Type == SaleTypes.NewCardFee && e.Line.ReplacedCardUid == lost);
    }

    /// <summary>
    /// Reste-t-il quelque chose à faire sur cette carte de remplacement ? Lecture seule, avec les conditions de
    /// <see cref="CompleteReplacement"/> : vrai exactement quand il aurait une vente à faire.
    /// </summary>
    public bool IsReplacementIncomplete(CounterReplacementPlan plan, string replacementCardUid)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var present = NormalizeUid(replacementCardUid);
        return (!plan.NewCardFeeCharged && !HasChargedNewCardFee(plan.CardUid))
            || plan.Contracts.Any(contract => !HasConfirmed(e => e.Line.Type == SaleTypes.Reconstitution && e.Line.CardUid == present
                && e.Line.OriginalSaleCounterCode == contract.OriginalSale.EquipmentId && e.Line.OriginalSaleNumber == contract.OriginalSale.SaleNumber));
    }

    private bool HasConfirmed(Func<CounterJournalEntry, bool> predicate) =>
        _journal.Entries.Any(e => e.Status == CounterJournalStatus.Confirmed && predicate(e));

    // ------------------------------------------------------------------ vente en attente

    /// <summary>
    /// Tranche la vente en attente avec la carte présente : écrite, elle est confirmée ; intacte, la même écriture est
    /// rejouée (même ligne, même numéro, même sceau) ; modifiée entre-temps, elle est abandonnée.
    /// </summary>
    public CounterSaleOutcome ResolvePending()
    {
        if (_journal.PendingEntry() is not { } pending)
            return CounterSaleOutcome.Refused(CounterRefusals.NoPendingSale);
        var line = pending.Line;
        if (!SaleTypes.WritesCard(line.Type))
        {
            if (line.Type == SaleTypes.CardIssue && !_personalizer.IsPersonalized(line.CardUid))
            {
                _ = TryJournal(() => _journal.Abandon(pending.Sequence, CounterAbandonReasons.CardNotPersonalized));
                return CounterSaleOutcome.Refused(CounterRefusals.CardWriteInterrupted, EntryOf(pending.Sequence));
            }
            return Confirm(pending.Sequence, proof: null);
        }

        var (card, refusal) = ReadPresentCard();
        if (card is null)
            return CounterSaleOutcome.Refused(refusal!, pending);
        if (card.Uid != line.CardUid)
        {
            card.Session.Abort();
            return CounterSaleOutcome.Refused(CounterRefusals.WrongCard, pending);
        }
        var counter = card.Readout.TransactionCounter;
        if (counter == line.CardCounter && ShowsWrite(card.Readout, pending))
        {
            card.Session.Abort();
            return Confirm(pending.Sequence, new CardTransactionProof(counter, line.CardSeal!, (byte)line.KeyVersion!.Value));
        }
        if (counter == line.CardCounter - 1)
            return CommitAndConfirm(card.Session, pending.Sequence);

        card.Session.Abort();
        _ = TryJournal(() => _journal.Abandon(pending.Sequence, CounterAbandonReasons.CardChanged));
        return CounterSaleOutcome.Refused(CounterRefusals.CardChanged, EntryOf(pending.Sequence));
    }

    /// <summary>
    /// Abandonne la vente en attente sur décision de l'agent (client parti) : elle n'est jamais envoyée et son numéro sera
    /// réutilisé. Si la carte avait pourtant été écrite, la plateforme le relève (trou de compteur de la carte).
    /// </summary>
    /// <returns>L'entrée abandonnée, ou null s'il n'y avait rien en attente.</returns>
    /// <exception cref="JournalUnavailableException">Journal indisponible.</exception>
    public CounterJournalEntry? AbandonPending()
    {
        if (_journal.PendingEntry() is not { } pending)
            return null;
        _journal.Abandon(pending.Sequence, CounterAbandonReasons.AgentDecision);
        return EntryOf(pending.Sequence);
    }

    // ------------------------------------------------------------------ écriture

    private sealed record PresentCard(ICardSession Session, string Uid, CardReadout Readout);

    private sealed record Attribution(string? Refusal, CardProfile? Profile, long? HolderId, long? ProofId);

    // Ligne entière, signée et inscrite en attente avant d'écrire la carte (H2).
    private CounterSaleOutcome WriteCard(PresentCard card, SaleJournalLine draft, Func<SaleReference, (CardEnvironmentFile? Environment, SubscriptionContract? Contract)> files)
    {
        var position = _journal.LastConfirmed();
        var number = position.SaleNumber + 1;
        var (environment, contract) = files(new SaleReference(CounterCode, number));
        var contractFile = contract is null ? null : new CardContractFile(contract, _secureModule.SealContract(card.Uid, contract));
        var cardCounter = card.Readout.TransactionCounter + 1;
        var context = new CardWriteContext(draft.SoldAt, CounterCode, number, contract?.Index);
        var line = draft with
        {
            SaleNumber = number,
            PreviousHash = position.LineHash,
            CardCounter = cardCounter,
            CardSeal = _secureModule.PredictCardWriteSeal(card.Uid, context.ToSealed(cardCounter)),
            KeyVersion = _secureModule.KeyVersion,
        };
        var entry = Sign(line) with { WrittenEnvironment = environment, WrittenContract = contractFile };
        if (!TryAddPending(entry, out var sequence))
        {
            card.Session.Abort();
            return CounterSaleOutcome.Refused(CounterRefusals.JournalUnavailable);
        }
        return CommitAndConfirm(card.Session, sequence);
    }

    private CounterSaleOutcome CommitAndConfirm(ICardSession session, long sequence)
    {
        var entry = EntryOf(sequence);
        var line = entry.Line;
        CardTransactionProof proof;
        try
        {
            if (entry.WrittenEnvironment is { } environment)
                session.StageEnvironment(environment);
            if (entry.WrittenContract is { } contract)
                session.StageContract(contract);
            proof = session.CommitCardWrite(new CardWriteContext(line.SoldAt, line.CounterCode, line.SaleNumber, line.ContractIndex));
        }
        catch (CardOperationException)
        {
            // Carte retirée : la vente reste en attente, à trancher en présentant à nouveau la carte.
            return CounterSaleOutcome.Refused(CounterRefusals.CardWriteInterrupted, entry);
        }
        if (proof.TransactionCounter != line.CardCounter || proof.TransactionMac != line.CardSeal || proof.KeyVersion != line.KeyVersion)
            throw new InvalidOperationException("The card write proof does not match the signed sale.");
        return Confirm(sequence, proof);
    }

    private CounterSaleOutcome Confirm(long sequence, CardTransactionProof? proof)
    {
        var fault = TryJournal(() => _journal.Confirm(sequence));
        return new CounterSaleOutcome { Entry = EntryOf(sequence), Proof = proof, EquipmentFault = fault };
    }

    private CounterJournalEntry Sign(SaleJournalLine line)
    {
        if (SaleJournalFormat.Validate(line) is { } field)
            throw new InvalidOperationException($"The counter built a malformed sale ({field}).");
        var canonical = SaleJournalFormat.Canonical(line);
        return new CounterJournalEntry
        {
            Line = line,
            Canonical = canonical,
            LineHash = SaleJournalFormat.Hash(canonical),
            Signature = _secureModule.SignJournalLine(canonical),
        };
    }

    private bool TryAddPending(CounterJournalEntry entry, out long sequence)
    {
        try
        {
            sequence = _journal.AddPending(entry);
            return true;
        }
        catch (JournalUnavailableException)
        {
            sequence = 0;
            return false;
        }
    }

    private static bool TryJournal(Action write)
    {
        try
        {
            write();
            return false;
        }
        catch (JournalUnavailableException)
        {
            return true;
        }
    }

    private CounterJournalEntry EntryOf(long sequence) => _journal.Entries.Single(e => e.Sequence == sequence);

    // ------------------------------------------------------------------ lecture et règles

    private (PresentCard? Card, string? Refusal) ReadPresentCard()
    {
        var session = _reader.DetectCard();
        if (session is null)
            return (null, CounterRefusals.NoCard);
        var status = _secureModule.Authenticate(session);
        if (status == CardAuthenticationStatus.SecureModuleUnavailable)
            return (null, CounterRefusals.SecureModuleUnavailable);
        if (status != CardAuthenticationStatus.Authenticated)
            return (null, CounterRefusals.CardAuthenticationFailed);
        CardReadout readout;
        try
        {
            readout = session.Read();
        }
        catch (CardOperationException)
        {
            return (null, CounterRefusals.NoCard);
        }
        if (readout.KeyVersion != _secureModule.KeyVersion)
            return (null, CounterRefusals.CardKeyVersionUnsupported);
        if (!_secureModule.VerifyCardData(session.Uid, readout))
            return (null, CounterRefusals.CardDataInvalid);
        try
        {
            _ = readout.ToImage(session.Uid);
        }
        catch (ArgumentException)
        {
            return (null, CounterRefusals.CardDataInvalid);
        }
        return (new PresentCard(session, session.Uid, readout), null);
    }

    private static string? CheckCardAndCatalog(CardReadout readout, CounterCatalog catalog, DateOnly saleDay) =>
        catalog.ServiceDay > saleDay ? CounterRefusals.CatalogNotUsable
        : readout.Environment.CardLastServiceDay < saleDay ? CounterRefusals.CardExpired
        : null;

    private static (CounterQuote Quote, CounterCatalogProduct? Product) Quote(CardReadout readout, SubscriptionRequest request, CounterCatalog catalog, DateOnly saleDay)
    {
        if (CheckCardAndCatalog(readout, catalog, saleDay) is { } refusal)
            return (CounterQuote.Refused(refusal), null);
        if (catalog.Grid is not { } grid)
            return (CounterQuote.Refused(CounterRefusals.CatalogNotUsable), null);
        var profile = readout.Environment.Profile;
        var product = catalog.Product(request.ProductCode);
        var catalogProfile = catalog.Profile(profile.ProfileCode);
        if (product is null || catalogProfile is null || grid.PriceOf(product.Code, profile.ProfileCode) is not { } price)
            return (CounterQuote.Refused(CounterRefusals.NotInGrid), null);
        var first = request.FirstServiceDay ?? saleDay;
        if (first > saleDay.AddDays(SaleRules.MaxStartDelayDays))
            return (CounterQuote.Refused(CounterRefusals.StartOutOfRange), null);
        var term = SubscriptionTerm.Compute(saleDay, first, product.DurationDays, profile);
        if (!term.IsAllowed)
            return (CounterQuote.Refused(term.Refusal!), null);
        if (SaleRules.ChooseSlot(Slots(readout), saleDay) is not { } slot)
            return (CounterQuote.Refused(CounterRefusals.CardFull), null);
        return (new CounterQuote
        {
            AmountMillimes = SaleRules.ExpectedSubscriptionPrice(catalogProfile.Nature, price),
            FirstServiceDay = term.FirstServiceDay,
            LastServiceDay = term.LastServiceDay,
            TruncatedByProfile = term.TruncatedByProfile,
            ContractIndex = slot,
            GridVersion = grid.Version,
        }, product);
    }

    // Attribution d'un profil (émission, renouvellement) : profil actif ; justificatif du porteur pour un profil non civil.
    private static Attribution Attribute(CounterCatalog catalog, string profileCode, CounterProof? proof, long? holderId, DateOnly saleDay)
    {
        var profile = catalog.Profile(profileCode);
        if (profile is null || profile.Status != ProfileStatuses.Active)
            return new Attribution(CounterRefusals.ProfileNotSold, null, null, null);
        switch (profile.Nature)
        {
            case ProfileNatures.Civil:
                return new Attribution(null, new CardProfile(profile.Code, null), holderId, null);
            case ProfileNatures.School or ProfileNatures.University when profile.EndOfYear is null:
                return new Attribution(CounterRefusals.ProfileNotSold, null, null, null);
            case ProfileNatures.School or ProfileNatures.University or ProfileNatures.Free:
                if (proof is null || (holderId is not null && holderId != proof.HolderId)
                    || (profile.Nature == ProfileNatures.Free && (proof.LastValidDay is not { } documentEnd || documentEnd < saleDay)))
                    return new Attribution(CounterRefusals.ProofRequired, null, null, null);
                var last = ProfileEndRule.LastServiceDay(profile.Nature, saleDay, profile.EndOfYear, proof.LastValidDay);
                return new Attribution(null, new CardProfile(profile.Code, last), proof.HolderId, proof.ProofId);
            default:
                return new Attribution(CounterRefusals.ProfileNotSold, null, null, null);
        }
    }

    private static IEnumerable<CardContractSlot> Slots(CardReadout readout) =>
        readout.Contracts.Select(c => new CardContractSlot(c.Contract.Index, c.Contract.LastServiceDay));

    private static bool ShowsWrite(CardReadout readout, CounterJournalEntry pending) =>
        (pending.WrittenEnvironment is not { } environment || readout.Environment.Seal == environment.Seal)
        && (pending.WrittenContract is not { } contract
            || readout.Contracts.Any(c => c.Contract.Index == contract.Contract.Index && c.Seal == contract.Seal));

    private DateTimeOffset Now() => DateTimeOffset.FromUnixTimeMilliseconds(_timeProvider.GetUtcNow().ToUnixTimeMilliseconds());

    private static string NormalizeUid(string uid)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(uid);
        var normalized = Convert.ToHexString(JanusCardKeys.UidBytes(uid));
        if (!SaleJournalFormat.IsValidCardUid(normalized))
            throw new ArgumentException("Invalid card UID.", nameof(uid));
        return normalized;
    }
}
