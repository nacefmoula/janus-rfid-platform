using Janus.Domain.EdgeSync;
using Janus.Domain.Subscriptions;
using Janus.Edge.Hardware;
using Janus.Edge.Processing;
using Janus.Edge.Terminal.Hardware;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Janus.Edge.Terminal.Services;

/// <summary>Prévient l'envoi qu'un passage attend ; plusieurs passages de suite ne font qu'un réveil.</summary>
internal sealed class PassageBell
{
    private readonly SemaphoreSlim _bell = new(0, 1);
    private readonly Lock _gate = new();

    public void Ring()
    {
        lock (_gate)
        {
            if (_bell.CurrentCount == 0)
                _bell.Release();
        }
    }

    /// <summary>Attend un passage, au plus <paramref name="delay"/>. Vrai s'il y en a eu un.</summary>
    public Task<bool> WaitAsync(TimeSpan delay, CancellationToken cancellationToken) => _bell.WaitAsync(delay, cancellationToken);
}

/// <summary>
/// Boucle des passages. Elle n'attend jamais la plateforme : le réseau peut disparaître sans qu'un voyageur le voie. (Seule une carte
/// simulée fait exception : son contenu vient de la plateforme, voir <see cref="PlatformCardSource"/>.) Une carte est traitée une fois
/// par présentation, et une panne sur une carte ne prive pas les suivantes.
/// </summary>
internal sealed partial class PassageService(
    ITerminalHardware hardware, EdgeLists lists, IEventJournal journal, ICardCounterHistory counters, IVehicle vehicle, TerminalHealth health,
    PassageBell bell, IOptions<TerminalOptions> options, TimeProvider time, ILogger<PassageService> logger) : BackgroundService
{
    /// <summary>
    /// Champ vide pendant ce temps : la carte est partie. Plus court, une main qui tremble donnerait un vert puis un « déjà validé ».
    /// </summary>
    internal static readonly TimeSpan RemovalDelay = TimeSpan.FromMilliseconds(300);

    private static readonly TimeSpan ReaderRetry = TimeSpan.FromSeconds(1);

    private readonly PresentedCard _presented = new();
    private PassageProcessor? _processor;
    private (EquipmentLists Lists, EdgeDecisionData Data)? _decision;
    private string? _handled;
    private long _lastSeen;
    private bool _readerDown;

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var answered = Step();
            await Task.Delay(answered ? options.Value.PollInterval : ReaderRetry, time, stoppingToken).ConfigureAwait(false);
        }
    }

    /// <summary>Un tour : lit le champ et traite la carte si elle vient d'arriver. Faux si le lecteur ne répond pas.</summary>
    internal bool Step()
    {
        ICardSession? session;
        try
        {
            session = hardware.Reader.DetectCard();
        }
        catch (CardUnreadableException)
        {
            // Le voyageur attend une réponse : rouge. Sans numéro, il n'y a rien à écrire au journal.
            CardUnreadable(logger);
            hardware.Signal.Show(new PassengerSignal(false, SubscriptionValidationReasons.CardDataInvalid));
            health.Turned(string.Empty, SubscriptionValidationReasons.CardDataInvalid);
            session = null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Même une panne imprévue du pilote n'arrête pas la borne : elle se déclare en défaut et réessaie.
            if (!_readerDown)
                ReaderDown(logger, ex.Message, ex is CardReaderUnavailableException ? null : ex);
            _readerDown = true;
            health.PassageLoop(Problem.Of(ex));
            return false;
        }
        if (_readerDown)
            ReaderBack(logger);
        _readerDown = false;
        health.PassageLoop(readerFault: null);

        if (session is null)
        {
            if (_handled is not null && time.GetElapsedTime(_lastSeen) >= RemovalDelay)
                _handled = null;
            return true;
        }
        _lastSeen = time.GetTimestamp();
        if (string.Equals(session.Uid, _handled, StringComparison.Ordinal))
            return true;
        _handled = session.Uid;
        Handle(session);
        return true;
    }

    private void Handle(ICardSession session)
    {
        if ((lists.Current ?? Restored()) is not { } current)
        {
            hardware.Signal.Show(new PassengerSignal(false, EdgeSignalReasons.TerminalNotReady));
            health.Turned(session.Uid, EdgeSignalReasons.TerminalNotReady);
            return;
        }
        try
        {
            if (_decision?.Lists != current)
                _decision = (current, EdgeDecisionData.From(current));
            _processor ??= new PassageProcessor(_presented, hardware.SecureModule, journal, counters, hardware.Signal, time, options.Value.Code);
            _presented.Session = session;
            if (_processor.Process(vehicle.Current(), _decision.Value.Data) is { } outcome)
                health.Passage(session.Uid, outcome.Signal, outcome.EquipmentFault);
            bell.Ring();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Une carte qui fait échouer le programme est refusée ; la suivante est traitée normalement.
            CardFailed(logger, TerminalHealth.Mask(session.Uid), ex);
            hardware.Signal.Show(new PassengerSignal(false, EdgeSignalReasons.TerminalFault));
            health.Turned(session.Uid, EdgeSignalReasons.TerminalFault);
        }
        finally
        {
            _presented.Session = null;
        }
    }

    // Rallumée sans réseau avec une horloge en retard, la borne a refusé ses propres listes : elle les relit dès qu'une carte arrive, au
    // cas où l'heure est revenue.
    private EquipmentLists? Restored()
    {
        try
        {
            if (lists.Restore())
                health.Lists(DateTimeOffset.FromUnixTimeSeconds(lists.Current!.IssuedAt));
            else if (lists.RestoreRefusal is { } refusal)
                health.ListsRefused(Problem.Of(refusal));
        }
        catch (Exception ex) when (ex is JournalUnavailableException or InvalidOperationException)
        {
            // Disque en panne, ou borne sans identité : l'état le dit déjà.
        }
        return lists.Current;
    }

    /// <summary>Carte déjà détectée par la boucle : le traitement ne relit pas le champ.</summary>
    private sealed class PresentedCard : ICardReader
    {
        public ICardSession? Session { get; set; }
        public ICardSession? DetectCard() => Session;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "The card reader does not answer: {Reason}")]
    private static partial void ReaderDown(ILogger logger, string reason, Exception? exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "The card reader answers again.")]
    private static partial void ReaderBack(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "A card on the reader cannot be read.")]
    private static partial void CardUnreadable(ILogger logger);

    [LoggerMessage(Level = LogLevel.Error, Message = "The card {Card} could not be processed.")]
    private static partial void CardFailed(ILogger logger, string card, Exception exception);
}
