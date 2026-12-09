using Janus.CardSecurity;
using Janus.Domain.Offline;
using Janus.Domain.Subscriptions;
using Janus.Edge.Hardware;
using Janus.Edge.Simulated;
using static Janus.Edge.Tests.EdgeTestRig;

namespace Janus.Edge.Tests;

/// <summary>Carte DESFire virtuelle sans porte-monnaie et SAM logiciel (ADR-009 §6, ADR-010 §5).</summary>
public class VirtualCardAndSamTests
{
    private static readonly TransactionContext Context = new(T0, "BUS-001", 0, Sale, "L1", "S1");

    private static SubscriptionPassageRecord Record(int minutes = 0, string line = "L1") => new(T0.AddMinutes(minutes), line, "S1", 0);

    private static ICardSession AuthenticatedSession(VirtualDesfireCard card, SoftwareSam? sam = null)
    {
        var reader = new SimulatedCardReader();
        reader.Present(card);
        var session = reader.DetectCard()!;
        Assert.Equal(CardAuthenticationStatus.Authenticated, (sam ?? new SoftwareSam(SimulationKeySet.Test)).Authenticate(session));
        return session;
    }

    [Fact]
    public void Reader_WithoutCard_DetectsNothing()
    {
        Assert.Null(new SimulatedCardReader().DetectCard());
    }

    [Fact]
    public void Card_RefusesReadsAndWritesBeforeAuthentication()
    {
        var reader = new SimulatedCardReader();
        reader.Present(IssueCard());
        var session = reader.DetectCard()!;

        Assert.Throws<CardOperationException>(() => session.Read());
        Assert.Throws<CardOperationException>(() => session.StagePassage(Record()));
        Assert.Throws<CardOperationException>(() => session.Commit(Context));
    }

    [Fact]
    public void Issuance_SealsTheDataAndLeavesTheCounterAtZero_TheFirstPassageWritesCounterOne()
    {
        var profile = new CardProfile("STUDENT", new DateOnly(2027, 6, 30));
        var card = IssueCard(contracts: [Contract(index: 3), Contract(index: 1)], profile: profile);
        var sam = new SoftwareSam(SimulationKeySet.Test);

        var readout = AuthenticatedSession(card, sam).Read();

        Assert.Equal(0, readout.TransactionCounter);
        Assert.Equal(SimulationKeySet.Test.KeyVersion, readout.KeyVersion);
        Assert.Equal(profile, readout.Environment.Profile);
        Assert.Equal(new DateOnly(2030, 12, 31), readout.Environment.CardLastServiceDay);
        Assert.Equal([1, 3], readout.Contracts.Select(c => c.Contract.Index));
        Assert.All(readout.Contracts, c => Assert.Matches("^[0-9A-F]{16}$", c.Seal));
        Assert.Empty(readout.RecentPassages);
        Assert.True(sam.VerifyCardData(Uid, readout));

        var rig = new EdgeTestRig();
        var outcome = rig.Tap(card);

        Assert.True(outcome.Decision.IsAccepted);
        Assert.Equal(0, Assert.Single(rig.Journal.Entries).CardTransactionCounter);
        Assert.Equal(1, outcome.Proof!.TransactionCounter);
        Assert.Equal(1, card.TransactionCounter);
    }

    [Fact]
    public void Card_CommitIsAtomicIncrementsCounterAndSealsTheTransactionV2()
    {
        var card = IssueCard();
        var session = AuthenticatedSession(card);
        session.StagePassage(Record());

        var proof = session.Commit(Context);

        Assert.Equal(1, card.TransactionCounter);
        Assert.Single(card.RecentPassages);
        Assert.Equal(new CardTransactionProof(1, proof.TransactionMac, 1), proof);
        Assert.Matches("^[0-9A-F]{16}$", proof.TransactionMac);
        Assert.True(new SoftwareSam(SimulationKeySet.Test).VerifyTransactionSeal(Uid, Context, proof));
        Assert.True(JanusCardSeals.VerifyTransactionSealV2(SimulationKeySet.Test.MacMasterKey(), Uid, Context.ToSealed(1), proof.TransactionMac));
    }

