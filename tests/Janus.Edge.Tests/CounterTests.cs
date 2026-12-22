using Janus.CardSecurity;
using Janus.Domain.Catalog;
using Janus.Domain.Sales;
using Janus.Domain.Subscriptions;
using Janus.Edge.Conformance;
using Janus.Edge.Counter;
using Janus.Edge.Hardware;
using Janus.Edge.Simulated;

namespace Janus.Edge.Tests;

/// <summary>
/// Lot 7.2b-1 — Guichet simulé (ADR-010 §2.6, §2.7, §6.3 ; décisions H1 à H5) : émission, abonnement, renouvellement,
/// reconstitution et frais ; journal signé et chaîné écrit avant la carte ; carte retirée, réponse perdue, abandon ; contrôles
/// avant écriture ; file d'envoi ordonnée.
/// </summary>
public sealed class CounterTests : IDisposable
{
    private static readonly DateOnly Today = new(2026, 12, 7);
    private readonly CounterTestRig _rig = new();

    public void Dispose() => _rig.Dispose();

    // ------------------------------------------------------------------ émission et abonnement

    [Fact]
    public void Ctr01_IssueCard_PersonalizesWithoutCardTransaction_AndJournalsASignedGenesisLine()
    {
        var outcome = _rig.Counter.IssueCard(CounterTestRig.IssueRequest(), CounterTestRig.Catalog());

        Assert.True(outcome.Succeeded);
        Assert.Null(outcome.Proof);
        var card = _rig.Personalizer.Issued[EdgeTestRig.Uid];
        Assert.Equal(0, card.TransactionCounter);
        Assert.True(CounterTestRig.DataSealsValid(card));
        var entry = Assert.Single(_rig.Journal.Entries);
        Assert.Equal(CounterJournalStatus.Confirmed, entry.Status);
        Assert.Equal(SaleTypes.CardIssue, entry.Line.Type);
        Assert.Equal(1, entry.Line.SaleNumber);
        Assert.Equal(SaleJournalFormat.GenesisHash, entry.Line.PreviousHash);
        Assert.Equal("CIVIL", entry.Line.ProfileCode);
        Assert.Null(entry.Line.ProfileLastServiceDay);
        Assert.Null(entry.Line.CardCounter);
        Assert.True(SaleJournalFormat.VerifySignature(_rig.Sam.JournalPublicKey, entry.Canonical, entry.Signature));
    }

    [Fact]
    public void Ctr02_Subscription_WritesTheCardOnce_WithASealTheCentralSamVerifies_AndChainsToTheIssue()
    {
        var card = _rig.Issue();
        var outcome = _rig.Sell(card);

        Assert.True(outcome.Succeeded);
        Assert.Equal(1, card.TransactionCounter);
        var contract = Assert.Single(card.Contracts).Contract;
        Assert.Equal(new SaleReference(CounterTestRig.Code, 2), contract.Sale);
        Assert.Equal(Today, contract.FirstServiceDay);
        Assert.Equal(Today.AddDays(29), contract.LastServiceDay);
        Assert.True(contract.Perimeter.WholeNetwork);
        Assert.True(CounterTestRig.DataSealsValid(card));

        var line = outcome.Entry!.Line;
        Assert.Equal(SaleTypes.Subscription, line.Type);
        Assert.Equal(60_000, line.AmountMillimes);
        Assert.Equal(3, line.GridVersion);
        Assert.Equal(1, line.CardCounter);
        Assert.Equal(outcome.Proof!.TransactionMac, line.CardSeal);
        // Le sceau d'écriture lie la vente (guichet, numéro, emplacement) au compteur 1 : la plateforme le vérifie.
        Assert.True(JanusCardSeals.VerifyCardWriteSeal(SimulationKeySet.Test.MacMasterKey(), card.Uid,
            new SealedCardWrite(line.SoldAt, CounterTestRig.Code, 1, 2, 0), line.CardSeal));
        Assert.Equal(_rig.Journal.Entries[0].LineHash, line.PreviousHash);
    }

    [Fact]
    public void Ctr03_TheBorneAcceptsTheSoldContract_AndItsPassageContinuesTheCounterSequence()
    {
        var card = _rig.Issue();
        _rig.Sell(card);

        var borne = new EdgeTestRig(clock: new ManualClock(CounterTestRig.T0.AddMinutes(30)));
        var passage = borne.Tap(card);

        Assert.True(passage.Decision.IsAccepted);
        Assert.Equal(new SaleReference(CounterTestRig.Code, 2), passage.Decision.Sale);
        Assert.Equal(1, borne.Journal.Entries[0].CardTransactionCounter);
        Assert.Equal(2, passage.Proof!.TransactionCounter);
    }

