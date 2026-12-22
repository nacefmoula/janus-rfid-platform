using Janus.Domain.Cards;
using Janus.Edge.Counter;

namespace Janus.Edge.Tests;

/// <summary>
/// Contrôle de la carte avant une vente (guichet guidé 1b-1) : en ligne, refus d'une carte perdue, volée ou en opposition ;
/// hors réseau ou carte inconnue de la plateforme, la vente reste permise.
/// </summary>
public sealed class CounterCardGuardTests
{
    private const string Uid = "04A1B2C3D4E5F6";
    private readonly FakeCounterPlatform _platform = new();

    [Theory]
    [InlineData(CardBlockStates.Lost, CounterRefusals.CardDeclaredLost)]
    [InlineData(CardBlockStates.Stolen, CounterRefusals.CardDeclaredLost)]
    [InlineData(CardBlockStates.Blocked, CounterRefusals.CardBlocked)]
    [InlineData(CardBlockStates.Usable, null)]
    public async Task Grd01_Online_TheStateReadAtThePlatform_DecidesTheRefusal(string state, string? refusal)
    {
        _platform.CardStates[Uid] = state;
        var check = await CounterCardGuard.CheckAsync(_platform, Uid, CancellationToken.None);
        Assert.Equal(new CounterCardCheck(state, true), check);
        Assert.Equal(refusal, CounterCardGuard.RefusalFor(check));
    }

    [Fact]
    public async Task Grd02_ACardUnknownToThePlatform_IsChecked_AndMaySell()
    {
        var check = await CounterCardGuard.CheckAsync(_platform, Uid, CancellationToken.None);
        Assert.Equal(new CounterCardCheck(null, true), check);
        Assert.Null(CounterCardGuard.RefusalFor(check));
    }

    [Fact]
    public async Task Grd03_Offline_TheStateIsUnknown_AndTheSaleStaysAllowed()
    {
        _platform.CardStates[Uid] = CardBlockStates.Lost;
        _platform.Offline = true;
        var check = await CounterCardGuard.CheckAsync(_platform, Uid, CancellationToken.None);
        Assert.Equal(new CounterCardCheck(null, false), check);
        Assert.Null(CounterCardGuard.RefusalFor(check));
    }

    [Fact]
    public async Task Grd04_ContractualValues_AreFrozen()
    {
        Assert.Equal("CARD_DECLARED_LOST", CounterRefusals.CardDeclaredLost);
        Assert.Equal("CARD_BLOCKED", CounterRefusals.CardBlocked);
        await Assert.ThrowsAsync<ArgumentNullException>(() => CounterCardGuard.CheckAsync(null!, Uid, CancellationToken.None));
        Assert.Throws<ArgumentNullException>(() => CounterCardGuard.RefusalFor(null!));
    }
}
