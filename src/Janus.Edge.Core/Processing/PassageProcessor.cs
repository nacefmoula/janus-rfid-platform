using Janus.Domain.Offline;
using Janus.Domain.Validations;
using Janus.Edge.Hardware;

namespace Janus.Edge.Processing;

/// <summary>Raisons propres à la borne, hors règle de décision (liste fermée).</summary>
public static class EdgeSignalReasons
{
    /// <summary>Carte retirée pendant l'écriture : rien n'a été écrit, présenter à nouveau la carte.</summary>
    public const string CardWriteAborted = "CARD_WRITE_ABORTED";
    /// <summary>Journal indisponible avant l'écriture : la carte n'est pas écrite, la borne est en défaut.</summary>
    public const string JournalUnavailable = "JOURNAL_UNAVAILABLE";
}

/// <summary>Contexte de montée fourni par le véhicule (hors heure, prise sur l'horloge de la borne).</summary>
/// <param name="LineId">Ligne.</param>
/// <param name="LineTypeCode">Type de ligne.</param>
/// <param name="ZoneId">Zone de montée.</param>
/// <param name="ZoneSource">Origine de la zone.</param>
public sealed record BoardingRequest(string LineId, string LineTypeCode, string ZoneId, ZoneSource ZoneSource);

/// <summary>Données de décision en vigueur sur la borne (paquet descendant, lot 6B).</summary>
/// <param name="Lists">Listes signées appliquées.</param>
/// <param name="FareGrid">Grille tarifaire.</param>
/// <param name="Settings">Paramètres de la règle.</param>
public sealed record EdgeDecisionData(EdgeLists Lists, FareGrid FareGrid, OfflineRuleSettings Settings);

/// <summary>Issue d'un passage traité par la borne.</summary>
/// <param name="Decision">Décision de la règle hors ligne.</param>
/// <param name="Signal">Signal allumé.</param>
/// <param name="JournalSequence">Séquence de l'événement journalisé, ou null si le journal a refusé l'écriture.</param>
/// <param name="Proof">Preuve de la carte si elle a été écrite.</param>
/// <param name="EquipmentFault">Le journal a été indisponible : la borne doit passer en défaut.</param>
public sealed record PassageOutcome(
    OfflineValidationResult Decision,
    PassengerSignal Signal,
    long? JournalSequence,
    CardTransactionProof? Proof,
    bool EquipmentFault);

/// <summary>
/// Traitement d'un passage (ADR-009 §2.2) : authentification, lecture, décision, puis, s'il faut écrire
/// sur la carte, inscription « en cours » au journal, validation de la carte et confirmation.
/// Le signal est toujours allumé en dernier.
/// </summary>
/// <remarks>
/// Le compteur de transactions lu sur la carte est comparé au dernier compteur connu de la borne
/// (étape 2 bis), puis enregistré, comme celui de chaque preuve d'écriture.
/// </remarks>
/// <remarks>
/// Si le journal est indisponible avant l'écriture, la carte n'est jamais écrite et le signal est rouge :
/// un voyageur ne peut pas être débité sans trace locale.
/// </remarks>
public sealed class PassageProcessor
{
    private readonly ICardReader _reader;
    private readonly ISecureModule _secureModule;
    private readonly IEventJournal _journal;
    private readonly ICardCounterHistory _counterHistory;
    private readonly IPassengerSignal _signal;
    private readonly TimeProvider _timeProvider;
    private readonly string _equipmentId;

    /// <summary>Crée le processeur d'une borne.</summary>
    public PassageProcessor(
        ICardReader reader,
        ISecureModule secureModule,
        IEventJournal journal,
        ICardCounterHistory counterHistory,
        IPassengerSignal signal,
        TimeProvider timeProvider,
        string equipmentId)
    {
        _reader = reader ?? throw new ArgumentNullException(nameof(reader));
        _secureModule = secureModule ?? throw new ArgumentNullException(nameof(secureModule));
        _journal = journal ?? throw new ArgumentNullException(nameof(journal));
        _counterHistory = counterHistory ?? throw new ArgumentNullException(nameof(counterHistory));
        _signal = signal ?? throw new ArgumentNullException(nameof(signal));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        ArgumentException.ThrowIfNullOrWhiteSpace(equipmentId);
        _equipmentId = equipmentId;
    }

    /// <summary>Traite la carte présente, ou retourne null s'il n'y en a pas.</summary>
    public PassageOutcome? Process(BoardingRequest boarding, EdgeDecisionData data)
    {
        ArgumentNullException.ThrowIfNull(boarding);
        ArgumentNullException.ThrowIfNull(data);

        var session = _reader.DetectCard();
        if (session is null)
            return null;

        var passage = new PassageContext(_timeProvider.GetUtcNow(), _equipmentId,
            boarding.LineId, boarding.LineTypeCode, boarding.ZoneId, boarding.ZoneSource);
        var lastKnownCounter = _counterHistory.LastKnown(session.Uid);
        var read = ReadCard(session);
        var decision = OfflineValidationPolicy.Decide(read, passage, data.Lists, data.FareGrid, data.Settings, lastKnownCounter);
        if (read.TransactionCounter is { } observedCounter)
            _counterHistory.Record(session.Uid, observedCounter);
        var entry = ToJournalEntry(session.Uid, passage, decision, data.Lists.Version) with
        {
            CardTransactionCounter = read.TransactionCounter,
            LastKnownCardCounter = lastKnownCounter,
        };

        return decision.RequiresCardWrite
            ? WriteCardThenSignal(session, passage, decision, entry)
            : RecordThenSignal(decision, entry);
    }

