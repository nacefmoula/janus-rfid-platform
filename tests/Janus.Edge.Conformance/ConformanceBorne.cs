using Janus.Domain.Subscriptions;
using Janus.Edge.Hardware;
using Janus.Edge.Processing;
using Janus.Edge.Simulated;

namespace Janus.Edge.Conformance;

/// <summary>Horloge réglable de la borne.</summary>
public sealed class ManualClock(DateTimeOffset now) : TimeProvider
{
    /// <summary>Heure courante de la borne.</summary>
    public DateTimeOffset Now { get; set; } = now;

    /// <inheritdoc />
    public override DateTimeOffset GetUtcNow() => Now;
}

/// <summary>Signal allumé, avec l'état du journal à cet instant (le signal vient toujours après le journal).</summary>
/// <param name="Signal">Signal.</param>
/// <param name="JournalAtSignal">Entrées du journal au moment du signal.</param>
public sealed record ObservedSignal(PassengerSignal Signal, IReadOnlyList<EdgeJournalEntry> JournalAtSignal);

/// <summary>
/// Une borne du kit : le lecteur et le SAM du banc, un journal en mémoire, l'historique des compteurs
/// du banc, une horloge réglable et un signal qui photographie le journal.
/// </summary>
public sealed class ConformanceBorne
{
    private readonly IConformanceTestBed _bed;
    private readonly List<ObservedSignal> _signals = [];

    internal ConformanceBorne(IConformanceTestBed bed, string equipmentId, ManualClock clock)
    {
        _bed = bed;
        EquipmentId = equipmentId;
        Clock = clock;
        CounterHistory = bed.OpenCounterHistory(equipmentId);
        Processor = new PassageProcessor(bed.Reader, bed.SecureModule, Journal, CounterHistory,
            new SnapshotSignal(this), clock, equipmentId);
    }

    /// <summary>Équipement.</summary>
    public string EquipmentId { get; }
    /// <summary>Horloge de la borne.</summary>
    public ManualClock Clock { get; }
    /// <summary>Journal local.</summary>
    public InMemoryEventJournal Journal { get; } = new();
    /// <summary>Historique des compteurs.</summary>
    public ICardCounterHistory CounterHistory { get; }
    /// <summary>Signaux allumés, dans l'ordre.</summary>
    public IReadOnlyList<ObservedSignal> Signals => _signals;
    /// <summary>Logiciel de passage.</summary>
    public PassageProcessor Processor { get; }

    /// <summary>Présente la carte, traite le passage, puis retire la carte.</summary>
    public PassageOutcome Tap(IConformanceCard card, EdgeDecisionData data, string line = "L1", string section = "S1")
    {
        _bed.Present(card);
        try
        {
            return Processor.Process(new BoardingRequest(line, section, SectionSource.Gps), data)
                ?? throw new InvalidOperationException("The reader did not detect the card.");
        }
        finally
        {
            _bed.Remove();
        }
    }

    /// <summary>
    /// Redémarre la borne : même équipement et même horloge, historique des compteurs rouvert. Le journal appartient au kit : il
    /// repart vide (la reprise du journal durable est testée par <c>Janus.Edge.Tests</c>).
    /// </summary>
    public ConformanceBorne Restart() => new(_bed, EquipmentId, Clock);

    private sealed class SnapshotSignal(ConformanceBorne borne) : IPassengerSignal
    {
        public void Show(PassengerSignal signal) =>
            borne._signals.Add(new ObservedSignal(signal, [.. borne.Journal.Entries]));
    }
}