    [Fact]
    public void Ctr04_TheQuoteShowsTheRealEnd_TruncatedByTheProfile_AtFullPrice_AndAChangedQuoteIsRefusedWithoutWriting()
    {
        _rig.Clock.Now = new DateTimeOffset(2027, 6, 20, 8, 0, 0, TimeSpan.Zero);
        var june = new DateOnly(2027, 6, 20);
        var card = _rig.Issue(profile: "SCOLAIRE", proof: new CounterProof(7, 70, null), catalogDay: june);
        Assert.Equal(new DateOnly(2027, 6, 30), card.Environment.Profile.LastServiceDay);

        _rig.Reader.Present(card);
        var quote = _rig.Counter.QuoteSubscription(new SubscriptionRequest("RESEAU-30"), CounterTestRig.Catalog(june));
        Assert.True(quote.IsAllowed);
        Assert.True(quote.TruncatedByProfile);
        Assert.Equal(new DateOnly(2027, 6, 30), quote.LastServiceDay);
        Assert.Equal(25_000, quote.AmountMillimes);

        var wrongPrice = _rig.Counter.SellSubscription(new SubscriptionRequest("RESEAU-30"), CounterTestRig.Catalog(june), 20_000, quote.LastServiceDay!.Value);
        var wrongEnd = _rig.Counter.SellSubscription(new SubscriptionRequest("RESEAU-30"), CounterTestRig.Catalog(june), 25_000, june.AddDays(29));

        Assert.Equal(CounterRefusals.QuoteChanged, wrongPrice.Refusal);
        Assert.Equal(CounterRefusals.QuoteChanged, wrongEnd.Refusal);
        Assert.Equal(0, card.TransactionCounter);
        Assert.Single(_rig.Journal.Entries); // l'émission seule
    }

    [Fact]
    public void Ctr05_AFreeProfile_PaysZero_AndEndsWithItsProof()
    {
        var card = _rig.Issue(profile: "GRAT", proof: new CounterProof(8, 80, new DateOnly(2027, 3, 31)));
        var outcome = _rig.Sell(card);

        Assert.Equal(new DateOnly(2027, 3, 31), card.Environment.Profile.LastServiceDay);
        Assert.Equal(0, outcome.Entry!.Line.AmountMillimes);
        Assert.Equal(8, _rig.Journal.Entries[0].Line.HolderId);
        Assert.Equal(80, _rig.Journal.Entries[0].Line.ProofId);
    }

    // ------------------------------------------------------------------ contrôles avant écriture (H3)

    [Fact]
    public void Ctr06_AFullCard_IsRefused_AndTheSlotOfAnEndedContractIsReused()
    {
        var card = _rig.Issue();
        for (var i = 0; i < 4; i++)
            Assert.True(_rig.Sell(card).Succeeded);

        _rig.Reader.Present(card);
        var full = _rig.Counter.QuoteSubscription(new SubscriptionRequest("RESEAU-30"), CounterTestRig.Catalog());
        Assert.Equal(CounterRefusals.CardFull, full.Refusal);
        Assert.Equal(4, card.TransactionCounter);

        _rig.Clock.Now = CounterTestRig.T0.AddDays(30); // les quatre contrats ont fini la veille
        var reused = _rig.Sell(card);
        Assert.Equal(0, reused.Entry!.Line.ContractIndex);
        Assert.Equal(5, card.TransactionCounter);
    }

    [Theory]
    [InlineData(30, null)]
    [InlineData(31, CounterRefusals.StartOutOfRange)]
    [InlineData(-1, SubscriptionTermRefusals.StartBeforeSaleDay)]
    public void Ctr07_TheFirstDay_IsBetweenTheSaleDayAndThirtyDaysLater(int offset, string? refusal)
    {
        var card = _rig.Issue();
        _rig.Reader.Present(card);

        var quote = _rig.Counter.QuoteSubscription(new SubscriptionRequest("RESEAU-30", Today.AddDays(offset)), CounterTestRig.Catalog());

        Assert.Equal(refusal, quote.Refusal);
    }

    [Fact]
    public void Ctr08_AProductNotInTheGridForTheCardProfile_IsRefused()
    {
        var card = _rig.Issue(profile: "SCOLAIRE", proof: new CounterProof(7, 70, null));
        _rig.Reader.Present(card);

        Assert.Equal(CounterRefusals.NotInGrid, _rig.Counter.QuoteSubscription(new SubscriptionRequest("L2-7"), CounterTestRig.Catalog()).Refusal);
        Assert.Equal(CounterRefusals.NotInGrid, _rig.Counter.QuoteSubscription(new SubscriptionRequest("INCONNU"), CounterTestRig.Catalog()).Refusal);
    }

    [Fact]
    public void Ctr09_AttributingAProfile_NeedsAnActiveProfile_AndAProofForANonCivilProfile()
    {
        var catalog = CounterTestRig.Catalog();
        Assert.Equal(CounterRefusals.ProofRequired, _rig.Counter.IssueCard(CounterTestRig.IssueRequest(profile: "SCOLAIRE"), catalog).Refusal);
        Assert.Equal(CounterRefusals.ProofRequired, _rig.Counter.IssueCard(
            CounterTestRig.IssueRequest(profile: "GRAT", proof: new CounterProof(8, 80, null)), catalog).Refusal);
        Assert.Equal(CounterRefusals.ProofRequired, _rig.Counter.IssueCard(
            CounterTestRig.IssueRequest(profile: "GRAT", proof: new CounterProof(8, 80, Today.AddDays(-1))), catalog).Refusal);
        Assert.Equal(CounterRefusals.ProofRequired, _rig.Counter.IssueCard(
            CounterTestRig.IssueRequest(profile: "SCOLAIRE", proof: new CounterProof(7, 70, null)) with { HolderId = 9 }, catalog).Refusal);
        Assert.Equal(CounterRefusals.ProfileNotSold, _rig.Counter.IssueCard(CounterTestRig.IssueRequest(profile: "ANCIEN"), catalog).Refusal);
        Assert.Equal(CounterRefusals.CatalogNotUsable, _rig.Counter.IssueCard(CounterTestRig.IssueRequest(), CounterTestRig.Catalog(Today.AddDays(1))).Refusal);
        Assert.Empty(_rig.Journal.Entries);
        Assert.Empty(_rig.Personalizer.Issued);

        _rig.Issue();
        Assert.Equal(CounterRefusals.CardNotBlank, _rig.Counter.IssueCard(CounterTestRig.IssueRequest(), catalog).Refusal);
    }

