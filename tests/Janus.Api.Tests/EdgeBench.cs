using System.Security.Cryptography;
using Janus.CardSecurity;
using Janus.Domain.EdgeSync;
using Janus.Domain.Offline;
using Janus.Edge.Hardware;
using Janus.Edge.Processing;
using Janus.Edge.Simulated;

namespace Janus.Api.Tests;

/// <summary>
/// Borne simulée complète (lot 6.0b) dont le code d'équipement est celui d'une borne enrôlée : les
/// passages remontés à la plateforme sont exactement ceux que la borne journalise, sceau compris.
/// </summary>
internal sealed class EdgeBench
{
    public const int Fare = 1500;
    public static readonly FareGrid Grid = new("G-6A", [new FareGridEntry("Z1", "URBAN", "STANDARD", Fare)]);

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

    public VirtualDesfireCard Issue(string uid, int wallet) =>
        VirtualCardIssuer.Issue(SimulationKeySet.Test, new VirtualCardPersonalization
        {
            Uid = uid,
            CardExpiresAt = Clock.GetUtcNow().AddYears(1),
            WalletMillimes = wallet,
        });

    /// <summary>Présente la carte, puis avance l'horloge de 2 min (hors anti-retour). Retourne l'événement journalisé.</summary>
    public EdgeJournalEntry Tap(VirtualDesfireCard card, params PendingRechargeAction[] actions)
    {
        Reader.Present(card);
        try
        {
            var data = new EdgeDecisionData(new EdgeLists(7, Clock.GetUtcNow().AddHours(-1), [], [], actions), Grid, OfflineRuleSettings.Default);
            _ = Processor.Process(new BoardingRequest("L1", "URBAN", "Z1", ZoneSource.Gps), data)
                ?? throw new InvalidOperationException("No card detected.");
        }
        finally
        {
            Reader.RemoveCard();
            Clock.Advance(TimeSpan.FromMinutes(2));
        }
        return Journal.Entries[^1];
    }

    /// <summary>Événement du contrat de montée (ADR-009 §4.1), tel que la borne l'enverra au lot 6C.</summary>
    public static Dictionary<string, object?> ToEvent(EdgeJournalEntry e) => new()
    {
        ["eventId"] = e.EventId,
        ["cardUid"] = e.CardUid,
        ["occurredAt"] = e.OccurredAt,
        ["eventType"] = EdgeContractCodes.EventType,
        ["decisionSource"] = EdgeContractCodes.DecisionSourceCard,
        ["sequence"] = e.Sequence,
        ["kind"] = e.EventType switch
        {
            EdgeJournalEventType.ActionApplied => "ACTION_APPLIED",
            EdgeJournalEventType.CardWriteAborted => "CARD_WRITE_ABORTED",
            _ => "VALIDATION",
        },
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
        ["fareMillimes"] = e.FareMillimes,
        ["fareGridVersion"] = e.FareGridVersion,
        ["debitMillimes"] = e.DebitMillimes,
        ["cardCounterRead"] = e.CardTransactionCounter,
        ["lastKnownCardCounter"] = e.LastKnownCardCounter,
        ["cardTransactionCounter"] = e.Proof?.TransactionCounter,
        ["cardTransactionMac"] = e.Proof?.TransactionMac,
        ["keyVersion"] = e.Proof?.KeyVersion,
        ["walletBeforeMillimes"] = e.WalletBeforeMillimes,
        ["walletAfterMillimes"] = e.WalletAfterMillimes,
        ["appliedActionNumbers"] = e.AppliedActionNumbers,
        ["appliedActionNumber"] = e.AppliedActionNumber,
        ["markers"] = EdgeContractCodes.Format(e.Markers),
        ["listVersion"] = e.ListVersion,
        ["lineId"] = e.LineId,
        ["zoneId"] = e.ZoneId,
        ["zoneSource"] = EdgeContractCodes.Format(e.ZoneSource),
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
        ["reason"] = OfflineValidationReasons.CardNotAuthenticated,
        ["usage"] = "NONE",
        ["debitMillimes"] = 0,
        ["listVersion"] = 7,
        ["lineId"] = "L1",
        ["zoneId"] = "Z1",
        ["zoneSource"] = "GPS",
    };

    public static object Batch(IEnumerable<object> events, Guid? batchId = null, long? clockOffsetMs = null) => new
    {
        batchId = batchId ?? Guid.NewGuid(),
        edgeSoftwareVersion = "6A.1-test",
        listVersion = 7L,
        clockOffsetMs,
        events,
    };
}