    private CardReadResult ReadCard(ICardSession session)
    {
        var status = _secureModule.Authenticate(session);
        return status switch
        {
            CardAuthenticationStatus.Authenticated => FromReadout(session.Read()),
            CardAuthenticationStatus.SecureModuleUnavailable => CardReadResult.SecureModuleUnavailable(),
            _ => CardReadResult.AuthenticationFailed(),
        };
    }

    private static CardReadResult FromReadout(CardReadout readout) =>
        CardReadResult.Authenticated(readout.Image, readout.TransactionCounter);

    private PassageOutcome RecordThenSignal(OfflineValidationResult decision, EdgeJournalEntry entry)
    {
        long? sequence = null;
        var fault = false;
        try
        {
            sequence = _journal.Append(entry);
        }
        catch (JournalUnavailableException)
        {
            fault = true;
        }
        return Signal(decision, new PassengerSignal(decision.IsAccepted, decision.Reason), sequence, proof: null, fault);
    }

    private PassageOutcome WriteCardThenSignal(ICardSession session, PassageContext passage, OfflineValidationResult decision, EdgeJournalEntry entry)
    {
        long sequence;
        try
        {
            sequence = _journal.Begin(entry);
        }
        catch (JournalUnavailableException)
        {
            session.Abort();
            return Signal(decision, new PassengerSignal(false, EdgeSignalReasons.JournalUnavailable), null, null, equipmentFault: true);
        }

        CardTransactionProof proof;
        try
        {
            StageWrites(session, decision);
            proof = session.Commit(new TransactionContext(passage.OccurredAt, passage.EquipmentId));
        }
        catch (CardOperationException)
        {
            var abortFault = TryJournal(() => _journal.Abort(sequence, EdgeSignalReasons.CardWriteAborted));
            return Signal(decision, new PassengerSignal(false, EdgeSignalReasons.CardWriteAborted), sequence, null, abortFault);
        }

        _counterHistory.Record(session.Uid, proof.TransactionCounter);

        // La carte est écrite et l'événement est déjà au journal « en cours » : le voyageur a payé,
        // le signal suit la décision même si la confirmation échoue (la borne passe alors en défaut).
        var confirmFault = TryJournal(() => _journal.Confirm(sequence, proof));
        return Signal(decision, new PassengerSignal(decision.IsAccepted, decision.Reason), sequence, proof, confirmFault);
    }

    private static void StageWrites(ICardSession session, OfflineValidationResult decision)
    {
        foreach (var action in decision.AppliedActions)
            session.StageCredit(action.AmountMillimes);
        if (decision.DebitMillimes > 0)
            session.StageDebit(decision.DebitMillimes);
        if (decision.NewPassageRecord is not null)
            session.StagePassage(decision.NewPassageRecord);
        if (decision.AppliedActions.Count > 0)
            session.StageLastAppliedAction(decision.AppliedActions[^1].Number);
    }

    private static bool TryJournal(Action write)
    {
        try
        {
            write();
            return false;
        }
        catch (JournalUnavailableException)
        {
            return true;
        }
    }

    private PassageOutcome Signal(OfflineValidationResult decision, PassengerSignal signal, long? sequence, CardTransactionProof? proof, bool equipmentFault)
    {
        _signal.Show(signal);
        return new PassageOutcome(decision, signal, sequence, proof, equipmentFault);
    }

    private EdgeJournalEntry ToJournalEntry(string cardUid, PassageContext passage, OfflineValidationResult decision, long listVersion) => new()
    {
        EventId = Guid.CreateVersion7(passage.OccurredAt),
        EventType = decision.EventKind == OfflineEventKind.ActionApplied ? EdgeJournalEventType.ActionApplied : EdgeJournalEventType.Validation,
        Status = EdgeJournalStatus.Final,
        OccurredAt = passage.OccurredAt,
        EquipmentId = _equipmentId,
        CardUid = ValidationPolicy.NormalizeCardUid(cardUid),
        Decision = decision.Decision,
        Reason = decision.Reason,
        Usage = decision.Usage,
        ContractIndex = decision.ContractIndex,
        FareMillimes = decision.FareMillimes,
        FareGridVersion = decision.FareGridVersion,
        DebitMillimes = decision.DebitMillimes,
        WalletBeforeMillimes = decision.WalletBeforeMillimes,
        WalletAfterMillimes = decision.WalletAfterMillimes,
        AppliedActionNumbers = [.. decision.AppliedActions.Select(a => a.Number)],
        AppliedActionNumber = decision.AppliedActionNumber,
        Markers = decision.Markers,
        ListVersion = listVersion,
        LineId = passage.LineId,
        ZoneId = passage.ZoneId,
        ZoneSource = passage.ZoneSource,
    };
}