    [Fact]
    public void Ctr10_ACloneATamperedCardOrAMissingSam_AreRefusedBeforeAnyWrite()
    {
        var card = _rig.Issue();
        _rig.Sell(card);

        _rig.Reader.Present(VirtualCardIssuer.ForgeClone(card));
        Assert.Equal(CounterRefusals.CardAuthenticationFailed, _rig.QuoteRefusal());

        var tampered = VirtualCardIssuer.CaptureState(card);
        VirtualCardIssuer.TamperContract(tampered, new SubscriptionContract(0, "RESEAU-30", Today, Today.AddDays(400),
            SubscriptionPerimeter.Network, SubscriptionVariant.AllDays, new SaleReference(CounterTestRig.Code, 2)));
        _rig.Reader.Present(tampered);
        Assert.Equal(CounterRefusals.CardDataInvalid, _rig.QuoteRefusal());

        _rig.Reader.Present(card);
        _rig.Sam.IsAvailable = false;
        Assert.Equal(CounterRefusals.SecureModuleUnavailable, _rig.QuoteRefusal());

        _rig.Reader.RemoveCard();
        _rig.Sam.IsAvailable = true;
        Assert.Equal(CounterRefusals.NoCard, _rig.QuoteRefusal());
        Assert.Equal(1, card.TransactionCounter);
    }

    // ------------------------------------------------------------------ journal avant la carte (H2)

    [Fact]
    public void Ctr11_TheSaleIsJournaledSignedAndPending_BeforeTheCardIsWritten()
    {
        var card = _rig.Issue();
        CounterJournalEntry? seen = null;
        long counterWhenJournaled = -1;
        _rig.Journal.AfterAddPending = e =>
        {
            seen = e;
            counterWhenJournaled = card.TransactionCounter;
        };

        var outcome = _rig.Sell(card);

        Assert.NotNull(seen);
        Assert.Equal(CounterJournalStatus.Pending, seen.Status);
        Assert.Equal(0, counterWhenJournaled);
        Assert.Equal(seen.Signature, outcome.Entry!.Signature);
        Assert.Equal(CounterJournalStatus.Confirmed, outcome.Entry.Status);
    }

    [Fact]
    public void Ctr12_JournalUnavailable_TheCardIsNeverWritten()
    {
        var card = _rig.Issue();
        _rig.Journal.IsAvailable = false;

        var outcome = _rig.Sell(card, expectSuccess: false);

        Assert.Equal(CounterRefusals.JournalUnavailable, outcome.Refusal);
        Assert.Equal(0, card.TransactionCounter);
        Assert.Empty(card.Contracts);
        Assert.Single(_rig.Journal.Entries);
    }

    [Fact]
    public void Ctr13_CardRemovedBeforeTheWrite_TheSaleStaysPending_ThenTheSameLineIsReplayedOnce()
    {
        var card = _rig.Issue();
        card.TearOnNextCommit = true;

        var interrupted = _rig.Sell(card, expectSuccess: false);
        Assert.Equal(CounterRefusals.CardWriteInterrupted, interrupted.Refusal);
        Assert.Equal(CounterJournalStatus.Pending, interrupted.Entry!.Status);
        Assert.Equal(0, card.TransactionCounter);

        // Une autre vente attend que celle-ci soit tranchée.
        Assert.Equal(CounterRefusals.PendingSale, _rig.Counter.IssueCard(CounterTestRig.IssueRequest(uid: "04FFEEDDCCBBAA"), CounterTestRig.Catalog()).Refusal);

        _rig.Reader.Present(card);
        var resolved = _rig.Counter.ResolvePending();

        Assert.True(resolved.Succeeded);
        Assert.Equal(interrupted.Entry.Sequence, resolved.Entry!.Sequence);
        Assert.Equal(interrupted.Entry.Signature, resolved.Entry.Signature);
        Assert.Equal(CounterJournalStatus.Confirmed, resolved.Entry.Status);
        Assert.Equal(1, card.TransactionCounter);
        Assert.Single(card.Contracts);
        Assert.Equal(2, _rig.Journal.Entries.Count);
    }

    [Fact]
    public void Ctr14_ResponseLostAfterTheWrite_TheRereadCardConfirmsTheSale_WithoutWritingTwice()
    {
        var card = _rig.Issue();
        card.LoseResponseOnNextCommit = true;

        var interrupted = _rig.Sell(card, expectSuccess: false);
        Assert.Equal(CounterRefusals.CardWriteInterrupted, interrupted.Refusal);
        Assert.Equal(1, card.TransactionCounter);

        _rig.Reader.Present(card);
        var resolved = _rig.Counter.ResolvePending();

        Assert.True(resolved.Succeeded);
        Assert.Equal(interrupted.Entry!.Line.CardSeal, resolved.Proof!.TransactionMac);
        Assert.Equal(1, card.TransactionCounter);
    }

