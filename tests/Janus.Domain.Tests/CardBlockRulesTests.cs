using Janus.Domain.Cards;

namespace Janus.Domain.Tests;

/// <summary>
/// État d'une carte à un instant (guichet guidé 1b-1) : une déclaration l'emporte dès son heure ; sinon le dernier statut
/// écrit à cet instant ou avant. Sert à la route <c>card-checks</c> (maintenant) et à <c>SALE_CARD_BLOCKED</c> (heure de la vente).
/// </summary>
public class CardBlockRulesTests
{
    private static readonly DateTimeOffset T = new(2027, 3, 1, 9, 0, 0, TimeSpan.Zero);

    private static CardStatusChange Revoked(int minutes, long order) => new(T.AddMinutes(minutes), order, true);
    private static CardStatusChange Active(int minutes, long order) => new(T.AddMinutes(minutes), order, false);

    [Fact]
    public void Blk01_WithoutHistory_ACardIsUsable()
    {
        Assert.Equal(CardBlockStates.Usable, CardBlockRules.StateAt(T, [], null));
        Assert.Equal(CardBlockStates.Usable, CardBlockRules.StateAt(T, [Active(-60, 1)], null));
    }

    [Fact]
    public void Blk02_AnOpposition_CountsFromItsTime_AndUntilItIsLifted()
    {
        CardStatusChange[] history = [Active(-60, 1), Revoked(-10, 2), Active(20, 3)];
        Assert.Equal(CardBlockStates.Usable, CardBlockRules.StateAt(T.AddMinutes(-11), history, null));
        Assert.Equal(CardBlockStates.Blocked, CardBlockRules.StateAt(T.AddMinutes(-10), history, null));
        Assert.Equal(CardBlockStates.Blocked, CardBlockRules.StateAt(T.AddMinutes(19), history, null));
        Assert.Equal(CardBlockStates.Usable, CardBlockRules.StateAt(T.AddMinutes(20), history, null));
    }

    [Fact]
    public void Blk03_HistoryOrder_DoesNotMatter_AndTheLastWriteWinsAtTheSameTime()
    {
        Assert.Equal(CardBlockStates.Blocked, CardBlockRules.StateAt(T, [Revoked(-5, 2), Active(-30, 1)], null));
        Assert.Equal(CardBlockStates.Usable, CardBlockRules.StateAt(T, [Active(-5, 3), Revoked(-5, 2)], null));
        Assert.Equal(CardBlockStates.Blocked, CardBlockRules.StateAt(T, [Revoked(-5, 4), Active(-5, 3)], null));
    }

    [Fact]
    public void Blk04_ADeclaration_CountsFromItsTime_IncludingTheSameInstant()
    {
        var lost = new CardLossFact(CardLossReasons.Lost, T);
        Assert.Equal(CardBlockStates.Usable, CardBlockRules.StateAt(T.AddTicks(-1), [], lost));
        Assert.Equal(CardBlockStates.Lost, CardBlockRules.StateAt(T, [], lost));
        Assert.Equal(CardBlockStates.Stolen, CardBlockRules.StateAt(T.AddDays(3), [], lost with { Reason = CardLossReasons.Stolen }));
    }

    [Fact]
    public void Blk05_ADeclaration_WinsOverAnEarlierOpposition_ButNotBeforeItsTime()
    {
        var stolen = new CardLossFact(CardLossReasons.Stolen, T);
        CardStatusChange[] history = [Revoked(-30, 1), Revoked(0, 2)];
        Assert.Equal(CardBlockStates.Blocked, CardBlockRules.StateAt(T.AddMinutes(-1), history, stolen));
        Assert.Equal(CardBlockStates.Stolen, CardBlockRules.StateAt(T.AddMinutes(1), history, stolen));
    }

    [Fact]
    public void Blk06_ContractualValues_AreFrozen()
    {
        Assert.Equal(["USABLE", "BLOCKED", "LOST", "STOLEN"], CardBlockStates.All);
        Assert.Throws<ArgumentNullException>(() => CardBlockRules.StateAt(T, null!, null));
    }
}
