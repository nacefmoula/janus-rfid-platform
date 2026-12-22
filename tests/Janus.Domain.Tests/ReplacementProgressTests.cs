using Janus.Domain.Sales;

namespace Janus.Domain.Tests;

/// <summary>Guichet guidé 1b-2 : un remplacement est à terminer, en attente d'une vente, ou fini.</summary>
public class ReplacementProgressTests
{
    [Theory]
    [InlineData(0, true, 0, null)]
    [InlineData(1, true, 0, "READY")]
    [InlineData(0, false, 0, "READY")]
    [InlineData(1, false, 2, "READY")]
    [InlineData(0, false, 1, "READY")]
    [InlineData(0, true, 1, "WAITING")]
    public void Rpg01_WhatTheCounterCanDo_ComesBeforeWhatItWaitsFor(int contractsLeft, bool feeCharged, int unreceived, string? expected) =>
        Assert.Equal(expected, ReplacementProgress.Of(contractsLeft, feeCharged, unreceived));
}