    [Fact]
    public async Task Ctr15_AnAbandonedSale_IsNeverSent_AndTheNextSaleReusesItsNumber_ChainedToTheLastConfirmed()
    {
        var card = _rig.Issue();
        card.TearOnNextCommit = true;
        var abandonedLine = _rig.Sell(card, expectSuccess: false).Entry!;
        var abandoned = _rig.Counter.AbandonPending();
        Assert.Equal(CounterJournalStatus.Abandoned, abandoned!.Status);
        Assert.Equal(CounterAbandonReasons.AgentDecision, abandoned.AbandonReason);

        var next = _rig.Sell(card);

        Assert.Equal(2, next.Entry!.Line.SaleNumber);
        Assert.Equal(abandonedLine.Line.SaleNumber, next.Entry.Line.SaleNumber);
        Assert.Equal(_rig.Journal.Entries[0].LineHash, next.Entry.Line.PreviousHash);
        Assert.NotEqual(abandonedLine.Sequence, next.Entry.Sequence);

        var platform = new FakeCounterPlatform();
        Assert.Equal(CounterSyncStatus.UpToDate, (await new CounterUploader(_rig.Journal, platform).SyncAsync()).Status);
        Assert.Equal([1L, 2L], platform.Sent.Select(e => e.Line.SaleNumber));
        Assert.DoesNotContain(platform.Sent, e => e.Sequence == abandonedLine.Sequence);
    }

    [Fact]
    public void Ctr16_TheCardChangedSinceThePendingSale_TheSaleIsAbandoned_AndCanBeSoldAgain()
    {
        var card = _rig.Issue();
        _rig.Sell(card);
        card.TearOnNextCommit = true;
        Assert.Equal(CounterRefusals.CardWriteInterrupted, _rig.Sell(card, expectSuccess: false).Refusal);

        // Le client passe à une borne avec son premier abonnement : le compteur avance (2), sans la vente en attente.
        Assert.True(new EdgeTestRig(clock: new ManualClock(CounterTestRig.T0.AddMinutes(20))).Tap(card).Decision.IsAccepted);

        _rig.Reader.Present(card);
        var resolved = _rig.Counter.ResolvePending();

        Assert.Equal(CounterRefusals.CardChanged, resolved.Refusal);
        Assert.Equal(CounterJournalStatus.Abandoned, resolved.Entry!.Status);
        Assert.Equal(CounterAbandonReasons.CardChanged, resolved.Entry.AbandonReason);
        Assert.Equal(2, card.TransactionCounter);
        var again = _rig.Sell(card);
        Assert.Equal(3, again.Entry!.Line.SaleNumber);
        Assert.Equal(3, again.Entry.Line.CardCounter);
    }

    [Fact]
    public void Ctr17_JournalFailsAfterTheWrite_TheCardIsWritten_TheSaleStaysPending_ThenIsConfirmedFromTheCard()
    {
        var card = _rig.Issue();
        _rig.Journal.AfterAddPending = _ => _rig.Journal.IsAvailable = false;

        var outcome = _rig.Sell(card, expectSuccess: false);

        Assert.True(outcome.Succeeded);
        Assert.True(outcome.EquipmentFault);
        Assert.Equal(CounterJournalStatus.Pending, outcome.Entry!.Status);
        Assert.Equal(1, card.TransactionCounter);

        _rig.Journal.AfterAddPending = null;
        _rig.Journal.IsAvailable = true;
        _rig.Reader.Present(card);
        var resolved = _rig.Counter.ResolvePending();
        Assert.True(resolved.Succeeded);
        Assert.False(resolved.EquipmentFault);
        Assert.Equal(CounterJournalStatus.Confirmed, resolved.Entry!.Status);
        Assert.Equal(1, card.TransactionCounter);
    }

    // ------------------------------------------------------------------ renouvellement, perte et vol

    [Fact]
    public void Ctr18_ProfileRenewal_RewritesTheSealedProfile_InACardTransactionWithoutContractSlot()
    {
        var card = _rig.Issue(profile: "SCOLAIRE", proof: new CounterProof(7, 70, null));
        Assert.Equal(new DateOnly(2027, 6, 30), card.Environment.Profile.LastServiceDay);
        _rig.Clock.Now = new DateTimeOffset(2027, 7, 1, 8, 0, 0, TimeSpan.Zero);

        _rig.Reader.Present(card);
        var outcome = _rig.Counter.RenewProfile(new ProfileRenewalRequest("SCOLAIRE", new CounterProof(7, 71, null)), CounterTestRig.Catalog());

        Assert.True(outcome.Succeeded);
        Assert.Equal(new DateOnly(2028, 6, 30), card.Environment.Profile.LastServiceDay);
        Assert.Equal(1, card.TransactionCounter);
        Assert.True(CounterTestRig.DataSealsValid(card));
        var line = outcome.Entry!.Line;
        Assert.Equal(SaleTypes.ProfileRenewal, line.Type);
        Assert.Null(line.ContractIndex);
        Assert.Equal(71, line.ProofId);
        Assert.True(JanusCardSeals.VerifyCardWriteSeal(SimulationKeySet.Test.MacMasterKey(), card.Uid,
            new SealedCardWrite(line.SoldAt, CounterTestRig.Code, 1, line.SaleNumber, null), line.CardSeal));
    }

