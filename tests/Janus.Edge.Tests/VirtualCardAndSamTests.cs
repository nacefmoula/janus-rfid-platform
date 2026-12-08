using Janus.CardSecurity;
using Janus.Domain.Offline;
using Janus.Edge.Hardware;
using Janus.Edge.Simulated;
using static Janus.Edge.Tests.EdgeTestRig;

namespace Janus.Edge.Tests;

/// <summary>Carte DESFire virtuelle et SAM logiciel (ADR-009 §6).</summary>
public class VirtualCardAndSamTests
{
    private static readonly TransactionContext Context = new(T0, "BUS-001");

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
        Assert.Throws<CardOperationException>(() => session.StageDebit(100));
    }

    [Fact]
    public void Card_ReadReturnsItsImageAndCounter()
    {
        var readout = AuthenticatedSession(IssueCard(wallet: 4_200, profile: "STUDENT")).Read();

        Assert.Equal(Uid, readout.Image.CardUid);
        Assert.Equal("STUDENT", readout.Image.ProfileCode);
        Assert.Equal(4_200, readout.Image.WalletMillimes);
        Assert.Equal(0, readout.TransactionCounter);
        Assert.Equal(SimulationKeySet.Test.KeyVersion, readout.KeyVersion);
    }

    [Fact]
    public void Card_CommitIsAtomicIncrementsCounterAndSealsTheTransaction()
    {
        var card = IssueCard(wallet: 1_000);
        var session = AuthenticatedSession(card);
        session.StageCredit(2_000);
        session.StageDebit(Fare);
        session.StagePassage(new CardPassageRecord(T0, "L1", PassageUsage.Wallet));
        session.StageLastAppliedAction(1);

        var proof = session.Commit(Context);

        Assert.Equal(1_500, card.WalletMillimes);
        Assert.Equal(1, card.LastAppliedActionNumber);
        Assert.Equal(1, card.TransactionCounter);
        Assert.Single(card.RecentPassages);
        Assert.Equal(new CardTransactionProof(1, proof.TransactionMac, 1, 1_000, 1_500, 1), proof);
        Assert.Matches("^[0-9A-F]{16}$", proof.TransactionMac);
        Assert.True(new SoftwareSam(SimulationKeySet.Test).VerifyTransactionMac(Uid, Context, proof));
    }

    [Fact]
    public void Sam_RejectsATamperedProofOrContext()
    {
        var session = AuthenticatedSession(IssueCard());
        session.StageDebit(Fare);
        var proof = session.Commit(Context);
        var sam = new SoftwareSam(SimulationKeySet.Test);

        Assert.False(sam.VerifyTransactionMac(Uid, Context, proof with { WalletAfterMillimes = proof.WalletAfterMillimes + 1 }));
        Assert.False(sam.VerifyTransactionMac(Uid, Context, proof with { TransactionCounter = 7 }));
        Assert.False(sam.VerifyTransactionMac(Uid, Context with { EquipmentId = "BUS-999" }, proof));
        Assert.False(sam.VerifyTransactionMac(Uid, Context, proof with { KeyVersion = 2 }));
        Assert.False(sam.VerifyTransactionMac(Uid, Context, proof with { TransactionMac = "ZZZZZZZZZZZZZZZZ" }));
        Assert.False(new SoftwareSam(SimulationKeySet.CreateRandom()).VerifyTransactionMac(Uid, Context, proof));
    }

    [Fact]
    public void Card_TornCommitWritesNothing()
    {
        var card = IssueCard(wallet: 5_000);
        var session = AuthenticatedSession(card);
        card.TearOnNextCommit = true;
        session.StageDebit(Fare);
        session.StagePassage(new CardPassageRecord(T0, "L1", PassageUsage.Wallet));

        Assert.Throws<CardRemovedException>(() => session.Commit(Context));

        Assert.Equal(5_000, card.WalletMillimes);
        Assert.Equal(0, card.TransactionCounter);
        Assert.Empty(card.RecentPassages);
        Assert.False(card.TearOnNextCommit);
    }

    [Fact]
    public void Card_ValueFileIsNeverNegativeNorAboveItsLimit()
    {
        var card = IssueCard(wallet: 1_000);
        var session = AuthenticatedSession(card);

        session.StageDebit(1_001);
        Assert.Throws<CardOperationException>(() => session.Commit(Context));

        session.StageCredit(OfflineRuleSettings.DefaultWalletCapMillimes);
        Assert.Throws<CardOperationException>(() => session.Commit(Context));

        Assert.Equal(1_000, card.WalletMillimes);
        Assert.Equal(0, card.TransactionCounter);
    }

    [Fact]
    public void Card_LastAppliedActionNumberOnlyIncreases()
    {
        var card = IssueCard();
        var session = AuthenticatedSession(card);
        session.StageCredit(100);
        session.StageLastAppliedAction(3);
        session.Commit(Context);

        session.StageCredit(100);
        session.StageLastAppliedAction(3);

        Assert.Throws<CardOperationException>(() => session.Commit(Context));
        Assert.Equal(3, card.LastAppliedActionNumber);
    }

    [Fact]
    public void Card_PassageFileIsCyclicAndKeepsTheLastThree()
    {
        var card = IssueCard();
        var session = AuthenticatedSession(card);
        for (var i = 0; i < 5; i++)
        {
            session.StagePassage(new CardPassageRecord(T0.AddMinutes(i), $"L{i}", PassageUsage.Contract));
            session.Commit(Context);
        }

        Assert.Equal(["L2", "L3", "L4"], card.RecentPassages.Select(p => p.LineId));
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
        var card = IssueCard(wallet: 10_000);
        var earlierState = VirtualCardIssuer.CaptureState(card);
        var reader = new SimulatedCardReader();
        reader.Present(card);
        var session = reader.DetectCard()!;
        var sam = new SoftwareSam(SimulationKeySet.Test);
        Assert.Equal(CardAuthenticationStatus.Authenticated, sam.Authenticate(session));
        session.StageDebit(1_000);
        session.Commit(Context);

        reader.Present(earlierState);

        Assert.Equal(CardAuthenticationStatus.Authenticated, sam.Authenticate(reader.DetectCard()!));
        Assert.Equal(10_000, earlierState.WalletMillimes);
        Assert.Equal(0, earlierState.TransactionCounter);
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
    public void Issuer_RejectsNonHexadecimalUid()
    {
        Assert.Throws<ArgumentException>(() => VirtualCardIssuer.Issue(SimulationKeySet.Test,
            new VirtualCardPersonalization { Uid = "NOT-HEX", CardExpiresAt = T0 }));
    }

    [Fact]
    public void TestKeySet_IsReproducibleAndKeysAreDistinct()
    {
        Assert.Equal(SimulationKeySet.Test.AuthMasterKey(), SimulationKeySet.Test.AuthMasterKey());
        Assert.NotEqual(SimulationKeySet.Test.AuthMasterKey(), SimulationKeySet.Test.MacMasterKey());
        Assert.NotEqual(SimulationKeySet.Test.AuthMasterKey(), SimulationKeySet.CreateRandom().AuthMasterKey());
    }
}
