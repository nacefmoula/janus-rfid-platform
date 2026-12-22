using Janus.Domain.Cards;
using Janus.Domain.Sales;
using Janus.Domain.Subscriptions;
using Janus.Edge.Counter;
using Janus.Edge.Hardware;

namespace Janus.Edge.Tests;

/// <summary>
/// Contrôle de la carte avant une vente (guichet guidé, 1b-1 et 1b-2) : en ligne, refus d'une carte perdue, volée ou en
/// opposition, et d'un abonnement sur une carte de remplacement pas terminée ; hors réseau, la vente reste permise sauf sur
/// une carte de remplacement émise ici et arrêtée avant ses frais.
/// </summary>
public sealed class CounterCardGuardTests : IDisposable
{
    private const string Uid = "04A1B2C3D4E5F6";
    private const string LostUid = "04AABBCCDDEE01";
    private const string OtherUid = "04AABBCCDDEE02";
    private static readonly DateOnly Today = new(2026, 12, 7);
    private readonly FakeCounterPlatform _platform = new();
    private readonly CounterTestRig _rig = new();

    public void Dispose() => _rig.Dispose();

    private Task<CounterCardCheck> CheckAsync(string uid = Uid) => CounterCardGuard.CheckAsync(_platform, _rig.Counter, uid, CancellationToken.None);

    private static ReconstitutionRequest Contract(long saleNumber, int index = 0) =>
        new(new SaleReference("GUICHET-09", saleNumber), "RESEAU-30", index, Today.AddDays(-2), Today.AddDays(20));

    private static CounterReplacementPlan Plan(bool feeCharged = false, int unreceived = 0, params ReconstitutionRequest[] contracts) =>
        new(LostUid, new CounterReplacementProfile("CIVIL", new DateOnly(2031, 12, 31), null, null, null), contracts, 5_000, feeCharged, null, unreceived);

    [Theory]
    [InlineData(CardBlockStates.Lost, CounterRefusals.CardDeclaredLost)]
    [InlineData(CardBlockStates.Stolen, CounterRefusals.CardDeclaredLost)]
    [InlineData(CardBlockStates.Blocked, CounterRefusals.CardBlocked)]
    [InlineData(CardBlockStates.Usable, null)]
    public async Task Grd01_Online_TheStateReadAtThePlatform_DecidesTheRefusal(string state, string? refusal)
    {
        _platform.Cards[Uid] = new CounterCardStatus(state);
        var check = await CheckAsync();
        Assert.Equal(new CounterCardCheck(state, true), check);
        Assert.Equal((refusal, refusal), (CounterCardGuard.RenewalRefusal(check), CounterCardGuard.SubscriptionRefusal(check)));
    }

    [Fact]
    public async Task Grd02_ACardUnknownToThePlatform_IsChecked_AndMaySell()
    {
        var check = await CheckAsync();
        Assert.Equal(new CounterCardCheck(null, true), check);
        Assert.Null(CounterCardGuard.SubscriptionRefusal(check));
    }

    [Fact]
    public async Task Grd03_Offline_TheStateIsUnknown_AndTheSaleStaysAllowed()
    {
        _platform.Cards[Uid] = new CounterCardStatus(CardBlockStates.Lost, LostUid);
        _platform.Offline = true;
        var check = await CheckAsync();
        Assert.Equal(new CounterCardCheck(null, false), check);
        Assert.Null(CounterCardGuard.SubscriptionRefusal(check));
    }