    [Fact]
    public void Ctr19_Replacement_ReconstitutesProRata_SameProductSlotAndLastDay_ThenChargesTheFee()
    {
        var lost = _rig.Issue();
        var original = _rig.Sell(lost).Entry!.Line; // vente 2, du 7 décembre au 5 janvier, emplacement 0
        _rig.Clock.Now = CounterTestRig.T0.AddDays(10);
        const string newUid = "04FFEEDDCCBBAA";

        var issue = _rig.Counter.IssueCard(CounterTestRig.IssueRequest(uid: newUid) with { ReplacedCardUid = lost.Uid }, CounterTestRig.Catalog());
        Assert.Equal(lost.Uid, issue.Entry!.Line.ReplacedCardUid);
        var card = _rig.Personalizer.Issued[newUid];
        _rig.Reader.Present(card);
        var reconstitution = _rig.Counter.Reconstitute(new ReconstitutionRequest(new SaleReference(CounterTestRig.Code, original.SaleNumber),
            original.ProductCode!, original.ContractIndex!.Value, original.FirstServiceDay!.Value, original.LastServiceDay!.Value), CounterTestRig.Catalog());
        var fee = _rig.Counter.ChargeNewCardFee(newUid, lost.Uid, CounterTestRig.Catalog());

        Assert.True(reconstitution.Succeeded);
        var line = reconstitution.Entry!.Line;
        Assert.Equal(SaleTypes.Reconstitution, line.Type);
        Assert.Equal(Today.AddDays(10), line.FirstServiceDay);
        Assert.Equal(original.LastServiceDay, line.LastServiceDay);
        Assert.Equal(original.ContractIndex, line.ContractIndex);
        Assert.Equal((CounterTestRig.Code, 2L), (line.OriginalSaleCounterCode!, line.OriginalSaleNumber!.Value));
        Assert.Equal(0, line.AmountMillimes);
        Assert.Equal(1, card.TransactionCounter);

        Assert.True(fee.Succeeded);
        Assert.Equal(SaleTypes.NewCardFee, fee.Entry!.Line.Type);
        Assert.Equal(5_000, fee.Entry.Line.AmountMillimes);
        Assert.Equal(lost.Uid, fee.Entry.Line.ReplacedCardUid);
        Assert.Equal([1L, 2L, 3L, 4L, 5L], _rig.Journal.Entries.Select(e => e.Line.SaleNumber));
        Assert.True(new EdgeTestRig(clock: new ManualClock(CounterTestRig.T0.AddDays(10).AddHours(1))).Tap(card).Decision.IsAccepted);
    }

    [Fact]
    public void Ctr20_AFutureOriginalStart_IsKept_AndAnEndedContract_IsNotReconstituted()
    {
        var card = _rig.Issue();
        _rig.Reader.Present(card);
        var future = _rig.Counter.Reconstitute(new ReconstitutionRequest(new SaleReference("GUICHET-09", 4), "RESEAU-30", 1,
            Today.AddDays(12), Today.AddDays(41)), CounterTestRig.Catalog());
        var ended = _rig.Counter.Reconstitute(new ReconstitutionRequest(new SaleReference("GUICHET-09", 3), "RESEAU-30", 2,
            Today.AddDays(-30), Today.AddDays(-1)), CounterTestRig.Catalog());
        var busySlot = _rig.Counter.Reconstitute(new ReconstitutionRequest(new SaleReference("GUICHET-09", 5), "RESEAU-30", 1,
            Today, Today.AddDays(5)), CounterTestRig.Catalog());

        Assert.Equal(Today.AddDays(12), future.Entry!.Line.FirstServiceDay);
        Assert.Equal(CounterRefusals.ContractEnded, ended.Refusal);
        Assert.Equal(0, busySlot.Entry!.Line.ContractIndex); // emplacement 1 pris : le premier libre
    }

    // ------------------------------------------------------------------ chaîne et envoi (H5)

    [Fact]
    public void Ctr21_TheJournal_IsAContinuousSignedChain_OfWellFormedLines()
    {
        var card = _rig.Issue();
        _rig.Sell(card);
        card.TearOnNextCommit = true;
        _rig.Sell(card, expectSuccess: false);
        _rig.Counter.AbandonPending();
        _rig.Sell(card);
        _rig.Counter.ChargeNewCardFee("04FFEEDDCCBBAA", card.Uid, CounterTestRig.Catalog());

        var confirmed = _rig.Journal.Entries.Where(e => e.Status == CounterJournalStatus.Confirmed).ToList();
        Assert.Equal([1L, 2L, 3L, 4L], confirmed.Select(e => e.Line.SaleNumber));
        var previous = SaleJournalFormat.GenesisHash;
        foreach (var entry in confirmed)
        {
            Assert.Null(SaleJournalFormat.Validate(entry.Line));
            Assert.Equal(SaleJournalFormat.Canonical(entry.Line), entry.Canonical);
            Assert.Equal(SaleJournalFormat.Hash(entry.Canonical), entry.LineHash);
            Assert.Equal(previous, entry.Line.PreviousHash);
            Assert.True(SaleJournalFormat.VerifySignature(_rig.Sam.JournalPublicKey, entry.Canonical, entry.Signature));
            previous = entry.LineHash;
        }
    }

