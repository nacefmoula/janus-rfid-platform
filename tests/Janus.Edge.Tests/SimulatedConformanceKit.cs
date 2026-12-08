using Janus.CardSecurity;
using Janus.Edge.Conformance;
using Janus.Edge.Hardware;
using Janus.Edge.Simulated;

namespace Janus.Edge.Tests;

/// <summary>Kit de conformité exécuté sur le banc simulé : carte DESFire virtuelle et SAM logiciel.</summary>
public sealed class SimulatedConformanceKit : EdgeConformanceKit
{
    /// <inheritdoc />
    protected override IConformanceTestBed CreateTestBed() => new SimulatedTestBed();

    [Fact]
    public void SimulatedBed_CounterHistoryIsLostOnRestartUntilLot6C()
    {
        Assert.False(Bed.OpenCounterHistory("BUS-001").SurvivesRestart);
    }
}

/// <summary>Banc simulé : lecteur et SAM logiciels, injections par les inspecteurs de la carte virtuelle.</summary>
internal sealed class SimulatedTestBed : IConformanceTestBed
{
    private readonly SimulatedCardReader _reader = new();
    private readonly SoftwareSam _sam = new(SimulationKeySet.Test);

    public ICardReader Reader => _reader;
    public ISecureModule SecureModule => _sam;

    public IConformanceCard Issue(ConformanceCardSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        return new SimulatedCard(VirtualCardIssuer.Issue(SimulationKeySet.Test, new VirtualCardPersonalization
        {
            Uid = spec.Uid,
            ProfileCode = spec.ProfileCode,
            CardExpiresAt = spec.CardExpiresAt,
            WalletMillimes = spec.WalletMillimes,
            Contracts = spec.Contracts,
        }));
    }

    public void Present(IConformanceCard card) => _reader.Present(Virtual(card));

    public void Remove() => _reader.RemoveCard();

    public ConformanceCardState Inspect(IConformanceCard card)
    {
        var virtualCard = Virtual(card);
        return new ConformanceCardState(virtualCard.WalletMillimes, virtualCard.TransactionCounter,
            virtualCard.LastAppliedActionNumber, virtualCard.RecentPassages.Count);
    }

    public void TearDuringNextWrite(IConformanceCard card) => Virtual(card).TearOnNextCommit = true;

    public IConformanceCard ForgeCloneWithoutKeys(IConformanceCard card) => new SimulatedCard(VirtualCardIssuer.ForgeClone(Virtual(card)));

    public IConformanceCard CaptureState(IConformanceCard card) => new SimulatedCard(VirtualCardIssuer.CaptureState(Virtual(card)));

    public void SetSecureModuleAvailable(bool available) => _sam.IsAvailable = available;

    public ICardCounterHistory OpenCounterHistory(string equipmentId) => new InMemoryCardCounterHistory();

    private static VirtualDesfireCard Virtual(IConformanceCard card) =>
        card is SimulatedCard simulated ? simulated.Card : throw new ArgumentException("Not a card of the simulated bed.", nameof(card));

    private sealed record SimulatedCard(VirtualDesfireCard Card) : IConformanceCard
    {
        public string Uid => Card.Uid;
    }
}
