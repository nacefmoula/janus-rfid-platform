using System.Security.Cryptography;
using Janus.CardSecurity;
using Janus.Domain.EdgeSync;
using Janus.Domain.Subscriptions;
using Janus.Edge.Hardware;
using Janus.Edge.Processing;
using Janus.Edge.Simulated;

namespace Janus.Api.Tests;

/// <summary>
/// Borne simulée complète (lot 6.0b ; abonnements au lot 7.0b) dont le code d'équipement est celui d'une borne
/// enrôlée : les passages remontés à la plateforme sont exactement ceux que la borne journalise, sceau compris.
/// </summary>
internal sealed class EdgeBench
{
    /// <summary>Vente des abonnements du banc.</summary>
    public static readonly SaleReference Sale = new("GUICHET-01", 41);

    public EdgeBench(string terminalCode, DateTimeOffset now)
    {
        Clock = new SimulatedTimeProvider(now);
        Processor = new PassageProcessor(Reader, Sam, Journal, CounterHistory, Signal, Clock, terminalCode);
    }

    public SimulatedTimeProvider Clock { get; }
    public SimulatedCardReader Reader { get; } = new();
    public SoftwareSam Sam { get; } = new(SimulationKeySet.Test);
    public InMemoryEventJournal Journal { get; } = new();
    public InMemoryCardCounterHistory CounterHistory { get; } = new();
    public RecordingPassengerSignal Signal { get; } = new();
    public PassageProcessor Processor { get; }

    /// <summary>UID DESFire de 7 octets, aléatoire.</summary>
    public static string NewUid() => "04" + RandomNumberGenerator.GetHexString(12);

    /// <summary>Journée de service d'un instant (Africa/Tunis, fin à 3 h).</summary>
    public static DateOnly ServiceDayOf(DateTimeOffset instant) => ServiceDayClock.Default().ServiceDayOf(instant);

    /// <summary>Abonnement réseau, tous les jours, d'un mois avant à deux mois après l'heure du banc.</summary>
    public SubscriptionContract NetworkContract(int index = 0)
    {
        var today = ServiceDayOf(Clock.GetUtcNow());
        return new SubscriptionContract(index, "MONTH-NETWORK", today.AddDays(-30), today.AddDays(60),
            SubscriptionPerimeter.Network, SubscriptionVariant.AllDays, Sale);
    }

    /// <summary>Émet une carte (profil civil, un abonnement réseau par défaut) : son compteur reste à 0.</summary>
    public VirtualDesfireCard Issue(string uid, IReadOnlyList<SubscriptionContract>? contracts = null, CardProfile? profile = null) =>
        VirtualCardIssuer.Issue(SimulationKeySet.Test, new VirtualCardPersonalization
        {
            Uid = uid,
            CardLastServiceDay = ServiceDayOf(Clock.GetUtcNow()).AddYears(4),
            Profile = profile ?? new CardProfile("CIVIL", null),
            Contracts = contracts ?? [NetworkContract()],
        });

    /// <summary>Présente la carte, puis avance l'horloge de 2 min (hors anti-retour). Retourne l'événement journalisé.</summary>
    public EdgeJournalEntry Tap(VirtualDesfireCard card, string line = "L1", string section = "S1", SectionSource source = SectionSource.Gps)
    {
        Reader.Present(card);
        try
        {
            var data = new EdgeDecisionData(
                new SubscriptionLists(7, Clock.GetUtcNow().AddHours(-1), [], [], HolidayCalendar.Empty), SubscriptionRuleSettings.Default());
            _ = Processor.Process(new BoardingRequest(line, section, source), data)
                ?? throw new InvalidOperationException("No card detected.");
        }
        finally
        {
            Reader.RemoveCard();
            Clock.Advance(TimeSpan.FromMinutes(2));
        }
        return Journal.Entries[^1];
    }

    /// <summary>Événement du contrat de montée v2 (ADR-010 §7.1), tel que la borne l'enverra au lot 6C.</summary>
    public static Dictionary<string, object?> ToEvent(EdgeJournalEntry e) => new()
    {
        ["eventId"] = e.EventId,
        ["cardUid"] = e.CardUid,
        ["occurredAt"] = e.OccurredAt,
        ["eventType"] = EdgeContractCodes.EventType,
        ["decisionSource"] = EdgeContractCodes.DecisionSourceCard,
        ["sequence"] = e.Sequence,
        ["kind"] = e.EventType == EdgeJournalEventType.CardWriteAborted ? "CARD_WRITE_ABORTED" : "VALIDATION",
        ["status"] = e.Status switch
        {
            EdgeJournalStatus.Confirmed => "CONFIRMED",
            EdgeJournalStatus.Aborted => "ABORTED",
            EdgeJournalStatus.InProgress => EdgeContractCodes.StatusInProgress,
            _ => "FINAL",
        },
        ["decision"] = EdgeContractCodes.Format(e.Decision),
        ["reason"] = e.Reason,
        ["usage"] = EdgeContractCodes.Format(e.Usage),
        ["contractIndex"] = e.ContractIndex,
        ["contractSaleEquipmentId"] = e.ContractSale?.EquipmentId,
        ["contractSaleNumber"] = e.ContractSale?.SaleNumber,
        ["serviceDay"] = EdgeContractCodes.Format(e.ServiceDay),
        ["cardCounterRead"] = e.CardTransactionCounter,
        ["lastKnownCardCounter"] = e.LastKnownCardCounter,
        ["cardTransactionCounter"] = e.Proof?.TransactionCounter,
        ["cardTransactionMac"] = e.Proof?.TransactionMac,
        ["keyVersion"] = e.Proof?.KeyVersion,
        ["markers"] = EdgeContractCodes.Format(e.Markers),
        ["listVersion"] = e.ListVersion,
        ["lineId"] = e.LineId,
        ["sectionId"] = e.SectionId,
        ["sectionSource"] = EdgeContractCodes.Format(e.SectionSource),
        ["abortReason"] = e.AbortReason,
    };

    /// <summary>Refus définitif synthétique (aucune écriture carte, donc aucun sceau) : sert aux tests de volume.</summary>
    public static Dictionary<string, object?> SyntheticRefusal(long sequence, DateTimeOffset occurredAt) => new()
    {
        ["eventId"] = Guid.NewGuid(),
        ["cardUid"] = NewUid(),
        ["occurredAt"] = occurredAt,
        ["eventType"] = EdgeContractCodes.EventType,
        ["decisionSource"] = EdgeContractCodes.DecisionSourceCard,
        ["sequence"] = sequence,
        ["kind"] = "VALIDATION",
        ["status"] = "FINAL",
        ["decision"] = "REJECTED",
        ["reason"] = SubscriptionValidationReasons.CardNotAuthenticated,
        ["usage"] = "NONE",
        ["serviceDay"] = EdgeContractCodes.Format(ServiceDayOf(occurredAt)),
        ["listVersion"] = 7,
        ["lineId"] = "L1",
        ["sectionId"] = "S1",
        ["sectionSource"] = "GPS",
    };

    public static object Batch(IEnumerable<object> events, Guid? batchId = null, long? clockOffsetMs = null) => new
    {
        batchId = batchId ?? Guid.NewGuid(),
        edgeSoftwareVersion = "7.0b-test",
        listVersion = 7L,
        clockOffsetMs,
        events,
    };
}
