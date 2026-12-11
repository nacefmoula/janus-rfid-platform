using Janus.CardSecurity;

namespace Janus.Edge.Tests;

/// <summary>
/// Sceaux du modèle sans porte-monnaie (ADR-010 §5 et §7.1, lot 7.0a) : environnement, contrat, transaction v2.
/// Les vecteurs figent le format ; les tests de falsification sont la base des cas K15 à K18 du kit (lot 7.0b).
/// </summary>
public class CardSealsV2Tests
{
    private const string Uid = "04A1B2C3D4E5F6";
    private const string OtherUid = "04A1B2C3D4E5F7";

    private static readonly SealedEnvironment Environment = new(new DateOnly(2030, 12, 31), "SCOLAIRE", new DateOnly(2027, 6, 30));

    private static readonly SealedContract Contract = new(
        Index: 1,
        ProductCode: "MONTH-LINES",
        FirstServiceDay: new DateOnly(2027, 1, 10),
        LastServiceDay: new DateOnly(2027, 2, 8),
        WholeNetwork: false,
        Lines: [new SealedLine("L1", ["S1", "S2"]), new SealedLine("L4", ["S7"])],
        VariantCode: 0,
        SaleEquipmentId: "GUICHET-01",
        SaleNumber: 41);

    private static readonly SealedPassage Passage = new(
        OccurredAt: new DateTimeOffset(2027, 1, 11, 7, 30, 0, 123, TimeSpan.Zero),
        EquipmentId: "BUS-001",
        TransactionCounter: 5,
        ContractIndex: 1,
        SaleEquipmentId: "GUICHET-01",
        SaleNumber: 41,
        LineId: "L1",
        SectionId: "S2");

    private static readonly SimulationKeySet Keys = SimulationKeySet.Test;

    private static string EnvironmentSeal(SealedEnvironment environment, string uid = Uid) =>
        Convert.ToHexString(JanusCardSeals.ComputeEnvironmentSeal(JanusCardKeys.DeriveCardKey(Keys.DataSealMasterKey(), uid), uid, environment));

    private static string ContractSeal(SealedContract contract, string uid = Uid) =>
        Convert.ToHexString(JanusCardSeals.ComputeContractSeal(JanusCardKeys.DeriveCardKey(Keys.DataSealMasterKey(), uid), uid, contract));

    private static string PassageSeal(SealedPassage passage, string uid = Uid) =>
        Convert.ToHexString(JanusCardSeals.ComputeTransactionSealV2(JanusCardKeys.DeriveCardKey(Keys.MacMasterKey(), uid), uid, passage));

    // ---- Vecteurs figés ----

    [Fact]
    public void Vectors_AreFrozen()
    {
        Assert.Equal("98150F084E967AB5", EnvironmentSeal(Environment));
        Assert.Equal("146FEF7638D3CED0", EnvironmentSeal(Environment with { ProfileCode = "CIVIL", ProfileLastServiceDay = null }));
        Assert.Equal("E275A3779E47232C", ContractSeal(Contract));
        Assert.Equal("8A44A44BC0A5BCBA", ContractSeal(Contract with { WholeNetwork = true, Lines = [], VariantCode = 1 }));
        Assert.Equal("7E9C6B922291E965", PassageSeal(Passage));
    }

    [Fact]
    public void Seals_Are8BytesInUppercaseHex()
    {
        Assert.Matches("^[0-9A-F]{16}$", EnvironmentSeal(Environment));
        Assert.Matches("^[0-9A-F]{16}$", ContractSeal(Contract));
        Assert.Matches("^[0-9A-F]{16}$", PassageSeal(Passage));
    }

    // ---- Vérification ----

    [Fact]
    public void Verify_AcceptsTheSealsComputedWithTheCardKeys()
    {
        Assert.True(JanusCardSeals.VerifyEnvironmentSeal(Keys.DataSealMasterKey(), Uid, Environment, EnvironmentSeal(Environment)));
        Assert.True(JanusCardSeals.VerifyContractSeal(Keys.DataSealMasterKey(), Uid, Contract, ContractSeal(Contract)));
        Assert.True(JanusCardSeals.VerifyTransactionSealV2(Keys.MacMasterKey(), Uid, Passage, PassageSeal(Passage)));
    }

    // Cas désignés par un nom (type sérialisable, xUnit1044) : chaque cas reste visible dans l'explorateur de tests.

    private static readonly Dictionary<string, SealedEnvironment> TamperedEnvironmentCases = new(StringComparer.Ordinal)
    {
        ["card-end-extended"] = Environment with { CardLastServiceDay = new DateOnly(2031, 12, 31) },
        ["profile-changed"] = Environment with { ProfileCode = "CIVIL" },
        ["profile-end-extended"] = Environment with { ProfileLastServiceDay = new DateOnly(2028, 6, 30) },
        ["profile-end-removed"] = Environment with { ProfileLastServiceDay = null },
    };

