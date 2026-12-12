using Janus.Domain.Holders;

namespace Janus.Domain.Tests;

/// <summary>Conservation des données d'un porteur (lot 7.2c, ADR-010 §2.5 ; décisions G9, G10 et plan P1, P2, P5).</summary>
public class HolderRetentionTests
{
    private static readonly DateOnly Created = new(2027, 1, 10);

    private static DateOnly D(int year, int month, int day) => new(year, month, day);

    private static DateOnly End(IEnumerable<HolderSaleFact>? sales = null, IEnumerable<HolderProofRetentionFact>? proofs = null) =>
        HolderRetention.EndOfPurpose(Created, sales ?? [], proofs ?? []);

    // ---------------------------------------------------------------- fin du but (P1)

    [Fact]
    public void Ret01_AHolderNeverLinked_EndsItsPurpose_OnItsCreationDay() =>
        Assert.Equal(Created, End());

    [Fact]
    public void Ret02_TheLastServiceDayOfAContract_ExtendsThePurpose()
    {
        var sales = new[] { new HolderSaleFact(D(2027, 2, 1), D(2027, 3, 2), null), new HolderSaleFact(D(2027, 3, 5), D(2027, 4, 3), null) };
        Assert.Equal(D(2027, 4, 3), End(sales));
    }

    [Fact]
    public void Ret03_TheProfileEndOfAnAttribution_ExtendsThePurpose()
    {
        var sales = new[] { new HolderSaleFact(D(2027, 2, 1), null, D(2027, 6, 30)), new HolderSaleFact(D(2027, 3, 1), D(2027, 3, 30), null) };
        Assert.Equal(D(2027, 6, 30), End(sales));
    }

    [Fact]
    public void Ret04_TheDayOfASaleWithoutDates_ExtendsThePurpose() =>
        Assert.Equal(D(2027, 5, 9), End([new HolderSaleFact(D(2027, 5, 9), null, null)]));

    [Fact]
    public void Ret05_TheLastValidDayOfAProof_ExtendsThePurpose() =>
        Assert.Equal(D(2028, 6, 30), End(proofs: [new HolderProofRetentionFact(D(2028, 6, 30), null), new HolderProofRetentionFact(D(2027, 6, 30), null)]));

    [Fact]
    public void Ret06_AWithdrawalBeforeTheEnd_EndsTheProofOnItsWithdrawalDay()
    {
        var proof = new HolderProofRetentionFact(D(2028, 6, 30), D(2027, 9, 1));
        Assert.Equal(D(2027, 9, 1), HolderRetention.ProofEnd(proof));
        Assert.Equal(D(2027, 9, 1), End(proofs: [proof]));
    }

    [Fact]
    public void Ret07_AWithdrawalAfterTheEnd_KeepsTheEnd() =>
        Assert.Equal(D(2027, 6, 30), HolderRetention.ProofEnd(new HolderProofRetentionFact(D(2027, 6, 30), D(2027, 8, 1))));

    [Fact]
    public void Ret08_TheLatestSourceWins_WhateverItsKind()
    {
        var sales = new[] { new HolderSaleFact(D(2027, 2, 1), D(2027, 3, 2), D(2027, 6, 30)) };
        Assert.Equal(D(2027, 6, 30), End(sales, [new HolderProofRetentionFact(D(2027, 6, 1), null)]));
        Assert.Equal(D(2027, 7, 1), End(sales, [new HolderProofRetentionFact(D(2027, 7, 1), null)]));
    }

    [Fact]
    public void Ret09_NothingEndsBeforeTheCreationDay() =>
        Assert.Equal(Created, End([new HolderSaleFact(D(2026, 12, 1), D(2026, 12, 30), null)], [new HolderProofRetentionFact(D(2026, 12, 31), null)]));

    // ---------------------------------------------------------------- échéance (P2)

    [Theory]
    [InlineData(-1, false)] // veille de la dernière journée de conservation
    [InlineData(0, false)]  // dernière journée de conservation : gardé
    [InlineData(1, true)]   // lendemain : purgé
    public void Ret10_AHolderIsKeptExactlyRetentionDays_AfterTheEndOfPurpose(int offset, bool due)
    {
        var end = D(2027, 6, 30);
        var lastKept = HolderRetention.RetentionEndsOn(end, 365);
        Assert.Equal(D(2028, 6, 29), lastKept); // 2028 est bissextile
        Assert.Equal(due, HolderRetention.IsDue(end, lastKept.AddDays(offset), 365));
        // La présélection SQL (fin du but < limite) décide comme la règle.
        Assert.Equal(due, end < HolderRetention.PurgeCutoff(lastKept.AddDays(offset), 365));
    }

    [Theory]
    [InlineData(29, false)]
    [InlineData(30, true)]
    [InlineData(365, true)]
    [InlineData(3650, true)]
    [InlineData(3651, false)]
    [InlineData(0, false)]
    [InlineData(-1, false)]
    public void Ret11_TheRetentionIsBounded(int days, bool valid)
    {
        Assert.Equal(valid, HolderRetention.IsValidRetentionDays(days));
        if (!valid)
            Assert.Throws<ArgumentOutOfRangeException>(() => HolderRetention.IsDue(Created, Created, days));
    }

    [Fact]
    public void Ret12_TheRetentionDaysChangeTheDueDay()
    {
        Assert.False(HolderRetention.IsDue(Created, Created.AddDays(30), 30));
        Assert.True(HolderRetention.IsDue(Created, Created.AddDays(31), 30));
        Assert.False(HolderRetention.IsDue(Created, Created.AddDays(31), 365));
    }

    // ---------------------------------------------------------------- contrats en cours (P5, G9)

    [Fact]
    public void Ret13_AContractEndingTodayOrLater_IsRunning_AnEndedOneIsNot()
    {
        var today = D(2027, 5, 1);
        var running = HolderRetention.RunningContracts(
            [new HolderContractFact(false, D(2027, 4, 30)), new HolderContractFact(false, D(2027, 5, 1)), new HolderContractFact(false, D(2027, 5, 20))], today);
        Assert.Equal(new HolderRunningContracts(2, D(2027, 5, 20)), running);
        Assert.Equal(HolderRunningContracts.None, HolderRetention.RunningContracts([new HolderContractFact(false, D(2027, 4, 30))], today));
    }

    [Fact]
    public void Ret14_TheContractsOfADeclaredCard_AreNotRunning_TheyMoveToTheReplacementCard()
    {
        var today = D(2027, 5, 1);
        Assert.Equal(HolderRunningContracts.None, HolderRetention.RunningContracts([new HolderContractFact(true, D(2027, 5, 20))], today));
        Assert.Equal(new HolderRunningContracts(1, D(2027, 5, 20)),
            HolderRetention.RunningContracts([new HolderContractFact(true, D(2027, 5, 20)), new HolderContractFact(false, D(2027, 5, 20))], today));
    }

    [Fact]
    public void Ret15_NoContract_MeansNothingRunning() =>
        Assert.Equal(HolderRunningContracts.None, HolderRetention.RunningContracts([], D(2027, 5, 1)));
}