    [Fact]
    public void Sam_RejectsATamperedProofOrContext()
    {
        var session = AuthenticatedSession(IssueCard());
        session.StagePassage(Record());
        var proof = session.Commit(Context);
        var sam = new SoftwareSam(SimulationKeySet.Test);

        Assert.False(sam.VerifyTransactionSeal(Uid, Context, proof with { TransactionCounter = 7 }));
        Assert.False(sam.VerifyTransactionSeal(Uid, Context with { EquipmentId = "BUS-999" }, proof));
        Assert.False(sam.VerifyTransactionSeal(Uid, Context with { ContractIndex = 1 }, proof));
        Assert.False(sam.VerifyTransactionSeal(Uid, Context with { SectionId = "S2" }, proof));
        Assert.False(sam.VerifyTransactionSeal(Uid, Context, proof with { KeyVersion = 2 }));
        Assert.False(sam.VerifyTransactionSeal(Uid, Context, proof with { TransactionMac = "ZZZZZZZZZZZZZZZZ" }));
        Assert.False(new SoftwareSam(SimulationKeySet.CreateRandom()).VerifyTransactionSeal(Uid, Context, proof));
    }

    [Fact]
    public void Card_TornCommitWritesNothing()
    {
        var card = IssueCard();
        var session = AuthenticatedSession(card);
        card.TearOnNextCommit = true;
        session.StagePassage(Record());

        Assert.Throws<CardRemovedException>(() => session.Commit(Context));

        Assert.Equal(0, card.TransactionCounter);
        Assert.Empty(card.RecentPassages);
        Assert.False(card.TearOnNextCommit);
    }

    [Fact]
    public void Card_PassageFileIsCyclicAndKeepsTheLastThree()
    {
        var card = IssueCard();
        var session = AuthenticatedSession(card);
        for (var i = 0; i < 5; i++)
        {
            session.StagePassage(Record(i, $"L{i}"));
            session.Commit(Context);
        }

        Assert.Equal(["L2", "L3", "L4"], card.RecentPassages.Select(p => p.LineId));
        Assert.Equal(CardLayout.PassageRecordCapacity, card.RecentPassages.Count);
    }

    [Fact]
    public void Sam_DataSeals_DetectAModifiedContractOrProfileOrATransplantedContract()
    {
        var sam = new SoftwareSam(SimulationKeySet.Test);
        var extended = IssueCard();
        VirtualCardIssuer.TamperContract(extended, Contract(last: new DateOnly(2027, 12, 31)));
        var promoted = IssueCard();
        VirtualCardIssuer.TamperProfile(promoted, new CardProfile("FREE", new DateOnly(2027, 12, 31)));
        var receiver = IssueCard(contracts: []);
        VirtualCardIssuer.TransplantContract(IssueCard(uid: "04B1B2C3D4E5F7"), receiver, 0);

        Assert.False(sam.VerifyCardData(Uid, AuthenticatedSession(extended, sam).Read()));
        Assert.False(sam.VerifyCardData(Uid, AuthenticatedSession(promoted, sam).Read()));
        Assert.False(sam.VerifyCardData(Uid, AuthenticatedSession(receiver, sam).Read()));
        // Les sceaux de données de la carte d'origine restent valides.
        Assert.True(sam.VerifyCardData(Uid, AuthenticatedSession(IssueCard(), sam).Read()));
    }