    private static readonly Dictionary<string, SealedContract> TamperedContractCases = new(StringComparer.Ordinal)
    {
        ["slot"] = Contract with { Index = 2 },
        ["product"] = Contract with { ProductCode = "YEAR-LINES" },
        ["first-day"] = Contract with { FirstServiceDay = new DateOnly(2027, 1, 9) },
        ["last-day"] = Contract with { LastServiceDay = new DateOnly(2027, 3, 8) },
        ["whole-network"] = Contract with { WholeNetwork = true, Lines = [] },
        ["section-added"] = Contract with { Lines = [new SealedLine("L1", ["S1", "S2", "S3"]), new SealedLine("L4", ["S7"])] },
        ["line-changed"] = Contract with { Lines = [new SealedLine("L1", ["S1", "S2"]), new SealedLine("L5", ["S7"])] },
        ["variant"] = Contract with { VariantCode = 1 },
        ["sale-equipment"] = Contract with { SaleEquipmentId = "GUICHET-02" },
        ["sale-number"] = Contract with { SaleNumber = 42 },
    };

    private static readonly Dictionary<string, SealedPassage> TamperedPassageCases = new(StringComparer.Ordinal)
    {
        ["occurred-at"] = Passage with { OccurredAt = Passage.OccurredAt.AddMilliseconds(1) },
        ["equipment"] = Passage with { EquipmentId = "BUS-002" },
        ["counter"] = Passage with { TransactionCounter = 6 },
        ["contract-slot"] = Passage with { ContractIndex = 0 },
        ["sale-equipment"] = Passage with { SaleEquipmentId = "GUICHET-02" },
        ["sale-number"] = Passage with { SaleNumber = 40 },
        ["line"] = Passage with { LineId = "L4" },
        ["section"] = Passage with { SectionId = "S1" },
    };

    public static TheoryData<string> TamperedEnvironments() => [.. TamperedEnvironmentCases.Keys];

    public static TheoryData<string> TamperedContracts() => [.. TamperedContractCases.Keys];

    public static TheoryData<string> TamperedPassages() => [.. TamperedPassageCases.Keys];

    [Theory]
    [MemberData(nameof(TamperedEnvironments))]
    public void Verify_RejectsAProfileOrCardEndModifiedWithoutTheKey(string tamperedCase)
    {
        Assert.False(JanusCardSeals.VerifyEnvironmentSeal(Keys.DataSealMasterKey(), Uid, TamperedEnvironmentCases[tamperedCase], EnvironmentSeal(Environment)));
    }

    [Theory]
    [MemberData(nameof(TamperedContracts))]
    public void Verify_RejectsAContractModifiedWithoutTheKey(string tamperedCase)
    {
        Assert.False(JanusCardSeals.VerifyContractSeal(Keys.DataSealMasterKey(), Uid, TamperedContractCases[tamperedCase], ContractSeal(Contract)));
    }

    [Theory]
    [MemberData(nameof(TamperedPassages))]
    public void Verify_RejectsAPassageReportWithAChangedField(string tamperedCase)
    {
        Assert.False(JanusCardSeals.VerifyTransactionSealV2(Keys.MacMasterKey(), Uid, TamperedPassageCases[tamperedCase], PassageSeal(Passage)));
    }

    [Fact]
    public void Verify_RejectsADataSealCopiedFromAnotherCard()
    {
        // Contrat et environnement valides d'une autre carte, recopiés tels quels : la clé dépend de l'UID.
        Assert.False(JanusCardSeals.VerifyContractSeal(Keys.DataSealMasterKey(), Uid, Contract, ContractSeal(Contract, OtherUid)));
        Assert.False(JanusCardSeals.VerifyEnvironmentSeal(Keys.DataSealMasterKey(), Uid, Environment, EnvironmentSeal(Environment, OtherUid)));
        Assert.False(JanusCardSeals.VerifyTransactionSealV2(Keys.MacMasterKey(), Uid, Passage, PassageSeal(Passage, OtherUid)));
    }