    [Fact]
    public async Task Ctr22_Upload_SendsOnlyConfirmedSales_InOrder_ADuplicateCountsAsAccepted_AndOfflineChangesNothing()
    {
        var card = _rig.Issue();
        _rig.Sell(card);
        _rig.Sell(card);
        card.TearOnNextCommit = true;
        _rig.Sell(card, expectSuccess: false); // vente 4 en attente

        var platform = new FakeCounterPlatform { Offline = true };
        var uploader = new CounterUploader(_rig.Journal, platform, maxSalesPerBatch: 2);
        Assert.Equal(new CounterSyncReport(CounterSyncStatus.Offline, 0), await uploader.SyncAsync());
        Assert.All(_rig.Journal.Entries, e => Assert.Equal(CounterUploadStatus.NotSent, e.Upload));

        platform.Offline = false;
        platform.ResultFor = e => e.Line.SaleNumber == 2 ? SaleResults.Duplicate : SaleResults.Recorded;
        var report = await uploader.SyncAsync();

        Assert.Equal(new CounterSyncReport(CounterSyncStatus.UpToDate, 3), report);
        Assert.Equal([[1L, 2L], [3L]], platform.Batches.Select(b => b.Select(e => e.Line.SaleNumber).ToArray()));
        Assert.Equal(CounterUploadStatus.NotSent, _rig.Journal.PendingEntry()!.Upload);
        Assert.Empty(uploader.Unsent);
    }

    [Theory]
    [InlineData(SaleResults.Conflict)]
    [InlineData(SaleResults.Invalid)]
    public async Task Ctr23_AConflictOrARefusal_StopsTheQueue_UntilAnAdministratorSteps_In(string result)
    {
        var card = _rig.Issue();
        _rig.Sell(card);
        _rig.Sell(card);
        var platform = new FakeCounterPlatform { ResultFor = e => e.Line.SaleNumber == 2 ? result : SaleResults.Recorded };
        var uploader = new CounterUploader(_rig.Journal, platform);

        var report = await uploader.SyncAsync();
        Assert.Equal(CounterSyncStatus.Stopped, report.Status);
        Assert.Equal(CounterUploadStatus.Stopped, _rig.Journal.Entries[1].Upload);
        Assert.Equal(result, _rig.Journal.Entries[1].UploadResult);

        _rig.Sell(card);
        Assert.Equal(CounterSyncStatus.Stopped, (await uploader.SyncAsync()).Status);
        Assert.Single(platform.Batches);
        Assert.Equal(CounterUploadStatus.NotSent, _rig.Journal.Entries[^1].Upload);
    }

    // ------------------------------------------------------------------ passage de remplacement (lot 7.2b-2, H19)

    private const string NewUid = "04FFEEDDCCBBAA";

    /// <summary>Plan de la plateforme pour la carte perdue : profil SCOLAIRE du porteur 17 et le contrat de la vente 2.</summary>
    private static CounterReplacementPlan PlanFor(VirtualDesfireCard lost, SaleJournalLine original, bool feeCharged = false, string? replacement = null) => new(
        lost.Uid,
        new CounterReplacementProfile("SCOLAIRE", new DateOnly(2031, 12, 31), 17, 5, new DateOnly(2027, 6, 30)),
        [new ReconstitutionRequest(new SaleReference(CounterTestRig.Code, original.SaleNumber), original.ProductCode!, original.ContractIndex!.Value,
            original.FirstServiceDay!.Value, original.LastServiceDay!.Value)],
        5_000, feeCharged, replacement, UnreceivedContracts: 0);

    [Fact]
    public void Ctr24_TheReplacementPassage_IssuesFromThePlan_ThenReconstitutesAndCharges_WithConsecutiveNumbers()
    {
        var lost = _rig.Issue(profile: "SCOLAIRE", proof: new CounterProof(17, 5, null));
        var original = _rig.Sell(lost).Entry!.Line;
        _rig.Clock.Now = CounterTestRig.T0.AddDays(10);
        var plan = PlanFor(lost, original);

        var issue = _rig.Counter.IssueReplacementCard(plan, NewUid, CounterTestRig.Catalog());
        Assert.True(issue.Succeeded, issue.Refusal);
        var issued = issue.Entry!.Line;
        Assert.Equal((lost.Uid, "SCOLAIRE", 17L, 5L), (issued.ReplacedCardUid!, issued.ProfileCode!, issued.HolderId!.Value, issued.ProofId!.Value));
        Assert.Equal(new DateOnly(2027, 6, 30), issued.ProfileLastServiceDay);

        _rig.Reader.Present(_rig.Personalizer.Issued[NewUid]);
        var outcomes = _rig.Counter.CompleteReplacement(plan, CounterTestRig.Catalog());

        Assert.All(outcomes, o => Assert.True(o.Succeeded, o.Refusal));
        Assert.Equal([SaleTypes.Reconstitution, SaleTypes.NewCardFee], outcomes.Select(o => o.Entry!.Line.Type));
        Assert.Equal([3L, 4L, 5L], new[] { issue, outcomes[0], outcomes[1] }.Select(o => o.Entry!.Line.SaleNumber));
        Assert.Equal(Today.AddDays(10), outcomes[0].Entry!.Line.FirstServiceDay);
        Assert.Equal(original.LastServiceDay, outcomes[0].Entry!.Line.LastServiceDay);
        Assert.Equal(5_000, outcomes[1].Entry!.Line.AmountMillimes);

        // Relancé après coup, le passage ne refait rien : tout est déjà au journal.
        Assert.Empty(_rig.Counter.CompleteReplacement(plan, CounterTestRig.Catalog()));
        Assert.Equal(CounterRefusals.AlreadyReplaced, _rig.Counter.IssueReplacementCard(plan, "04AABBCCDDEE01", CounterTestRig.Catalog()).Refusal);
    }