    [Fact]
    public async Task Grd04_ContractualValues_AreFrozen()
    {
        Assert.Equal("CARD_DECLARED_LOST", CounterRefusals.CardDeclaredLost);
        Assert.Equal("CARD_BLOCKED", CounterRefusals.CardBlocked);
        Assert.Equal("REPLACEMENT_INCOMPLETE", CounterRefusals.ReplacementIncomplete);
        await Assert.ThrowsAsync<ArgumentNullException>(() => CounterCardGuard.CheckAsync(null!, _rig.Counter, Uid, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentNullException>(() => CounterCardGuard.CheckAsync(_platform, null!, Uid, CancellationToken.None));
        Assert.Throws<ArgumentNullException>(() => CounterCardGuard.RenewalRefusal(null!));
    }

    [Fact]
    public async Task Grd05_AnUnfinishedReplacement_KnownFromThePlatform_RefusesASubscription_NotARenewal()
    {
        _platform.Cards[Uid] = new CounterCardStatus(CardBlockStates.Usable, LostUid);
        _platform.Plans[LostUid] = Plan(feeCharged: true, contracts: Contract(4));
        var check = await CheckAsync();
        Assert.Equal(new CounterCardCheck(CardBlockStates.Usable, true, LostUid, true), check);
        Assert.Equal((null, CounterRefusals.ReplacementIncomplete), (CounterCardGuard.RenewalRefusal(check), CounterCardGuard.SubscriptionRefusal(check)));

        // Une carte bloquée garde son motif, plus important.
        Assert.Equal(CounterRefusals.CardDeclaredLost, CounterCardGuard.SubscriptionRefusal(check with { State = CardBlockStates.Lost }));

        // Il ne manque que des ventes pas encore reçues (WAITING) : rien n'est bloqué.
        _platform.Plans[LostUid] = Plan(feeCharged: true, unreceived: 2);
        Assert.Null(CounterCardGuard.SubscriptionRefusal(await CheckAsync()));
    }

    [Fact]
    public async Task Grd06_ACardIssuedHere_AndNotYetSent_IsKnownFromTheJournal_OnlineAndOffline()
    {
        var plan = Plan(contracts: Contract(4));
        _platform.Plans[LostUid] = plan;
        Assert.True(_rig.Counter.IssueReplacementCard(plan, Uid, CounterTestRig.Catalog()).Succeeded);
        Assert.Equal((LostUid, null), (_rig.Counter.ReplacedCardOf(Uid), _rig.Counter.ReplacedCardOf(OtherUid)));

        Assert.Equal(new CounterCardCheck(null, true, LostUid, true), await CheckAsync());
        _platform.Offline = true;
        Assert.Equal(new CounterCardCheck(null, false, LostUid, true), await CheckAsync());

        _rig.Reader.Present(_rig.Personalizer.Issued[Uid]);
        Assert.All(_rig.Counter.CompleteReplacement(plan, CounterTestRig.Catalog()), o => Assert.True(o.Succeeded, o.Refusal));
        Assert.Equal(new CounterCardCheck(null, false, LostUid), await CheckAsync());
        _platform.Offline = false;
        Assert.Equal(new CounterCardCheck(null, true, LostUid), await CheckAsync());
    }

    [Fact]
    public void Grd07_IsReplacementIncomplete_SaysYes_ExactlyWhenCompleteReplacementHasSomethingToDo()
    {
        var first = Contract(4);
        var second = Contract(5, index: 1);
        Assert.True(_rig.Counter.IssueReplacementCard(Plan(), Uid, CounterTestRig.Catalog()).Succeeded);
        _rig.Reader.Present(_rig.Personalizer.Issued[Uid]);

        // Chaque étape ajoute un travail ; après lui, le même plan n'a plus rien à faire.
        foreach (var (plan, sales) in new[]
        {
            (Plan(feeCharged: true), 0),                                      // rien
            (Plan(feeCharged: true, contracts: first), 1),                    // une reconstitution
            (Plan(contracts: first), 1),                                      // les frais seulement, reconstitution déjà au journal
            (Plan(contracts: [first, second]), 1),                            // une vente arrivée en retard
            (Plan(feeCharged: true, unreceived: 3), 0),                       // rien à faire, seulement attendre
        })
        {
            Assert.Equal(sales > 0, _rig.Counter.IsReplacementIncomplete(plan, Uid));
            var outcomes = _rig.Counter.CompleteReplacement(plan, CounterTestRig.Catalog());
            Assert.All(outcomes, o => Assert.True(o.Succeeded, o.Refusal));
            Assert.Equal(sales, outcomes.Count);
            Assert.False(_rig.Counter.IsReplacementIncomplete(plan, Uid));
        }
        // La même vente d'origine reconstituée sur une autre carte ne compte pas pour celle-ci.
        Assert.True(_rig.Counter.IsReplacementIncomplete(Plan(contracts: first), OtherUid));
    }

    [Fact]
    public void Grd08_ABusySlot_SendsTheReconstitutionToTheFirstFreeOne_AndAFullCard_IsRefused()
    {
        var card = _rig.Issue(Uid);
        _rig.Sell(card);                                                       // emplacement 0
        _rig.Reader.Present(card);
        var moved = _rig.Counter.Reconstitute(Contract(4), CounterTestRig.Catalog());
        Assert.Equal((true, 1), (moved.Succeeded, moved.Entry!.Line.ContractIndex));
        Assert.Contains(card.Contracts, c => c.Contract.Index == 1 && c.Contract.Sale.SaleNumber == moved.Entry.Line.SaleNumber);
        // Un emplacement d'origine libre est repris, même s'il n'est pas le premier libre.
        Assert.Equal(3, _rig.Counter.Reconstitute(Contract(5, index: 3), CounterTestRig.Catalog()).Entry!.Line.ContractIndex);
        Assert.Equal(2, _rig.Counter.Reconstitute(Contract(6), CounterTestRig.Catalog()).Entry!.Line.ContractIndex);

        var entries = _rig.Journal.Entries.Count;
        Assert.Equal(CounterRefusals.CardFull, _rig.Counter.Reconstitute(Contract(7), CounterTestRig.Catalog()).Refusal);
        Assert.Equal((entries, 4), (_rig.Journal.Entries.Count, card.Contracts.Count)); // rien n'est écrit
    }
}