    [Fact]
    public void Verify_RejectsSealsFromAnotherIssuerOrTheWrongKey()
    {
        var other = SimulationKeySet.CreateRandom();

        Assert.False(JanusCardSeals.VerifyContractSeal(other.DataSealMasterKey(), Uid, Contract, ContractSeal(Contract)));
        // La clé de sceau de transaction ne vérifie pas un sceau de données, et inversement.
        Assert.False(JanusCardSeals.VerifyContractSeal(Keys.MacMasterKey(), Uid, Contract, ContractSeal(Contract)));
        Assert.False(JanusCardSeals.VerifyTransactionSealV2(Keys.DataSealMasterKey(), Uid, Passage, PassageSeal(Passage)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0011223344556677889")]
    [InlineData("ZZZZZZZZZZZZZZZZ")]
    public void Verify_MalformedSealIsSimplyInvalid(string? seal)
    {
        Assert.False(JanusCardSeals.VerifyContractSeal(Keys.DataSealMasterKey(), Uid, Contract, seal));
        Assert.False(JanusCardSeals.VerifyEnvironmentSeal(Keys.DataSealMasterKey(), Uid, Environment, seal));
        Assert.False(JanusCardSeals.VerifyTransactionSealV2(Keys.MacMasterKey(), Uid, Passage, seal));
    }

    // ---- Forme canonique et séparation des formats ----

    [Fact]
    public void Contract_SamePerimeterInAnotherOrder_HasTheSameSeal()
    {
        var reordered = Contract with { Lines = [new SealedLine("L4", ["S7"]), new SealedLine("L1", ["S2", "S1", "S2"])] };

        Assert.Equal(ContractSeal(Contract), ContractSeal(reordered));
    }

    [Fact]
    public void Contract_RejectsAnInconsistentPerimeter()
    {
        Assert.Throws<ArgumentException>(() => ContractSeal(Contract with { WholeNetwork = true }));
        Assert.Throws<ArgumentException>(() => ContractSeal(Contract with { Lines = [] }));
        Assert.Throws<ArgumentException>(() => ContractSeal(Contract with { Lines = [new SealedLine("L1", [])] }));
        Assert.Throws<ArgumentException>(() => ContractSeal(Contract with { Lines = [new SealedLine("L1", ["S1"]), new SealedLine("L1", ["S2"])] }));
    }

    [Fact]
    public void TransactionV2_DiffersFromTheV1Format()
    {
        var key = JanusCardKeys.DeriveCardKey(Keys.MacMasterKey(), Uid);
        var v1 = JanusCardKeys.ComputeTransactionMac(key, Uid, new SealedTransaction(Passage.OccurredAt, Passage.EquipmentId, Passage.TransactionCounter, 0, 0, 0));

        Assert.NotEqual(Convert.ToHexString(v1), PassageSeal(Passage));
        Assert.Equal(0x02, JanusCardSeals.TransactionV2Tag);
        Assert.Equal(0x10, JanusCardSeals.EnvironmentTag);
        Assert.Equal(0x11, JanusCardSeals.ContractTag);
    }

    [Fact]
    public void DataSealMasterKey_IsDistinctFromTheOtherMasterKeys()
    {
        Assert.NotEqual(Keys.DataSealMasterKey(), Keys.AuthMasterKey());
        Assert.NotEqual(Keys.DataSealMasterKey(), Keys.MacMasterKey());
        Assert.Equal(Keys.DataSealMasterKey(), SimulationKeySet.Test.DataSealMasterKey());
    }

    // ---- Lot 7.2a : sceau d'une écriture au guichet (décision G13) ----

    private static readonly SealedCardWrite ContractWrite = new(
        OccurredAt: new DateTimeOffset(2027, 3, 1, 9, 15, 30, 250, TimeSpan.Zero),
        EquipmentId: "GUICHET-01",
        TransactionCounter: 4,
        SaleNumber: 2,
        ContractIndex: 0);

    private static string CardWriteSeal(SealedCardWrite write, string uid = Uid) =>
        Convert.ToHexString(JanusCardSeals.ComputeCardWriteSeal(JanusCardKeys.DeriveCardKey(Keys.MacMasterKey(), uid), uid, write));

    [Fact]
    public void CardWriteSeal_VectorsAreFrozen()
    {
        Assert.Equal("59B973A303729395", CardWriteSeal(ContractWrite));
        Assert.Equal("049B696EFFC21777", CardWriteSeal(ContractWrite with { ContractIndex = null }));
        Assert.Equal(0x03, JanusCardSeals.CardWriteTag);
    }

    public static TheoryData<string> TamperedWrites() => ["counter", "time", "counter-code", "sale", "slot", "environment"];

    [Theory]
    [MemberData(nameof(TamperedWrites))]
    public void CardWriteSeal_BindsTheSaleToTheCardCounter(string tampered)
    {
        var seal = CardWriteSeal(ContractWrite);
        var changed = tampered switch
        {
            "counter" => ContractWrite with { TransactionCounter = 5 },
            "time" => ContractWrite with { OccurredAt = ContractWrite.OccurredAt.AddMilliseconds(1) },
            "counter-code" => ContractWrite with { EquipmentId = "GUICHET-02" },
            "sale" => ContractWrite with { SaleNumber = 3 },
            "slot" => ContractWrite with { ContractIndex = 1 },
            _ => ContractWrite with { ContractIndex = null },
        };
        Assert.True(JanusCardSeals.VerifyCardWriteSeal(Keys.MacMasterKey(), Uid, ContractWrite, seal));
        Assert.False(JanusCardSeals.VerifyCardWriteSeal(Keys.MacMasterKey(), Uid, changed, seal));
        Assert.False(JanusCardSeals.VerifyCardWriteSeal(Keys.MacMasterKey(), OtherUid, ContractWrite, seal));
        Assert.False(JanusCardSeals.VerifyCardWriteSeal(Keys.DataSealMasterKey(), Uid, ContractWrite, seal));
    }
}