    [Fact]
    public void Ctr25_AnInterruptedReplacement_ResumesWhereItStopped_AndAFeeAlreadyCharged_IsNotChargedAgain()
    {
        var lost = _rig.Issue(profile: "SCOLAIRE", proof: new CounterProof(17, 5, null));
        var original = _rig.Sell(lost).Entry!.Line;
        _rig.Clock.Now = CounterTestRig.T0.AddDays(2);
        var plan = PlanFor(lost, original, feeCharged: true);
        Assert.True(_rig.Counter.IssueReplacementCard(plan, NewUid, CounterTestRig.Catalog()).Succeeded);
        var card = _rig.Personalizer.Issued[NewUid];
        _rig.Reader.Present(card);

        card.TearOnNextCommit = true;
        var torn = _rig.Counter.CompleteReplacement(plan, CounterTestRig.Catalog());
        Assert.Equal(CounterRefusals.CardWriteInterrupted, Assert.Single(torn).Refusal);
        Assert.Equal(CounterRefusals.PendingSale, Assert.Single(_rig.Counter.CompleteReplacement(plan, CounterTestRig.Catalog())).Refusal);
        Assert.True(_rig.Counter.ResolvePending().Succeeded); // même ligne rejouée

        Assert.Empty(_rig.Counter.CompleteReplacement(plan, CounterTestRig.Catalog()));
        Assert.DoesNotContain(_rig.Journal.Entries, e => e.Line.Type == SaleTypes.NewCardFee);
        Assert.Single(card.Contracts);
    }

    [Fact]
    public void Ctr26_TheReplacementPassage_RefusesAPlanWithoutProfile_AnotherCard_AndALostCardAlreadyReplaced()
    {
        var lost = _rig.Issue(profile: "SCOLAIRE", proof: new CounterProof(17, 5, null));
        var original = _rig.Sell(lost).Entry!.Line;
        var plan = PlanFor(lost, original);

        Assert.Equal(CounterRefusals.NoReplacementProfile, _rig.Counter.IssueReplacementCard(plan with { Profile = null }, NewUid, CounterTestRig.Catalog()).Refusal);
        Assert.Equal(CounterRefusals.AlreadyReplaced, _rig.Counter.IssueReplacementCard(plan with { ReplacementCardUid = "04AABBCCDDEE01" }, NewUid, CounterTestRig.Catalog()).Refusal);
        // Sans justificatif encore valable dans le plan, un profil scolaire attend un nouveau justificatif.
        Assert.Equal(CounterRefusals.ProofRequired, _rig.Counter.IssueReplacementCard(
            plan with { Profile = plan.Profile! with { ProofId = null } }, NewUid, CounterTestRig.Catalog()).Refusal);

        // La carte présente n'est pas la carte de remplacement de ce plan.
        _rig.Reader.Present(lost);
        Assert.Equal(CounterRefusals.WrongCard, Assert.Single(_rig.Counter.CompleteReplacement(plan, CounterTestRig.Catalog())).Refusal);
        Assert.Equal(2, _rig.Journal.Entries.Count);
    }
}

/// <summary>Un guichet simulé complet : lecteur, SAM du guichet, journal en mémoire, encodeur, horloge réglable.</summary>
internal sealed class CounterTestRig : IDisposable
{
    public const string Code = "GUICHET-01";
    /// <summary>Lundi 7 décembre 2026, 9 h à Tunis.</summary>
    public static readonly DateTimeOffset T0 = EdgeTestRig.T0;

    public CounterTestRig()
    {
        Counter = new CounterSaleService(Reader, Sam, Journal, Personalizer, Clock, ServiceDayClock.Default(), Code);
    }

    public ManualClock Clock { get; } = new(T0);
    public SimulatedCardReader Reader { get; } = new();
    public SoftwareCounterSam Sam { get; } = SoftwareCounterSam.CreateWithNewJournalKey(SimulationKeySet.Test);
    public InMemoryCounterJournal Journal { get; } = new();
    public SimulatedCardPersonalizer Personalizer { get; } = new(SimulationKeySet.Test);
    public CounterSaleService Counter { get; }

    public void Dispose() => Sam.Dispose();

