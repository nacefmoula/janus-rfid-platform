using Janus.Domain.Sales;

namespace Janus.Domain.Tests;

/// <summary>
/// Lot 7.2b-2 — Plan de reconstitution après perte ou vol (ADR-010 §2.7, décision H10) : prorata, contrats terminés,
/// emplacement réutilisé, reconstitution d'une reconstitution, ventes non reçues et profil de la dernière attribution.
/// </summary>
public class ReplacementPlannerTests
{
    private static readonly DateOnly Today = new(2027, 3, 10);
    private static readonly DateTimeOffset T0 = new(2027, 1, 5, 8, 0, 0, TimeSpan.Zero);
    private static readonly HashSet<long> None = [];

    private static LostCardSale Issue(long id = 1, string profile = "SCOLAIRE", long? proof = 5) => new()
    {
        SaleId = id, CounterCode = "GUICHET-01", SaleNumber = id, Type = SaleTypes.CardIssue, Result = SaleResults.Recorded, SoldAt = T0,
        ProofId = proof, ProfileCode = profile, ProfileLastServiceDay = new DateOnly(2027, 6, 30), CardLastServiceDay = new DateOnly(2031, 12, 31),
    };

    private static LostCardSale Contract(long id, int index, DateOnly first, DateOnly last, string type = SaleTypes.Subscription, int dayOffset = 1) => new()
    {
        SaleId = id, CounterCode = "GUICHET-01", SaleNumber = id, Type = type, Result = SaleResults.Recorded, SoldAt = T0.AddDays(dayOffset),
        ProductCode = "RESEAU-30", ContractIndex = index, FirstServiceDay = first, LastServiceDay = last,
    };

    private static ReplacementPlanResult Plan(IEnumerable<LostCardSale> sales, IReadOnlySet<long>? reconstituted = null, ReplacementProofFact? proof = null) =>
        ReplacementPlanner.Plan(Today, sales, reconstituted ?? None, linkedHolderId: 17, proof ?? new ReplacementProofFact(5, true, new DateOnly(2027, 6, 30)));

    [Fact]
    public void Rep01_ARunningContract_IsRebuiltProRata_FromToday_WithTheSameProductSlotAndLastDay()
    {
        var plan = Plan([Issue(), Contract(2, 1, new DateOnly(2027, 3, 1), new DateOnly(2027, 3, 30))]);

        var contract = Assert.Single(plan.Contracts);
        Assert.Equal(new ReplacementContract("GUICHET-01", 2, "RESEAU-30", 1, new DateOnly(2027, 3, 1), Today, new DateOnly(2027, 3, 30)), contract);
    }

    [Fact]
    public void Rep02_AFutureOriginalStart_IsKept_AndTheLastDayIsTheLastCoveredDay()
    {
        var plan = Plan([Contract(2, 0, new DateOnly(2027, 3, 20), new DateOnly(2027, 4, 18)), Contract(3, 1, Today, Today, dayOffset: 2)]);

        Assert.Equal([new DateOnly(2027, 3, 20), Today], plan.Contracts.Select(c => c.FirstServiceDay));
        Assert.Equal(0, plan.EndedContracts);
    }

    [Fact]
    public void Rep03_AnEndedContract_IsNotRebuilt_AndOnlyTheLastContractOfAReusedSlotCounts()
    {
        var plan = Plan(
        [
            Contract(2, 0, new DateOnly(2027, 1, 5), new DateOnly(2027, 2, 3)),
            Contract(3, 1, new DateOnly(2027, 2, 1), new DateOnly(2027, 3, 9), dayOffset: 2),       // terminé hier
            Contract(4, 0, new DateOnly(2027, 3, 5), new DateOnly(2027, 4, 3), dayOffset: 59),      // emplacement 0 réutilisé
        ]);

        var contract = Assert.Single(plan.Contracts);
        Assert.Equal(4, contract.OriginalSaleNumber);
        Assert.Equal(1, plan.EndedContracts);
    }

    [Fact]
    public void Rep04_AReconstitutionOnTheLostCard_IsItselfTheOriginal_OfTheNextReconstitution()
    {
        var plan = Plan([Issue(), Contract(9, 2, new DateOnly(2027, 2, 20), new DateOnly(2027, 3, 25), SaleTypes.Reconstitution)]);

        var contract = Assert.Single(plan.Contracts);
        Assert.Equal(("GUICHET-01", 9L, 2), (contract.OriginalSaleCounterCode, contract.OriginalSaleNumber, contract.ContractIndex));
        Assert.Equal(Today, contract.FirstServiceDay);
    }

    [Fact]
    public void Rep05_AContractAlreadyRebuilt_AndASaleNotRecorded_AreLeftOut()
    {
        var plan = Plan(
        [
            Contract(2, 0, Today, Today.AddDays(5)),
            Contract(3, 1, Today, Today.AddDays(5)) with { Result = SaleResults.Invalid },
        ], reconstituted: new HashSet<long> { 2 });

        Assert.Empty(plan.Contracts);
        Assert.Equal(1, plan.AlreadyReconstituted);
    }

    [Fact]
    public void Rep06_TheProfile_IsTheLastAttribution_WithTheIssueCardEnd_TheLinkedHolder_AndAProofStillValid()
    {
        var renewal = Issue(3, "UNIV", proof: 8) with { Type = SaleTypes.ProfileRenewal, CardLastServiceDay = null, SoldAt = T0.AddDays(20) };
        var plan = Plan([Issue(), renewal], proof: new ReplacementProofFact(8, true, new DateOnly(2027, 9, 30)));

        Assert.Equal(new ReplacementProfile("UNIV", new DateOnly(2027, 6, 30), new DateOnly(2031, 12, 31), 17, 8, new DateOnly(2027, 9, 30)), plan.Profile);
    }

    [Fact]
    public void Rep07_AProofThatNoLongerJustifies_IsNotOffered_AndACardWithoutAttribution_HasNoProfile()
    {
        var withdrawn = Plan([Issue()], proof: new ReplacementProofFact(5, false, new DateOnly(2027, 6, 30)));
        Assert.Null(withdrawn.Profile!.ProofId);
        Assert.Null(withdrawn.Profile.ProofLastValidDay);
        Assert.Equal("SCOLAIRE", withdrawn.Profile.ProfileCode);

        Assert.Null(Plan([Contract(2, 0, Today, Today)]).Profile);
    }
}
