using Janus.CardSecurity;
using Janus.Domain.Offline;
using Janus.Domain.Subscriptions;
using Janus.Edge.Conformance;
using Janus.Edge.Hardware;
using Janus.Edge.Simulated;
using Janus.Edge.Storage;

namespace Janus.Edge.Tests;

/// <summary>Kit de conformité exécuté sur le banc simulé : carte DESFire virtuelle et SAM logiciel.</summary>
public sealed class SimulatedConformanceKit : EdgeConformanceKit
{
    /// <inheritdoc />
    protected override IConformanceTestBed CreateTestBed() => new SimulatedTestBed();

    [Fact]
    public void TheInMemoryHistory_IsLostOnRestart()
    {
        Assert.False(Bed.OpenCounterHistory("BUS-001").SurvivesRestart);
    }
}

/// <summary>
/// Le même kit avec l'historique durable des compteurs (lot 6C) : K14 exige alors le refus d'une carte remise à un état antérieur
/// après un redémarrage.
/// </summary>
public sealed class DurableConformanceKit : EdgeConformanceKit, IDisposable
{
    private readonly Dictionary<string, (EdgeDisk Disk, SqliteEdgeStore Store)> _bornes = [];

    /// <inheritdoc />
    protected override IConformanceTestBed CreateTestBed() => new SimulatedTestBed(Reopen);

    [Fact]
    public void TheDurableHistory_SurvivesARestart()
    {
        Assert.True(Bed.OpenCounterHistory("BUS-001").SurvivesRestart);
    }

    // Même disque pour la même borne : la rouvrir, c'est la redémarrer.
    private SqliteCardCounterHistory Reopen(string equipmentId)
    {
        if (_bornes.TryGetValue(equipmentId, out var before))
            before.Store.Dispose();
        var disk = before.Disk ?? new EdgeDisk();
        var store = disk.Open(equipmentId);
        _bornes[equipmentId] = (disk, store);
        return store.CounterHistory;
    }

    public void Dispose()
    {
        foreach (var (disk, store) in _bornes.Values)
        {
            store.Dispose();
            disk.Dispose();
        }
    }
}

/// <summary>Banc simulé : lecteur et SAM logiciels, injections par les inspecteurs de la carte virtuelle.</summary>
/// <param name="openHistory">Ouvre l'historique des compteurs d'une borne ; en mémoire par défaut.</param>
internal sealed class SimulatedTestBed(Func<string, ICardCounterHistory>? openHistory = null) : IConformanceTestBed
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

    public ICardCounterHistory OpenCounterHistory(string equipmentId) => openHistory?.Invoke(equipmentId) ?? new InMemoryCardCounterHistory();

    private static VirtualDesfireCard Virtual(IConformanceCard card) =>
        card is SimulatedCard simulated ? simulated.Card : throw new ArgumentException("Not a card of the simulated bed.", nameof(card));

    private sealed record SimulatedCard(VirtualDesfireCard Card) : IConformanceCard
    {
        public string Uid => Card.Uid;
    }
}