    /// <summary>
    /// Catalogue : profils CIVIL, SCOLAIRE (fin 30/06), GRAT (gratuité) et ANCIEN (inactif) ; produits RESEAU-30 (tout le
    /// réseau, tous les jours) et L2-7 (ligne L2, dimanches et fériés) ; grille v3, carte neuve 5 000.
    /// </summary>
    public static CounterCatalog Catalog(DateOnly? day = null) => new(
        day ?? new DateOnly(2026, 12, 7),
        [
            new CounterCatalogProfile("CIVIL", ProfileNatures.Civil, ProfileStatuses.Active, null),
            new CounterCatalogProfile("SCOLAIRE", ProfileNatures.School, ProfileStatuses.Active, new EndOfYear(6, 30)),
            new CounterCatalogProfile("GRAT", ProfileNatures.Free, ProfileStatuses.Active, null),
            new CounterCatalogProfile("ANCIEN", ProfileNatures.Civil, ProfileStatuses.Inactive, null),
        ],
        [
            new CounterCatalogProduct("RESEAU-30", 30, SubscriptionVariant.AllDays, SubscriptionPerimeter.Network),
            new CounterCatalogProduct("L2-7", 7, SubscriptionVariant.SundaysAndHolidays,
                SubscriptionPerimeter.ForLines([new LineSections("L2", ["S1", "S2"])])),
        ],
        new CounterCatalogGrid(3, 5_000,
        [
            new CounterCatalogPrice("RESEAU-30", "CIVIL", 60_000),
            new CounterCatalogPrice("RESEAU-30", "SCOLAIRE", 25_000),
            new CounterCatalogPrice("RESEAU-30", "GRAT", 9_000),
            new CounterCatalogPrice("L2-7", "CIVIL", 8_000),
        ]));

    public static CardIssueRequest IssueRequest(string uid = EdgeTestRig.Uid, string profile = "CIVIL", CounterProof? proof = null) => new()
    {
        CardUid = uid,
        ProfileCode = profile,
        CardLastServiceDay = new DateOnly(2031, 12, 31),
        Proof = proof,
    };

    public VirtualDesfireCard Issue(string uid = EdgeTestRig.Uid, string profile = "CIVIL", CounterProof? proof = null, DateOnly? catalogDay = null)
    {
        var outcome = Counter.IssueCard(IssueRequest(uid, profile, proof), Catalog(catalogDay));
        Assert.True(outcome.Succeeded, outcome.Refusal);
        return Personalizer.Issued[uid];
    }

    /// <summary>Présente la carte, affiche le devis, vend au prix et à la fin affichés, puis retire la carte.</summary>
    public CounterSaleOutcome Sell(VirtualDesfireCard card, string product = "RESEAU-30", bool expectSuccess = true)
    {
        Reader.Present(card);
        try
        {
            var day = ServiceDayClock.Default().ServiceDayOf(Clock.Now);
            var catalog = Catalog(day);
            var quote = Counter.QuoteSubscription(new SubscriptionRequest(product), catalog);
            Assert.True(quote.IsAllowed, quote.Refusal);
            var outcome = Counter.SellSubscription(new SubscriptionRequest(product), catalog, quote.AmountMillimes!.Value, quote.LastServiceDay!.Value);
            if (expectSuccess)
                Assert.True(outcome.Succeeded && !outcome.EquipmentFault, outcome.Refusal);
            return outcome;
        }
        finally
        {
            Reader.RemoveCard();
        }
    }

    public string? QuoteRefusal() => Counter.QuoteSubscription(new SubscriptionRequest("RESEAU-30"), Catalog()).Refusal;

    /// <summary>Les sceaux de profil et d'abonnements de la carte se vérifient avec la clé maître des sceaux de données.</summary>
    public static bool DataSealsValid(VirtualDesfireCard card) =>
        CardDataSeals.Verify(SimulationKeySet.Test.DataSealMasterKey(), card.Uid,
            new CardReadout(card.Environment, card.Contracts, card.RecentPassages, card.TransactionCounter, card.KeyVersion));
}

/// <summary>Plateforme simulée : enregistre les lots reçus et répond selon une règle.</summary>
internal sealed class FakeCounterPlatform : ICounterPlatform
{
    private readonly List<IReadOnlyList<CounterJournalEntry>> _batches = [];

    public bool Offline { get; set; }
    public Func<CounterJournalEntry, string> ResultFor { get; set; } = _ => SaleResults.Recorded;
    public IReadOnlyList<IReadOnlyList<CounterJournalEntry>> Batches => _batches;
    public IEnumerable<CounterJournalEntry> Sent => _batches.SelectMany(b => b);

    public Task<CounterCatalog> GetCatalogAsync(DateOnly? serviceDay, CancellationToken cancellationToken) =>
        Offline ? throw new CounterPlatformUnavailableException() : Task.FromResult(CounterTestRig.Catalog(serviceDay));

    public Task<IReadOnlyList<CounterSaleResult>> SendSalesAsync(Guid batchId, IReadOnlyList<CounterJournalEntry> sales, CancellationToken cancellationToken)
    {
        if (Offline)
            throw new CounterPlatformUnavailableException();
        _batches.Add([.. sales]);
        return Task.FromResult<IReadOnlyList<CounterSaleResult>>([.. sales.Select(e => new CounterSaleResult(e.Line.SaleNumber, ResultFor(e), [], null))]);
    }

    public Dictionary<string, CounterReplacementPlan> Plans { get; } = [];

    public Task<CounterReplacementPlan?> GetReplacementPlanAsync(string cardUid, CancellationToken cancellationToken) =>
        Offline ? throw new CounterPlatformUnavailableException() : Task.FromResult(Plans.GetValueOrDefault(cardUid));

    public Dictionary<string, CounterCardStatus> Cards { get; } = [];

    public Task<CounterCardStatus?> GetCardStatusAsync(string cardUid, CancellationToken cancellationToken) =>
        Offline ? throw new CounterPlatformUnavailableException() : Task.FromResult(Cards.GetValueOrDefault(cardUid));
}
