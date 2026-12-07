using Janus.Domain.Offline;
using Janus.Edge.Hardware;
using Janus.Edge.Processing;
using Janus.Edge.Simulated;

namespace Janus.Edge.Tests;

/// <summary>Horloge fixe et réglable pour les tests.</summary>
internal sealed class ManualTimeProvider(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;
    public override DateTimeOffset GetUtcNow() => Now;
}

/// <summary>Une borne simulée complète : lecteur, SAM logiciel, journal en mémoire, signal enregistré.</summary>
internal sealed class EdgeTestRig
{
    public static readonly DateTimeOffset T0 = new(2026, 12, 7, 8, 0, 0, TimeSpan.Zero);
    public const string Uid = "04A1B2C3D4E5F6";
    public const int Fare = 1500;

    public static readonly FareGrid Grid = new("2026-12-v1",
    [
        new FareGridEntry("Z1", "URBAN", "STANDARD", Fare),
        new FareGridEntry("Z1", "URBAN", "STUDENT", 700),
    ]);

    public EdgeTestRig(string equipmentId = "BUS-001", ManualTimeProvider? clock = null)
    {
        Clock = clock ?? new ManualTimeProvider(T0);
        Processor = new PassageProcessor(Reader, Sam, Journal, Signal, Clock, equipmentId);
    }

    public ManualTimeProvider Clock { get; }
    public SimulatedCardReader Reader { get; } = new();
    public SoftwareSam Sam { get; } = new(SimulationKeySet.Test);
    public InMemoryEventJournal Journal { get; } = new();
    public RecordingPassengerSignal Signal { get; } = new();
    public PassageProcessor Processor { get; }

    public static VirtualDesfireCard IssueCard(int wallet = 10_000, string profile = "STANDARD", IReadOnlyList<CardContract>? contracts = null) =>
        VirtualCardIssuer.Issue(SimulationKeySet.Test, new VirtualCardPersonalization
        {
            Uid = Uid,
            ProfileCode = profile,
            CardExpiresAt = T0.AddYears(1),
            WalletMillimes = wallet,
            Contracts = contracts ?? [],
        });

    public static EdgeDecisionData Data(params PendingRechargeAction[] actions) =>
        new(new EdgeLists(7, T0.AddHours(-1), [], [], actions), Grid, OfflineRuleSettings.Default);

    public static BoardingRequest Boarding(string line = "L1") => new(line, "URBAN", "Z1", ZoneSource.Gps);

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
