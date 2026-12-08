using Janus.Domain.Offline;

namespace Janus.Domain.Tests;

/// <summary>Compteur de transactions de la carte comparé au dernier compteur connu (ADR-009 §5, CARD_COUNTER_REWIND).</summary>
public class CardCounterPolicyTests
{
    [Theory]
    [InlineData(0L, null, CardCounterCheck.FirstSeen)]
    [InlineData(42L, null, CardCounterCheck.FirstSeen)]
    [InlineData(5L, 5L, CardCounterCheck.InOrder)]
    [InlineData(6L, 5L, CardCounterCheck.InOrder)]
    [InlineData(40L, 5L, CardCounterCheck.InOrder)]
    [InlineData(4L, 5L, CardCounterCheck.Rewound)]
    [InlineData(0L, 1L, CardCounterCheck.Rewound)]
    public void Compare_OnlyALowerCounterIsARewind(long observed, long? lastKnown, CardCounterCheck expected)
    {
        Assert.Equal(expected, CardCounterPolicy.Compare(observed, lastKnown));
    }

    [Theory]
    [InlineData(null, 3L, 3L)]
    [InlineData(3L, 7L, 7L)]
    [InlineData(7L, 3L, 7L)]
    [InlineData(7L, 7L, 7L)]
    public void Advance_KeepsTheHighestCounterAndNeverGoesBack(long? lastKnown, long observed, long expected)
    {
        Assert.Equal(expected, CardCounterPolicy.Advance(lastKnown, observed));
    }

    [Fact]
    public void NegativeCounters_AreRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => CardCounterPolicy.Compare(-1, null));
        Assert.Throws<ArgumentOutOfRangeException>(() => CardCounterPolicy.Compare(1, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => CardCounterPolicy.Advance(null, -1));
    }
}
