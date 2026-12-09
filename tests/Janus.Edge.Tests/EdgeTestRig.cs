using Janus.CardSecurity;
using Janus.Domain.Subscriptions;
using Janus.Edge.Conformance;
using Janus.Edge.Hardware;
using Janus.Edge.Processing;
using Janus.Edge.Simulated;

namespace Janus.Edge.Tests;

/// <summary>Une borne simulée complète : lecteur, SAM logiciel, journal en mémoire, signal enregistré.</summary>
internal sealed class EdgeTestRig
{
    /// <summary>Lundi 7 décembre 2026, 9 h à Tunis.</summary>
    public static readonly DateTimeOffset T0 = new(2026, 12, 7, 8, 0, 0, TimeSpan.Zero);
    public const string Uid = "04A1B2C3D4E5F6";
    public static readonly SaleReference Sale = new("GUICHET-01", 41);

    public EdgeTestRig(string equipmentId = "BUS-001", ManualClock? clock = null)
    {
        Clock = clock ?? new ManualClock(T0);
        Processor = new PassageProcessor(Reader, Sam, Journal, CounterHistory, Signal, Clock, equipmentId);
    }

    public ManualClock Clock { get; }
    public SimulatedCardReader Reader { get; } = new();
    public SoftwareSam Sam { get; } = new(SimulationKeySet.Test);
    public InMemoryEventJournal Journal { get; } = new();
    public InMemoryCardCounterHistory CounterHistory { get; } = new();
    public RecordingPassengerSignal Signal { get; } = new();
    public PassageProcessor Processor { get; }

    /// <summary>Abonnement réseau de décembre 2026, tous les jours.</summary>
    public static SubscriptionContract Contract(int index = 0, DateOnly? last = null) =>
        new(index, "MONTH-NETWORK", new DateOnly(2026, 12, 1), last ?? new DateOnly(2026, 12, 30), SubscriptionPerimeter.Network, SubscriptionVariant.AllDays, Sale);

    public static VirtualDesfireCard IssueCard(IReadOnlyList<SubscriptionContract>? contracts = null, CardProfile? profile = null, string uid = Uid) =>
        VirtualCardIssuer.Issue(SimulationKeySet.Test, new VirtualCardPersonalization
        {
            Uid = uid,
            CardLastServiceDay = new DateOnly(2030, 12, 31),
            Profile = profile ?? new CardProfile("CIVIL", null),
            Contracts = contracts ?? [Contract()],
        });

    public static EdgeDecisionData Data() =>
        new(new SubscriptionLists(7, T0.AddHours(-1), [], [], HolidayCalendar.Empty), SubscriptionRuleSettings.Default());

    public static BoardingRequest Boarding(string line = "L1", string section = "S1") => new(line, section, SectionSource.Gps);

    public PassageOutcome Tap(VirtualDesfireCard card, EdgeDecisionData? data = null, string line = "L1")
    {
        Reader.Present(card);
        try
        {
            return Processor.Process(Boarding(line), data ?? Data()) ?? throw new InvalidOperationException("No card detected.");
        }
        finally
        {
            Reader.RemoveCard();
        }
    }
}
