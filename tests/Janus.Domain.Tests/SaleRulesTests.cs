using System.Security.Cryptography;
using Janus.Domain.Cards;
using Janus.Domain.Catalog;
using Janus.Domain.EdgeSync;
using Janus.Domain.Sales;

namespace Janus.Domain.Tests;

/// <summary>
/// Vente au guichet (lot 7.2a, ADR-010 §2.7 et §6 ; décisions G3 à G8, G12 et G13) : format figé du journal signé,
/// chaînage, règles de vente, inspection d'une vente bien signée et lien carte-porteur.
/// </summary>
public class SaleRulesTests
{
    private static readonly DateOnly SaleDay = new(2027, 3, 1);
    private static readonly DateTimeOffset SoldAt = new(2027, 3, 1, 9, 15, 30, 250, TimeSpan.Zero);

    private static DateOnly D(int year, int month, int day) => new(year, month, day);

    /// <summary>Clé de test fixe (scalaire privé 1…32) : sa clé publique est figée par test.</summary>
    private static ECDsa TestKey()
    {
        var d = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();
        return ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, D = d });
    }

    private static SaleJournalLine Subscription(int amount = 60_000) => new()
    {
        CounterCode = "GUICHET-01",
        SaleNumber = 2,
        PreviousHash = new string('A', 64),
        SoldAt = SoldAt,
        Type = SaleTypes.Subscription,
        CardUid = "04A1B2C3D4E5F6",
        HolderId = 17,
        ProfileCode = "SCOLAIRE",
        ProfileLastServiceDay = D(2027, 6, 30),
        ProductCode = "RESEAU-30",
        ContractIndex = 0,
        FirstServiceDay = D(2027, 3, 1),
        LastServiceDay = D(2027, 3, 30),
        AmountMillimes = amount,
        GridVersion = 3,
        CardCounter = 4,
        CardSeal = "0123456789ABCDEF",
        KeyVersion = 1,
    };

    private static SaleJournalLine Issue() => new()
    {
        CounterCode = "GUICHET-01",
        SaleNumber = 1,
        PreviousHash = SaleJournalFormat.GenesisHash,
        SoldAt = SoldAt,
        Type = SaleTypes.CardIssue,
        CardUid = "04A1B2C3D4E5F6",
        HolderId = 17,
        ProofId = 5,
        ProfileCode = "SCOLAIRE",
        ProfileLastServiceDay = D(2027, 6, 30),
        CardLastServiceDay = D(2031, 12, 31),
        AmountMillimes = 0,
    };

    private static SaleJournalLine Fee() => new()
    {
        CounterCode = "GUICHET-01",
        SaleNumber = 3,
        PreviousHash = new string('B', 64),
        SoldAt = SoldAt,
        Type = SaleTypes.NewCardFee,
        CardUid = "04A1B2C3D4E5F7",
        ReplacedCardUid = "04A1B2C3D4E5F6",
        AmountMillimes = 5_000,
        GridVersion = 3,
    };

    private static SaleJournalLine Reconstitution() => Subscription(0) with
    {
        Type = SaleTypes.Reconstitution,
        CardUid = "04A1B2C3D4E5F7",
        OriginalSaleCounterCode = "GUICHET-01",
        OriginalSaleNumber = 2,
        FirstServiceDay = D(2027, 3, 1),
        LastServiceDay = D(2027, 3, 30),
        GridVersion = null,
    };

    private static readonly SaleProfileFact School = new(7, ProfileNatures.School, true, new EndOfYear(6, 30));
    private static readonly SaleProfileFact Civil = new(8, ProfileNatures.Civil, true, null);
    private static readonly SaleProfileFact Free = new(9, ProfileNatures.Free, true, null);

    private static SaleFacts Facts(SaleProfileFact? profile = null, int? price = 60_000) => new()
    {
        SaleDay = SaleDay,
        Chain = new SaleChainVerdict(SaleChainStatus.Linked),
        CardSealStatus = SaleCardSealStatuses.Valid,
        CardKnown = true,
        LinkedHolderId = 17,
        Profile = profile ?? School,
        ProductDurationDays = 30,
        Grid = new SaleGridFact(3, 5_000, price),
    };

    private static IReadOnlyList<string> Findings(SaleJournalLine line, SaleFacts facts) =>
        [.. SaleInspector.Inspect(line, facts).Findings.Select(f => f.Type)];

    // ---------------------------------------------------------------- journal signé (G3) : format figé

    [Fact]
    public void Ven01_CanonicalLine_IsFrozen()
    {
        Assert.Equal(
            "JANUS-SALE/1|GUICHET-01|2|AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA|1803892530250|SUBSCRIPTION|04A1B2C3D4E5F6|17||SCOLAIRE|2027-06-30||RESEAU-30|0|2027-03-01|2027-03-30||||60000|3|4|0123456789ABCDEF|1",
            SaleJournalFormat.Canonical(Subscription()));
        Assert.Equal(
            "JANUS-SALE/1|GUICHET-01|1|0000000000000000000000000000000000000000000000000000000000000000|1803892530250|CARD_ISSUE|04A1B2C3D4E5F6|17|5|SCOLAIRE|2027-06-30|2031-12-31||||||||0||||",
            SaleJournalFormat.Canonical(Issue()));
    }

    [Fact]
    public void Ven02_LineHash_IsFrozen_AndCoversEveryField()
    {
        var canonical = SaleJournalFormat.Canonical(Subscription());
        Assert.Equal("4346DD148D6B17ABDAEF482CAE957AF49623467D41581DEF3F51922C88E0AAC4", SaleJournalFormat.Hash(canonical));
        Assert.NotEqual(SaleJournalFormat.Hash(canonical), SaleJournalFormat.Hash(SaleJournalFormat.Canonical(Subscription(60_001))));
        Assert.NotEqual(SaleJournalFormat.Hash(canonical), SaleJournalFormat.Hash(SaleJournalFormat.Canonical(Subscription() with { CounterCode = "GUICHET-02" })));
    }

    [Fact]
    public void Ven03_TestPublicKey_IsFrozen()
    {
        using var key = TestKey();
        Assert.Equal(
            "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEUVw9brnjlrkE0/7Kf1T9zQzB6Ze/N13KUVrQpsO0A19FNr46UPMY+/mlR1kCoiFQK+8NV+CMU7LMClbxfZ+TVA==",
            SaleJournalKeys.Export(key));
        Assert.Equal(SaleJournalKeys.Export(key), SaleJournalKeys.Normalize(SaleJournalKeys.Export(key)));
    }

    [Fact]
    public void Ven04_Signature_VerifiesOnlyTheSignedLine_WithTheCounterKey()
    {
        using var key = TestKey();
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var publicKey = SaleJournalKeys.Export(key);
        var canonical = SaleJournalFormat.Canonical(Subscription());
        var signature = SaleJournalFormat.Sign(key, canonical);

        Assert.Equal(SaleJournalFormat.SignatureHexLength, signature.Length);
        Assert.True(SaleJournalFormat.VerifySignature(publicKey, canonical, signature));
        Assert.False(SaleJournalFormat.VerifySignature(publicKey, SaleJournalFormat.Canonical(Subscription(0)), signature));
        Assert.False(SaleJournalFormat.VerifySignature(SaleJournalKeys.Export(other), canonical, signature));
        Assert.False(SaleJournalFormat.VerifySignature(publicKey, canonical, SaleJournalFormat.Sign(other, canonical)));
        Assert.False(SaleJournalFormat.VerifySignature(publicKey, canonical, null));
        Assert.False(SaleJournalFormat.VerifySignature(publicKey, canonical, signature.ToLowerInvariant()));
        Assert.False(SaleJournalFormat.VerifySignature(publicKey, canonical, signature[..^2]));
    }

    [Fact]
    public void Ven05_JournalKey_MustBeAP256PublicKey()
    {
        using var p384 = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        using var rsa = RSA.Create(2048);
        Assert.Null(SaleJournalKeys.Normalize(null));
        Assert.Null(SaleJournalKeys.Normalize("pas-une-cle"));
        Assert.Null(SaleJournalKeys.Normalize(Convert.ToBase64String(p384.ExportSubjectPublicKeyInfo())));
        Assert.Null(SaleJournalKeys.Normalize(Convert.ToBase64String(rsa.ExportSubjectPublicKeyInfo())));
        using var key = TestKey();
        Assert.Null(SaleJournalKeys.Normalize(Convert.ToBase64String([.. key.ExportSubjectPublicKeyInfo(), 0])));
    }

    // ---------------------------------------------------------------- forme d'une ligne

    [Fact]
    public void Ven06_WellFormedLines_OfEveryType_AreAccepted()
    {
        Assert.Null(SaleJournalFormat.Validate(Subscription()));
        Assert.Null(SaleJournalFormat.Validate(Issue()));
        Assert.Null(SaleJournalFormat.Validate(Fee()));
        Assert.Null(SaleJournalFormat.Validate(Reconstitution()));
        Assert.Null(SaleJournalFormat.Validate(Subscription() with
        {
            Type = SaleTypes.ProfileRenewal,
            ProductCode = null,
            ContractIndex = null,
            FirstServiceDay = null,
            LastServiceDay = null,
            GridVersion = null,
        }));
    }

    public static TheoryData<string, SaleJournalLine> MalformedLines() => new()
    {
        { "saleNumber", Subscription() with { SaleNumber = 0 } },
        { "previousHash", Subscription() with { PreviousHash = new string('a', 64) } },
        { "previousHash", Subscription() with { PreviousHash = "ABC" } },
        { "type", Subscription() with { Type = "GIFT" } },
        { "cardUid", Subscription() with { CardUid = "04a1" } },
        { "cardUid", Subscription() with { CardUid = "04|A1" } },
        { "counterCode", Subscription() with { CounterCode = "G|1" } },
        { "amountMillimes", Subscription(-1) },
        { "amountMillimes", Subscription(1_000_001) },
        { "holderId", Subscription() with { HolderId = 0 } },
        { "proofId", Subscription() with { ProofId = 5 } },
        { "proofId", Issue() with { HolderId = null } },
        { "cardCounter", Subscription() with { CardCounter = null } },
        { "cardCounter", Subscription() with { CardCounter = 0 } },
        { "cardSeal", Subscription() with { CardSeal = "0123456789abcdef" } },
        { "keyVersion", Subscription() with { KeyVersion = 256 } },
        { "cardCounter", Issue() with { CardCounter = 1, CardSeal = "0123456789ABCDEF", KeyVersion = 1 } },
        { "contractIndex", Subscription() with { ContractIndex = 4 } },
        { "lastServiceDay", Subscription() with { LastServiceDay = D(2027, 2, 28) } },
        { "productCode", Subscription() with { ProductCode = "réseau" } },
        { "gridVersion", Subscription() with { GridVersion = null } },
        { "originalSaleNumber", Subscription() with { OriginalSaleCounterCode = "GUICHET-01", OriginalSaleNumber = 1 } },
        { "originalSaleNumber", Reconstitution() with { OriginalSaleNumber = null } },
        { "cardLastServiceDay", Issue() with { CardLastServiceDay = null } },
        { "productCode", Issue() with { ProductCode = "RESEAU-30" } },
        { "replacedCardUid", Fee() with { ReplacedCardUid = null } },
        { "replacedCardUid", Fee() with { ReplacedCardUid = "04A1B2C3D4E5F7" } },
        { "profileCode", Fee() with { ProfileCode = "CIVIL" } },
        { "gridVersion", Fee() with { GridVersion = null } },
    };

    [Theory]
    [MemberData(nameof(MalformedLines), DisableDiscoveryEnumeration = true)]
    public void Ven07_AMalformedLine_NamesTheFaultyField(string field, SaleJournalLine line) =>
        Assert.Equal(field, SaleJournalFormat.Validate(line));

    // ---------------------------------------------------------------- chaînage et continuité (G3)

    [Fact]
    public void Ven08_FirstSale_ChainsToTheGenesisHash()
    {
        var first = Issue();
        var hash = SaleJournalFormat.Hash(SaleJournalFormat.Canonical(first));
        Assert.Equal(SaleChainStatus.Linked, SaleSequenceRules.Evaluate(first, hash, null, 0, null).Status);
        var broken = SaleSequenceRules.Evaluate(first with { PreviousHash = new string('1', 64) }, hash, null, 0, null);
        Assert.Equal((SaleChainStatus.Broken, "genesis"), (broken.Status, broken.Reason));
    }

    [Fact]
    public void Ven09_ASale_ChainsToThePreviousStoredLine()
    {
        var line = Subscription();
        var hash = SaleJournalFormat.Hash(SaleJournalFormat.Canonical(line));
        Assert.Equal(SaleChainStatus.Linked, SaleSequenceRules.Evaluate(line, hash, new string('A', 64), 1, null).Status);
        var broken = SaleSequenceRules.Evaluate(line, hash, new string('C', 64), 1, null);
        Assert.Equal((SaleChainStatus.Broken, "previous_hash"), (broken.Status, broken.Reason));
    }

    [Fact]
    public void Ven10_AMissingPreviousSale_IsAGap_FromTheHighestStoredNumber()
    {
        var line = Subscription() with { SaleNumber = 7 };
        var verdict = SaleSequenceRules.Evaluate(line, "H", null, 3, null);
        Assert.Equal((SaleChainStatus.Gap, 4L, 6L), (verdict.Status, verdict.MissingFrom!.Value, verdict.MissingTo!.Value));
        var fromStart = SaleSequenceRules.Evaluate(line, "H", null, 0, null);
        Assert.Equal((1L, 6L), (fromStart.MissingFrom!.Value, fromStart.MissingTo!.Value));
    }

    [Fact]
    public void Ven11_ALateSale_MustBeTheOneTheNextSaleChained()
    {
        var line = Subscription();
        var hash = SaleJournalFormat.Hash(SaleJournalFormat.Canonical(line));
        Assert.Equal(SaleChainStatus.Linked, SaleSequenceRules.Evaluate(line, hash, new string('A', 64), 1, hash).Status);
        var rewritten = SaleSequenceRules.Evaluate(line, hash, new string('A', 64), 1, new string('F', 64));
        Assert.Equal((SaleChainStatus.Broken, "next_hash"), (rewritten.Status, rewritten.Reason));
    }

    [Fact]
    public void Ven12_HighestNumberBelow_IsBelowTheSale() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => SaleSequenceRules.Evaluate(Subscription(), "H", null, 2, null));

    // ---------------------------------------------------------------- règles de vente (G5 à G7)

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(30, true)]
    [InlineData(31, false)]
    public void Ven13_Start_IsBetweenTheSaleDayAndThirtyDaysLater(int offset, bool allowed) =>
        Assert.Equal(allowed, SaleRules.IsStartAllowed(SaleDay, SaleDay.AddDays(offset)));

    [Fact]
    public void Ven14_AFreeProfile_IsAlwaysSoldAtZero()
    {
        Assert.Equal(0, SaleRules.ExpectedSubscriptionPrice(ProfileNatures.Free, 12_000));
        Assert.Equal(12_000, SaleRules.ExpectedSubscriptionPrice(ProfileNatures.School, 12_000));
    }

    [Fact]
    public void Ven15_ASlot_IsReusedOnlyOnceItsContractHasEnded()
    {
        CardContractSlot[] contracts = [new(0, SaleDay.AddDays(-1)), new(1, SaleDay), new(2, SaleDay.AddDays(40))];
        Assert.True(SaleRules.IsSlotFree(contracts, 0, SaleDay));
        Assert.False(SaleRules.IsSlotFree(contracts, 1, SaleDay));
        Assert.False(SaleRules.IsSlotFree(contracts, 2, SaleDay));
        Assert.True(SaleRules.IsSlotFree(contracts, 3, SaleDay));
        Assert.Equal(0, SaleRules.ChooseSlot(contracts, SaleDay));
    }

    [Fact]
    public void Ven16_AFullCard_HasNoSlot()
    {
        CardContractSlot[] contracts = [new(0, SaleDay), new(1, SaleDay), new(2, SaleDay), new(3, SaleDay.AddDays(5))];
        Assert.Null(SaleRules.ChooseSlot(contracts, SaleDay));
        Assert.Equal(0, SaleRules.ChooseSlot(contracts, SaleDay.AddDays(1)));
    }

    [Theory]
    [InlineData(-20, 0)]  // abonnement en cours : au prorata, à partir de la reconstitution
    [InlineData(0, 0)]
    [InlineData(12, 12)]  // début d'origine encore à venir : conservé
    public void Ven39_AReconstitution_StartsOnItsDay_OrOnTheOriginalFutureStart(int originalOffset, int expectedOffset) =>
        Assert.Equal(SaleDay.AddDays(expectedOffset), SaleRules.ReconstitutionFirstDay(SaleDay, SaleDay.AddDays(originalOffset)));

    // ---------------------------------------------------------------- inspection d'une vente bien signée (G4)

    [Fact]
    public void Ven17_ASaleThatFollowsTheRules_HasNoFinding() =>
        Assert.Empty(Findings(Subscription(), Facts()));

    [Fact]
    public void Ven18_APriceDifferentFromTheGrid_IsRecordedWithAnAnomaly()
    {
        var inspection = SaleInspector.Inspect(Subscription(55_000), Facts());
        var finding = Assert.Single(inspection.Findings);
        Assert.Equal(SaleAnomalyTypes.PriceMismatch, finding.Type);
        Assert.Contains("amount=55000, expected=60000", finding.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void Ven19_AFreeProfileSoldWithAPrice_IsAPriceMismatch_EvenIfTheGridSaysOtherwise()
    {
        Assert.Equal([SaleAnomalyTypes.PriceMismatch], Findings(Subscription(10_000) with { ProfileLastServiceDay = D(2027, 12, 31), HolderId = 17 }, Facts(Free, price: 10_000)));
        Assert.Empty(Findings(Subscription(0) with { ProfileLastServiceDay = D(2027, 12, 31) }, Facts(Free, price: 10_000)));
    }

    [Fact]
    public void Ven20_AProductOrPairAbsentFromTheGrid_IsNotInGrid()
    {
        Assert.Equal([SaleAnomalyTypes.NotInGrid], Findings(Subscription(), Facts(price: null)));
        Assert.Equal([SaleAnomalyTypes.NotInGrid], Findings(Subscription(), Facts() with { Grid = null }));
        Assert.Contains(SaleAnomalyTypes.NotInGrid, Findings(Subscription(), Facts() with { ProductDurationDays = null }));
    }

    [Fact]
    public void Ven21_AStartMoreThanThirtyDaysAfterTheSale_IsOutOfRange()
    {
        var late = Subscription() with { FirstServiceDay = SaleDay.AddDays(31), LastServiceDay = SaleDay.AddDays(60) };
        Assert.Contains(SaleAnomalyTypes.StartOutOfRange, Findings(late with { ProfileLastServiceDay = null }, Facts(Civil) with { LinkedHolderId = null }));
        var atThirty = Subscription() with { FirstServiceDay = SaleDay.AddDays(30), LastServiceDay = SaleDay.AddDays(59), ProfileLastServiceDay = null };
        Assert.Empty(Findings(atThirty, Facts(Civil) with { LinkedHolderId = null }));
        var before = Subscription() with { FirstServiceDay = SaleDay.AddDays(-1), LastServiceDay = SaleDay.AddDays(28) };
        Assert.Equal([SaleAnomalyTypes.StartOutOfRange], Findings(before, Facts()));
    }

    [Fact]
    public void Ven22_TheLastDay_FollowsTheDurationAndTheProfileTruncation()
    {
        // Scolaire jusqu'au 30 juin : un abonnement de 30 journées commencé le 15 juin est tronqué au 30 juin.
        var truncated = Subscription() with { FirstServiceDay = D(2027, 3, 1), LastServiceDay = D(2027, 3, 30), ProfileLastServiceDay = D(2027, 3, 20) };
        Assert.Equal([SaleAnomalyTypes.TermMismatch], Findings(truncated, Facts()));
        Assert.Empty(Findings(truncated with { LastServiceDay = D(2027, 3, 20) }, Facts()));
        Assert.Equal([SaleAnomalyTypes.TermMismatch], Findings(Subscription() with { LastServiceDay = D(2027, 3, 31) }, Facts()));
    }

    [Fact]
    public void Ven23_AnOngoingContractSlot_IsInUse()
    {
        var facts = Facts() with { CardContracts = [new CardContractSlot(0, SaleDay)] };
        Assert.Equal([SaleAnomalyTypes.SlotInUse], Findings(Subscription(), facts));
        Assert.Empty(Findings(Subscription(), facts with { CardContracts = [new CardContractSlot(0, SaleDay.AddDays(-1))] }));
    }

    [Fact]
    public void Ven24_CardStateAndSeal_AreChecked()
    {
        Assert.Contains(SaleAnomalyTypes.CardUnknown, Findings(Subscription(), Facts() with { CardKnown = false, LinkedHolderId = null }));
        Assert.Equal([SaleAnomalyTypes.CardSealInvalid], Findings(Subscription(), Facts() with { CardSealStatus = SaleCardSealStatuses.Invalid }));
        var gap = Findings(Subscription(), Facts() with { Chain = new SaleChainVerdict(SaleChainStatus.Gap, 1, 1) });
        Assert.Equal([SaleAnomalyTypes.SequenceGap], gap);
    }

    [Fact]
    public void Ven25_ACardIssue_IsFree_AndOnlyOnce()
    {
        var facts = Facts() with { CardKnown = false, LinkedHolderId = null, Proof = new SaleProofFact(17, true, D(2027, 6, 30)) };
        Assert.Empty(Findings(Issue(), facts));
        Assert.Equal([SaleAnomalyTypes.PriceMismatch], Findings(Issue() with { AmountMillimes = 5_000 }, facts));
        Assert.Equal([SaleAnomalyTypes.CardAlreadyIssued], Findings(Issue(), facts with { CardKnown = true, LinkedHolderId = 17 }));
    }

    [Fact]
    public void Ven26_ANewCardFee_IsOnlyForAReplacementAfterLossOrTheft()
    {
        var lost = Facts() with { CardKnown = false, LinkedHolderId = null, ReplacedCardKnown = true, ReplacedCardDeclared = true };
        Assert.Empty(Findings(Fee(), lost));
        Assert.Equal([SaleAnomalyTypes.FeeWithoutLoss], Findings(Fee(), lost with { ReplacedCardDeclared = false }));
        Assert.Equal([SaleAnomalyTypes.FeeWithoutLoss], Findings(Fee(), lost with { ReplacedCardKnown = false }));
        Assert.Equal([SaleAnomalyTypes.PriceMismatch], Findings(Fee() with { AmountMillimes = 4_000 }, lost));
        Assert.Equal([SaleAnomalyTypes.NotInGrid], Findings(Fee(), lost with { Grid = null }));
    }

    [Fact]
    public void Ven27_AReconstitution_KeepsTheOriginalProductAndLastDay_AtZero()
    {
        var facts = Facts() with { Original = new SaleOriginalFact("RESEAU-30", D(2027, 3, 30), "04A1B2C3D4E5F6", false), CardReplacesUid = "04A1B2C3D4E5F6" };
        Assert.Empty(Findings(Reconstitution(), facts));
        Assert.Equal([SaleAnomalyTypes.TermMismatch], Findings(Reconstitution() with { LastServiceDay = D(2027, 4, 29) }, facts));
        Assert.Equal([SaleAnomalyTypes.PriceMismatch], Findings(Reconstitution() with { AmountMillimes = 60_000 }, facts));
        Assert.Equal([SaleAnomalyTypes.OriginalNotFound], Findings(Reconstitution(), facts with { Original = null }));
    }

    [Fact]
    public void Ven28_ANonCivilAttribution_NeedsAProofOfTheSameHolderThatCoversTheDay()
    {
        var facts = Facts() with { CardKnown = false, LinkedHolderId = null, Proof = new SaleProofFact(17, true, D(2027, 6, 30)) };
        Assert.Empty(Findings(Issue(), facts));
        Assert.Equal([SaleAnomalyTypes.ProofMissing], Findings(Issue(), facts with { Proof = new SaleProofFact(17, false, D(2027, 6, 30)) }));
        Assert.Equal([SaleAnomalyTypes.ProofMissing], Findings(Issue(), facts with { Proof = new SaleProofFact(99, true, D(2027, 6, 30)) }));
        Assert.Equal([SaleAnomalyTypes.ProofMissing], Findings(Issue() with { ProofId = null }, facts with { Proof = null }));
    }

    [Fact]
    public void Ven29_TheProfileEnd_FollowsProfileEndRule()
    {
        var facts = Facts() with { CardKnown = false, LinkedHolderId = null, Proof = new SaleProofFact(17, true, D(2027, 6, 30)) };
        Assert.Equal([SaleAnomalyTypes.TermMismatch], Findings(Issue() with { ProfileLastServiceDay = D(2028, 6, 30) }, facts));
        var free = facts with { Profile = Free, Proof = new SaleProofFact(17, true, D(2027, 9, 1)) };
        Assert.Empty(Findings(Issue() with { ProfileCode = "GRAT", ProfileLastServiceDay = D(2027, 9, 1) }, free));
        var civil = facts with { Profile = Civil, Proof = null };
        Assert.Empty(Findings(Issue() with { ProfileCode = "CIVIL", ProfileLastServiceDay = null, ProofId = null }, civil));
        Assert.Equal([SaleAnomalyTypes.TermMismatch], Findings(Issue() with { ProfileCode = "CIVIL", ProofId = null }, civil));
        Assert.Equal([SaleAnomalyTypes.NotInGrid], Findings(Issue(), facts with { Profile = School with { ActiveOnSaleDay = false } }));
    }

    // ---------------------------------------------------------------- lien carte-porteur (G8)

    [Fact]
    public void Ven30_TheFirstSaleWithAHolder_LinksTheCard_Once()
    {
        var facts = Facts() with { CardKnown = false, LinkedHolderId = null, Proof = new SaleProofFact(17, true, D(2027, 6, 30)) };
        Assert.Equal(17, SaleInspector.Inspect(Issue(), facts).HolderToLink);
        Assert.Null(SaleInspector.Inspect(Subscription(), Facts()).HolderToLink);
    }

    [Fact]
    public void Ven31_ALinkedCard_NeverChangesHolder()
    {
        var inspection = SaleInspector.Inspect(Subscription() with { HolderId = 18 }, Facts());
        Assert.Null(inspection.HolderToLink);
        Assert.Equal([SaleAnomalyTypes.HolderMismatch], inspection.Findings.Select(f => f.Type));
    }

    [Fact]
    public void Ven32_ANonCivilProfile_RequiresAHolder_ACivilCardMayBeAnonymous()
    {
        Assert.Equal([SaleAnomalyTypes.HolderRequired], Findings(Subscription() with { HolderId = null }, Facts() with { LinkedHolderId = null }));
        var civil = Subscription() with { HolderId = null, ProfileCode = "CIVIL", ProfileLastServiceDay = null };
        Assert.Empty(Findings(civil, Facts(Civil) with { LinkedHolderId = null }));
        Assert.True(CardHolderRules.RequiresHolder(ProfileNatures.University));
        Assert.False(CardHolderRules.RequiresHolder(ProfileNatures.Civil));
    }

    [Fact]
    public void Ven33_AnAnonymousCardMovingToANonCivilProfile_GetsItsHolder()
    {
        var renewal = Subscription() with
        {
            Type = SaleTypes.ProfileRenewal,
            ProductCode = null,
            ContractIndex = null,
            FirstServiceDay = null,
            LastServiceDay = null,
            GridVersion = null,
            AmountMillimes = 0,
            ProofId = 5,
        };
        var facts = Facts() with { LinkedHolderId = null, Proof = new SaleProofFact(17, true, D(2027, 6, 30)) };
        var inspection = SaleInspector.Inspect(renewal, facts);
        Assert.Empty(inspection.Findings);
        Assert.Equal(17, inspection.HolderToLink);
    }

    [Fact]
    public void Ven34_AReplacementCard_IsLinkedToTheHolderOfTheReplacedCard()
    {
        var replacement = Issue() with { HolderId = null, ProofId = null, ReplacedCardUid = "04FFFFFFFFFFFF", ProfileCode = "CIVIL", ProfileLastServiceDay = null };
        var facts = Facts(Civil) with { CardKnown = false, LinkedHolderId = null, ReplacedCardKnown = true, ReplacedCardDeclared = true, ReplacedCardHolderId = 17 };
        Assert.Equal(17, SaleInspector.Inspect(replacement, facts).HolderToLink);
        var other = SaleInspector.Inspect(replacement with { HolderId = 18 }, facts);
        Assert.Null(other.HolderToLink);
        Assert.Equal([SaleAnomalyTypes.HolderMismatch], other.Findings.Select(f => f.Type));
    }

    [Fact]
    public void Ven35_ANewCardFee_LinksNoHolder()
    {
        var facts = Facts() with { CardKnown = true, LinkedHolderId = null, ReplacedCardKnown = true, ReplacedCardDeclared = true, ReplacedCardHolderId = 17 };
        Assert.Null(SaleInspector.Inspect(Fee() with { HolderId = 17 }, facts).HolderToLink);
    }

    // ---------------------------------------------------------------- contrat sans vente (G12) et suite des compteurs (G13)

    [Fact]
    public void Ven36_ContractWithoutSale_IsDueAfterExactlySevenDays()
    {
        var first = new DateTimeOffset(2027, 3, 1, 8, 0, 0, TimeSpan.Zero);
        Assert.False(ContractWithoutSaleRule.IsDue(first, first.AddDays(7).AddTicks(-1)));
        Assert.True(ContractWithoutSaleRule.IsDue(first, first.AddDays(7)));
        Assert.Equal(first, ContractWithoutSaleRule.Cutoff(first.AddDays(7)));
    }

    [Fact]
    public void Ven37_SalesAndPassages_FormOneCounterSequence_WithoutFalseGap()
    {
        var at = new DateTimeOffset(2027, 3, 1, 8, 0, 0, TimeSpan.Zero);
        SettlementCandidate[] candidates =
        [
            new() { EdgePassageId = 10, TerminalId = "BUS-1", EventId = Guid.NewGuid(), Counter = 1, ReceivedAt = at },
            new() { SaleId = 5, TerminalId = "GUICHET-01", Counter = 2, ReceivedAt = at.AddMinutes(1) },
            new() { EdgePassageId = 11, TerminalId = "BUS-2", EventId = Guid.NewGuid(), Counter = 3, ReceivedAt = at },
        ];
        var plan = EdgeSettlementPlanner.Plan(new SettlementChainState(0, new HashSet<long>()), candidates, at.AddMinutes(2), TimeSpan.FromDays(7));
        Assert.All(plan.Steps, s => Assert.Equal(EdgeSettlementOutcomes.Posted, s.Outcome));
        Assert.Equal([1L, 2L, 3L], plan.Steps.Select(s => s.Counter));
        Assert.Equal(5, plan.Steps[1].Passage.SaleId);
        Assert.Null(plan.WaitingForCounter);
    }

    // ---------------------------------------------------------------- perte et vol (lot 7.2b-2, H12)

    [Fact]
    public void Ven40_AReplacementIssue_NeedsADeclaredLostCard()
    {
        var replacement = Issue() with { ReplacedCardUid = "04FFFFFFFFFFFF" };
        var facts = Facts() with
        {
            CardKnown = false,
            LinkedHolderId = null,
            ReplacedCardKnown = true,
            ReplacedCardDeclared = true,
            ReplacedCardHolderId = 17,
            Proof = new SaleProofFact(17, true, D(2027, 6, 30))
        };
        Assert.Empty(Findings(replacement, facts));
        Assert.Equal([SaleAnomalyTypes.ReplacementWithoutLoss], Findings(replacement, facts with { ReplacedCardDeclared = false }));
        Assert.Equal([SaleAnomalyTypes.ReplacementWithoutLoss], Findings(replacement, facts with { ReplacedCardKnown = false, ReplacedCardHolderId = null }));
        Assert.Empty(Findings(Issue(), facts with { ReplacedCardKnown = false, ReplacedCardDeclared = false }));
    }

    [Fact]
    public void Ven41_AnOriginalSale_IsRebuiltOnce_AndOnlyOnTheCardThatReplacesItsCard()
    {
        var facts = Facts() with { Original = new SaleOriginalFact("RESEAU-30", D(2027, 3, 30), "04A1B2C3D4E5F6", false), CardReplacesUid = "04A1B2C3D4E5F6" };
        Assert.Empty(Findings(Reconstitution(), facts));
        Assert.Equal([SaleAnomalyTypes.AlreadyReconstituted],
            Findings(Reconstitution(), facts with { Original = facts.Original! with { AlreadyReconstituted = true } }));
        Assert.Equal([SaleAnomalyTypes.OriginalNotReplaced], Findings(Reconstitution(), facts with { CardReplacesUid = "04000000000000" }));
        Assert.Equal([SaleAnomalyTypes.OriginalNotReplaced], Findings(Reconstitution(), facts with { CardReplacesUid = null }));
    }

    [Theory]
    [InlineData(CardBlockStates.Lost)]
    [InlineData(CardBlockStates.Stolen)]
    [InlineData(CardBlockStates.Blocked)]
    public void Ven43_ASubscriptionOrARenewal_OnACardBlockedAtSaleTime_IsRecordedWithAnAnomaly(string state)
    {
        var renewal = Subscription() with
        {
            Type = SaleTypes.ProfileRenewal,
            ProductCode = null,
            ContractIndex = null,
            FirstServiceDay = null,
            LastServiceDay = null,
            GridVersion = null,
            AmountMillimes = 0,
            ProofId = 5,
        };
        var blocked = Facts() with { CardStateAtSale = state, Proof = new SaleProofFact(17, true, D(2027, 6, 30)) };
        var subscription = SaleInspector.Inspect(Subscription(), blocked);
        Assert.Equal([new SaleFinding(SaleAnomalyTypes.CardBlocked, $"state={state}")], subscription.Findings);
        Assert.Equal([SaleAnomalyTypes.CardBlocked], Findings(renewal, blocked));
        Assert.Empty(Findings(Subscription(), blocked with { CardStateAtSale = CardBlockStates.Usable }));
        Assert.Empty(Findings(renewal, blocked with { CardStateAtSale = CardBlockStates.Usable }));
        Assert.Equal(CardBlockStates.Usable, Facts().CardStateAtSale);
    }

    [Fact]
    public void Ven44_AReconstitution_AnIssueOrAFee_NeverRaisesCardBlocked()
    {
        // La reconstitution écrit la carte de remplacement : elle n'est jamais concernée (SimDemo14 reste sans anomalie).
        var original = new SaleOriginalFact("RESEAU-30", D(2027, 3, 30), "04A1B2C3D4E5F6", false);
        Assert.Empty(Findings(Reconstitution(), Facts() with { Original = original, CardReplacesUid = "04A1B2C3D4E5F6", CardStateAtSale = CardBlockStates.Lost }));
        Assert.DoesNotContain(SaleAnomalyTypes.CardBlocked, Findings(Issue(), Facts() with { CardKnown = false, CardStateAtSale = CardBlockStates.Stolen }));
        Assert.Empty(Findings(Fee(), Facts() with { ReplacedCardKnown = true, ReplacedCardDeclared = true, CardStateAtSale = CardBlockStates.Lost }));
    }

    [Fact]
    public void Ven42_TheDemoCounterKey_DerivesFromAPublicLabel_AndIsFrozen()
    {
        using var key = SaleJournalKeys.CreateDemoCounterKey();
        Assert.Equal("JANUS-SIMULATION-ONLY/DEMO-COUNTER-JOURNAL/v1", SaleJournalKeys.DemoCounterKeyLabel);
        Assert.Equal(
            "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAE6pbTD9alb6dPJo63b95CqNRAB9V4XhwzFHK3+u17e0Q4YjpOowkU7wVdKi3+dJv+ZY9YsxcZzDu7Eaq3N0gDjQ==",
            SaleJournalKeys.DemoCounterPublicKey);
        Assert.Equal(SaleJournalKeys.DemoCounterPublicKey, SaleJournalKeys.Export(key));
        Assert.True(SaleJournalKeys.IsDemoCounterKey(SaleJournalKeys.DemoCounterPublicKey));
        using var other = TestKey();
        Assert.False(SaleJournalKeys.IsDemoCounterKey(SaleJournalKeys.Export(other)));
        Assert.False(SaleJournalKeys.IsDemoCounterKey(null));
        var canonical = SaleJournalFormat.Canonical(Subscription());
        Assert.True(SaleJournalFormat.VerifySignature(SaleJournalKeys.DemoCounterPublicKey, canonical, SaleJournalFormat.Sign(key, canonical)));
    }

    [Fact]
    public void Ven38_ContractualValues_AreFrozen()
    {
        Assert.Equal(["SUBSCRIPTION", "CARD_ISSUE", "PROFILE_RENEWAL", "RECONSTITUTION", "NEW_CARD_FEE"], SaleTypes.All);
        Assert.Equal(["RECORDED", "DUPLICATE", "CONFLICT", "ANOMALY", "INVALID"], SaleResults.All);
        Assert.Equal(23, SaleAnomalyTypes.All.Count);
        Assert.Equal(["SALE_ALREADY_RECONSTITUTED", "SALE_ORIGINAL_NOT_REPLACED", "SALE_CARD_BLOCKED"], SaleAnomalyTypes.All.TakeLast(3));
        Assert.Equal(SaleAnomalyTypes.All.Count, SaleAnomalyTypes.All.Distinct().Count());
        Assert.All(SaleAnomalyTypes.All, t => Assert.StartsWith("SALE_", t, StringComparison.Ordinal));
        Assert.Equal("CONTRACT_WITHOUT_SALE", EdgeAnomalyTypes.ContractWithoutSale);
        Assert.Equal(30, SaleRules.MaxStartDelayDays);
        Assert.True(SaleTypes.WritesCard(SaleTypes.ProfileRenewal));
        Assert.False(SaleTypes.WritesCard(SaleTypes.CardIssue));
        Assert.False(SaleTypes.WritesCard(SaleTypes.NewCardFee));
    }
}
