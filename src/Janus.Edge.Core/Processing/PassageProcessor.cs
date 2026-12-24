using Janus.Domain.EdgeSync;
using Janus.Domain.Offline;
using Janus.Domain.Subscriptions;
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
    /// <summary>La borne n'a pas encore ses listes : aucune carte n'est traitée.</summary>
    public const string TerminalNotReady = "TERMINAL_NOT_READY";
    /// <summary>Panne imprévue pendant le traitement : la carte est refusée, la borne reste en marche.</summary>
    public const string TerminalFault = "TERMINAL_FAULT";
}

/// <summary>Contexte de montée fourni par le véhicule (hors heure, prise sur l'horloge de la borne).</summary>
/// <param name="LineId">Ligne.</param>
/// <param name="SectionId">Section de montée.</param>
/// <param name="SectionSource">Origine de la section.</param>
public sealed record BoardingRequest(string LineId, string SectionId, SectionSource SectionSource);

/// <summary>Données de décision en vigueur sur la borne (paquet descendant signé, lot 7.4).</summary>
/// <param name="Lists">Listes appliquées : oppositions et jours fériés.</param>
/// <param name="Settings">Paramètres de la règle, dont la journée de service.</param>
public sealed record EdgeDecisionData(SubscriptionLists Lists, SubscriptionRuleSettings Settings)
{
    /// <summary>Données de décision tirées des listes signées, avec les réglages communs à toutes les bornes.</summary>
    public static EdgeDecisionData From(EquipmentLists lists)
    {
        ArgumentNullException.ThrowIfNull(lists);
        return new EdgeDecisionData(lists.ToSubscriptionLists(), SubscriptionRuleSettings.Default(lists.ToServiceDayClock()));
    }
}

/// <summary>Issue d'un passage traité par la borne.</summary>
/// <param name="Decision">Décision de la règle hors ligne.</param>
/// <param name="Signal">Signal allumé.</param>
/// <param name="JournalSequence">Séquence de l'événement journalisé, ou null si le journal a refusé l'écriture.</param>
/// <param name="Proof">Preuve de la carte si elle a été écrite.</param>
/// <param name="EquipmentFault">Le journal a été indisponible : la borne doit passer en défaut.</param>
public sealed record PassageOutcome(
    SubscriptionValidationResult Decision,
    PassengerSignal Signal,
    long? JournalSequence,
    CardTransactionProof? Proof,
    bool EquipmentFault);

/// <summary>
/// Traitement d'un passage (ADR-009 §2.2, règle en 6 étapes de l'ADR-010 §5) : authentification, lecture,
/// vérification des sceaux de données par le SAM, décision, puis, si le passage est accepté, inscription
/// « en cours » au journal, écriture du passage sur la carte et confirmation. Le signal est toujours allumé en dernier.
/// </summary>
/// <remarks>
/// Le compteur de transactions lu sur la carte est comparé au dernier compteur connu de la borne
/// (étape 3), puis enregistré, comme celui de chaque preuve d'écriture.
/// Si le journal est indisponible avant l'écriture, la carte n'est jamais écrite et le signal est rouge :
/// un passage ne peut pas être inscrit sur la carte sans trace locale.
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

        var passage = new SubscriptionPassageContext(_timeProvider.GetUtcNow(), _equipmentId,
            boarding.LineId, boarding.SectionId, boarding.SectionSource);
        var lastKnownCounter = _counterHistory.LastKnown(session.Uid);
        var read = ReadCard(session);
        var decision = SubscriptionValidationPolicy.Decide(read, passage, data.Lists, data.Settings, lastKnownCounter);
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

    // Étape 1 : authentification de la carte, puis vérification des sceaux d'environnement et de contrat.
    private SubscriptionCardRead ReadCard(ICardSession session)
    {
        var status = _secureModule.Authenticate(session);
        if (status == CardAuthenticationStatus.SecureModuleUnavailable)
            return SubscriptionCardRead.SecureModuleUnavailable();
        if (status != CardAuthenticationStatus.Authenticated)
            return SubscriptionCardRead.AuthenticationFailed();

        var readout = session.Read();
        if (!_secureModule.VerifyCardData(session.Uid, readout))
            return SubscriptionCardRead.DataInvalid(session.Uid, readout.TransactionCounter);
        SubscriptionCardImage image;
        try
        {
            image = readout.ToImage(session.Uid);
        }
        catch (ArgumentException)
        {
            // Fichiers authentiques mais incohérents (emplacements en double, trop de passages) : données invalides.
            return SubscriptionCardRead.DataInvalid(session.Uid, readout.TransactionCounter);
        }
        return SubscriptionCardRead.Authenticated(image, readout.TransactionCounter);
    }

    private PassageOutcome RecordThenSignal(SubscriptionValidationResult decision, EdgeJournalEntry entry)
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

    private PassageOutcome WriteCardThenSignal(ICardSession session, SubscriptionPassageContext passage, SubscriptionValidationResult decision, EdgeJournalEntry entry)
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
            session.StagePassage(decision.NewPassageRecord!);
            proof = session.Commit(new TransactionContext(passage.OccurredAt, passage.EquipmentId,
                decision.ContractIndex!.Value, decision.Sale!, passage.LineId, passage.SectionId));
        }
        catch (CardOperationException)
        {
            var abortFault = TryJournal(() => _journal.Abort(sequence, EdgeSignalReasons.CardWriteAborted));
            return Signal(decision, new PassengerSignal(false, EdgeSignalReasons.CardWriteAborted), sequence, null, abortFault);
        }

        _counterHistory.Record(session.Uid, proof.TransactionCounter);

        // La carte est écrite et l'événement est déjà au journal « en cours » : le passage est inscrit sur la carte,
        // le signal suit la décision même si la confirmation échoue (la borne passe alors en défaut).
        var confirmFault = TryJournal(() => _journal.Confirm(sequence, proof));
        return Signal(decision, new PassengerSignal(decision.IsAccepted, decision.Reason), sequence, proof, confirmFault);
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

    private PassageOutcome Signal(SubscriptionValidationResult decision, PassengerSignal signal, long? sequence, CardTransactionProof? proof, bool equipmentFault)
    {
        _signal.Show(signal);
        return new PassageOutcome(decision, signal, sequence, proof, equipmentFault);
    }

    private EdgeJournalEntry ToJournalEntry(string cardUid, SubscriptionPassageContext passage, SubscriptionValidationResult decision, long listVersion) => new()
    {
        EventId = Guid.CreateVersion7(passage.OccurredAt),
        EventType = EdgeJournalEventType.Validation,
        Status = EdgeJournalStatus.Final,
        OccurredAt = passage.OccurredAt,
        EquipmentId = _equipmentId,
        CardUid = ValidationPolicy.NormalizeCardUid(cardUid),
        Decision = decision.Decision,
        Reason = decision.Reason,
        Usage = decision.IsAccepted ? PassageUsage.Contract : PassageUsage.None,
        ContractIndex = decision.ContractIndex,
        ContractSale = decision.Sale,
        ServiceDay = decision.ServiceDay,
        Markers = decision.Markers,
        ListVersion = listVersion,
        LineId = passage.LineId,
        SectionId = passage.SectionId,
        SectionSource = passage.SectionSource,
    };
}
