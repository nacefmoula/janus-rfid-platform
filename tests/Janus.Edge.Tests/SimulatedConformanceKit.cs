using Janus.CardSecurity;
using Janus.Domain.Offline;
using Janus.Domain.Subscriptions;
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
            CardLastServiceDay = spec.CardLastServiceDay,
            Profile = spec.Profile,
            Contracts = spec.Contracts,
        }));
    }

    public void Present(IConformanceCard card) => _reader.Present(Virtual(card));

    public void Remove() => _reader.RemoveCard();

    public ConformanceCardState Inspect(IConformanceCard card)
    {
        var virtualCard = Virtual(card);
        return new ConformanceCardState(virtualCard.TransactionCounter, virtualCard.RecentPassages.Count);
    }

    public void TearDuringNextWrite(IConformanceCard card) => Virtual(card).TearOnNextCommit = true;

    public IConformanceCard ForgeCloneWithoutKeys(IConformanceCard card) => new SimulatedCard(VirtualCardIssuer.ForgeClone(Virtual(card)));

    public IConformanceCard CaptureState(IConformanceCard card) => new SimulatedCard(VirtualCardIssuer.CaptureState(Virtual(card)));

    public void TamperContract(IConformanceCard card, SubscriptionContract forged) => VirtualCardIssuer.TamperContract(Virtual(card), forged);

    public void TamperProfile(IConformanceCard card, CardProfile forged) => VirtualCardIssuer.TamperProfile(Virtual(card), forged);

    public void TransplantContract(IConformanceCard donor, IConformanceCard receiver, int index) =>
        VirtualCardIssuer.TransplantContract(Virtual(donor), Virtual(receiver), index);

    public CardTransactionProof WriteContractAtCounter(IConformanceCard card, SubscriptionContract contract, DateTimeOffset soldAt)
    {
        ArgumentNullException.ThrowIfNull(contract);
        using var counterSam = SoftwareCounterSam.CreateWithNewJournalKey(SimulationKeySet.Test);
        var counterReader = new SimulatedCardReader();
        counterReader.Present(Virtual(card));
        var session = counterReader.DetectCard()!;
        if (counterSam.Authenticate(session) != CardAuthenticationStatus.Authenticated)
            throw new InvalidOperationException("The counter could not authenticate the card.");
        session.StageContract(new CardContractFile(contract, counterSam.SealContract(session.Uid, contract)));
        return session.CommitCardWrite(new CardWriteContext(soldAt, contract.Sale.EquipmentId, contract.Sale.SaleNumber, contract.Index));
    }

    public void SetSecureModuleAvailable(bool available) => _sam.IsAvailable = available;

    public ICardCounterHistory OpenCounterHistory(string equipmentId) => new InMemoryCardCounterHistory();

    private static VirtualDesfireCard Virtual(IConformanceCard card) =>
        card is SimulatedCard simulated ? simulated.Card : throw new ArgumentException("Not a card of the simulated bed.", nameof(card));

    private sealed record SimulatedCard(VirtualDesfireCard Card) : IConformanceCard
    {
        public string Uid => Card.Uid;
    }
}
