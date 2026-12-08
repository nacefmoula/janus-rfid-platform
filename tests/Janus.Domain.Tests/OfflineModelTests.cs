using Janus.Domain.Offline;

namespace Janus.Domain.Tests;

/// <summary>Invariants des entrées de la règle hors ligne : image de carte, listes, grille, paramètres.</summary>
public class OfflineModelTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 7, 8, 0, 0, TimeSpan.Zero);

    private static CardContract Contract(int index) => new(index, T0, T0.AddDays(30), ["Z1"]);

    private static CardImage Card(IEnumerable<CardContract>? contracts = null, IEnumerable<CardPassageRecord>? passages = null, int wallet = 0) =>
        new("04a1 ", "STANDARD", T0.AddYears(1), null, contracts ?? [], wallet, passages ?? [], 0);

    [Fact]
    public void DefaultSettings_MatchAnnexB()
    {
        var s = OfflineRuleSettings.Default;

        Assert.Equal(TimeSpan.FromSeconds(60), s.AntiPassbackWindow);
        Assert.Equal(TimeSpan.FromMinutes(60), s.TransferWindow);
        Assert.Equal(50_000, s.WalletCapMillimes);
        Assert.Equal(TimeSpan.FromHours(24), s.MaxListAge);
    }

    [Fact]
    public void Settings_RejectNonPositiveValues()
    {
        var one = TimeSpan.FromSeconds(1);
        Assert.Throws<ArgumentOutOfRangeException>(() => new OfflineRuleSettings(TimeSpan.Zero, one, 1, one));
        Assert.Throws<ArgumentOutOfRangeException>(() => new OfflineRuleSettings(one, TimeSpan.Zero, 1, one));
        Assert.Throws<ArgumentOutOfRangeException>(() => new OfflineRuleSettings(one, one, 0, one));
        Assert.Throws<ArgumentOutOfRangeException>(() => new OfflineRuleSettings(one, one, 1, TimeSpan.Zero));
    }

    [Fact]
    public void CardImage_NormalizesUidAndSortsContracts()
    {
        var card = Card(contracts: [Contract(3), Contract(1)]);

        Assert.Equal("04A1", card.CardUid);
        Assert.Equal([1, 3], card.Contracts.Select(c => c.Index));
    }

    [Fact]
    public void CardImage_RejectsMoreThanFourContractsOrDuplicateSlots()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Contract(CardLayout.MaxContracts));
        Assert.Throws<ArgumentException>(() => Card(contracts: [Contract(0), Contract(0)]));
    }

    [Fact]
    public void CardImage_RejectsMorePassageRecordsThanTheCyclicFileHolds()
    {
        var records = Enumerable.Range(0, CardLayout.PassageRecordCapacity + 1)
            .Select(i => new CardPassageRecord(T0.AddMinutes(i), "L1", PassageUsage.Wallet));

        Assert.Throws<ArgumentException>(() => Card(passages: records));
    }

    [Fact]
    public void CardImage_RejectsNegativeWallet()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Card(wallet: -1));
    }

    [Fact]
    public void CardPassageRecord_RefusalsAreNeverWrittenOnTheCard()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new CardPassageRecord(T0, "L1", PassageUsage.None));
    }

    [Fact]
    public void CardContract_MustEndAfterItStartsAndCoverAZone()
    {
        Assert.Throws<ArgumentException>(() => new CardContract(0, T0, T0, ["Z1"]));
        Assert.Throws<ArgumentException>(() => new CardContract(0, T0, T0.AddDays(1), []));
    }

    [Fact]
    public void PendingRechargeAction_RequiresPositiveNumberAndAmount()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new PendingRechargeAction("04A1", 0, 100));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PendingRechargeAction("04A1", 1, 0));
    }

    [Fact]
    public void EdgeLists_RejectDuplicateActionNumbersForACard()
    {
        Assert.Throws<ArgumentException>(() => new EdgeLists(1, T0, [], [],
            [new PendingRechargeAction("04A1", 1, 100), new PendingRechargeAction("04a1", 1, 200)]));
    }

    [Fact]
    public void EdgeLists_ReturnActionsSortedByNumber()
    {
        var lists = new EdgeLists(1, T0, [], [],
            [new PendingRechargeAction("04A1", 2, 100), new PendingRechargeAction("04A1", 1, 200)]);

        Assert.Equal([1L, 2L], lists.PendingActionsFor("04a1").Select(a => a.Number));
        Assert.Empty(lists.PendingActionsFor("FFFF"));
    }

    [Fact]
    public void FareGrid_RejectsEmptyDuplicateOrIncompleteGrids()
    {
        Assert.Throws<ArgumentException>(() => new FareGrid("v1", []));
        Assert.Throws<ArgumentException>(() => new FareGrid("v1",
            [new FareGridEntry("Z1", "URBAN", "STANDARD", 1500), new FareGridEntry("Z1", "URBAN", "STANDARD", 1600)]));
        Assert.Throws<ArgumentException>(() => new FareGrid("v1",
            [new FareGridEntry("Z1", "URBAN", "STANDARD", 1500), new FareGridEntry("Z2", "URBAN", "STUDENT", 700)]));
    }

    [Fact]
    public void FareGridEntry_RequiresPositiveFare()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new FareGridEntry("Z1", "URBAN", "STANDARD", 0));
    }

    /// <summary>
    /// Raisons et marqueurs sont journalisés par la borne puis remontés à la plateforme : leurs valeurs
    /// sont figées, une borne et une plateforme de versions différentes doivent se comprendre.
    /// </summary>
    [Fact]
    public void ReasonCodesAndMarkerValues_AreFrozen()
    {
        Assert.Equal("CARD_NOT_AUTHENTICATED", OfflineValidationReasons.CardNotAuthenticated);
        Assert.Equal("SAM_UNAVAILABLE", OfflineValidationReasons.SamUnavailable);
        Assert.Equal("CARD_OPPOSED", OfflineValidationReasons.CardOpposed);
        Assert.Equal("EQUIPMENT_OPPOSED", OfflineValidationReasons.EquipmentOpposed);
        Assert.Equal("CARD_COUNTER_REWIND", OfflineValidationReasons.CardCounterRewind);
        Assert.Equal("CARD_EXPIRED", OfflineValidationReasons.CardExpired);
        Assert.Equal("ALREADY_VALIDATED", OfflineValidationReasons.AlreadyValidated);
        Assert.Equal("CONTRACT_VALID", OfflineValidationReasons.ContractValid);
        Assert.Equal("TRANSFER", OfflineValidationReasons.Transfer);
        Assert.Equal("FARE_NOT_FOUND", OfflineValidationReasons.FareNotFound);
        Assert.Equal("WALLET_DEBITED", OfflineValidationReasons.WalletDebited);
        Assert.Equal("INSUFFICIENT_FUNDS", OfflineValidationReasons.InsufficientFunds);

        Assert.Equal(1, (int)OfflinePassageMarkers.ListsStale);
        Assert.Equal(2, (int)OfflinePassageMarkers.ZoneDefaulted);
        Assert.Equal(4, (int)OfflinePassageMarkers.ActionDeferredByCap);
        Assert.Equal(8, (int)OfflinePassageMarkers.FareNotFound);
        Assert.Equal(16, (int)OfflinePassageMarkers.CounterRewind);
    }
}