    [Fact]
    public void Sam_DataSealsOfAnotherIssuerAreRejected()
    {
        var foreign = SimulationKeySet.CreateRandom();
        var card = VirtualCardIssuer.Issue(foreign, new VirtualCardPersonalization
        {
            Uid = Uid,
            CardLastServiceDay = new DateOnly(2030, 12, 31),
            Profile = new CardProfile("CIVIL", null),
            Contracts = [Contract()],
        });

        var foreignSam = new SoftwareSam(foreign);
        Assert.True(foreignSam.VerifyCardData(Uid, AuthenticatedSession(card, foreignSam).Read()));
        Assert.False(new SoftwareSam(SimulationKeySet.Test).VerifyCardData(Uid, AuthenticatedSession(card, foreignSam).Read()));
    }

    [Fact]
    public void Sam_RejectsAClonedCardWithTheSameUidAndContent()
    {
        var clone = VirtualCardIssuer.ForgeClone(IssueCard());
        var reader = new SimulatedCardReader();
        reader.Present(clone);

        Assert.Equal(Uid, clone.Uid);
        Assert.Equal(CardAuthenticationStatus.Failed, new SoftwareSam(SimulationKeySet.Test).Authenticate(reader.DetectCard()!));
    }

    [Fact]
    public void CapturedState_IsAuthenticForTheSamAndIndependentOfTheOriginal()
    {
        var card = IssueCard();
        var earlierState = VirtualCardIssuer.CaptureState(card);
        var sam = new SoftwareSam(SimulationKeySet.Test);
        var session = AuthenticatedSession(card, sam);
        session.StagePassage(Record());
        session.Commit(Context);

        var restored = AuthenticatedSession(earlierState, sam).Read();

        Assert.True(sam.VerifyCardData(Uid, restored));
        Assert.Equal(0, restored.TransactionCounter);
        Assert.Empty(earlierState.RecentPassages);
        Assert.Equal(1, card.TransactionCounter);
    }

    [Fact]
    public void InMemoryCounterHistory_NormalizesTheUidNeverGoesBackAndDoesNotSurviveARestart()
    {
        var history = new InMemoryCardCounterHistory();

        Assert.Null(history.LastKnown(Uid));
        history.Record(" 04a1b2c3d4e5f6 ", 3);
        history.Record(Uid, 1);

        Assert.Equal(3, history.LastKnown(Uid));
        Assert.False(history.SurvivesRestart);
    }

    [Fact]
    public void Sam_OfAnotherIssuerRejectsTheCard()
    {
        var reader = new SimulatedCardReader();
        reader.Present(IssueCard());

        Assert.Equal(CardAuthenticationStatus.Failed, new SoftwareSam(SimulationKeySet.CreateRandom()).Authenticate(reader.DetectCard()!));
    }

    [Fact]
    public void Sam_Unavailable()
    {
        var reader = new SimulatedCardReader();
        reader.Present(IssueCard());

        Assert.Equal(CardAuthenticationStatus.SecureModuleUnavailable,
            new SoftwareSam(SimulationKeySet.Test) { IsAvailable = false }.Authenticate(reader.DetectCard()!));
    }

    [Fact]
    public void Issuer_RejectsNonHexadecimalUidAndDuplicateOrTooManyContracts()
    {
        Assert.Throws<ArgumentException>(() => IssueCard(uid: "NOT-HEX"));
        Assert.Throws<ArgumentException>(() => IssueCard(contracts: [Contract(index: 1), Contract(index: 1)]));
        Assert.Throws<ArgumentException>(() => IssueCard(contracts: [Contract(0), Contract(1), Contract(2), Contract(3), Contract(3)]));
    }

    [Fact]
    public void TestKeySet_IsReproducibleAndKeysAreDistinct()
    {
        Assert.Equal(SimulationKeySet.Test.AuthMasterKey(), SimulationKeySet.Test.AuthMasterKey());
        Assert.NotEqual(SimulationKeySet.Test.AuthMasterKey(), SimulationKeySet.Test.MacMasterKey());
        Assert.NotEqual(SimulationKeySet.Test.MacMasterKey(), SimulationKeySet.Test.DataSealMasterKey());
        Assert.NotEqual(SimulationKeySet.Test.AuthMasterKey(), SimulationKeySet.CreateRandom().AuthMasterKey());
    }
}
