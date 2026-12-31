using Janus.Domain.Passes;
using Janus.Edge.Hardware;
using Janus.Edge.Processing;
using Janus.Edge.Terminal.Hardware;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Janus.Edge.Terminal.Services;

/// <summary>
/// Boucle des codes QR (ADR-022), à côté de celle des cartes : un lecteur en panne n'arrête pas l'autre. Elle n'attend jamais la plateforme.
/// Un code est traité une fois par présentation, même si le téléphone le renouvelle devant le lecteur.
/// </summary>
internal sealed partial class PassService(
    ITerminalHardware hardware, EdgeLists lists, IPassJournal journal, IVehicle vehicle, TerminalHealth health, PassageBell bell,
    IOptions<TerminalOptions> options, TimeProvider time, ILogger<PassService> logger) : BackgroundService
{
    /// <summary>
    /// Rien devant le lecteur pendant ce temps : le téléphone est parti. Une caméra perd un écran plus souvent qu'un lecteur ne perd une
    /// carte. Le voyageur suivant n'attend pas : son titre est différent.
    /// </summary>
    internal static readonly TimeSpan RemovalDelay = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan ReaderRetry = TimeSpan.FromSeconds(1);

    private readonly PassProcessor _processor = new(journal, hardware.Signal, time);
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

    /// <summary>Un tour : lit le code et le traite s'il vient d'arriver. Faux si le lecteur ne répond pas.</summary>
    internal bool Step()
    {
        string? code;
        try
        {
            code = hardware.CodeReader.ReadCode();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (!_readerDown)
                ReaderDown(logger, ex.Message);
            _readerDown = true;
            health.PassLoop(ex is CodeReaderUnavailableException ? Problem.CodeReaderDown : Problem.Of(ex));
            return false;
        }
        if (_readerDown)
            ReaderBack(logger);
        _readerDown = false;
        health.PassLoop(readerFault: null);

        if (code is null)
        {
            if (_handled is not null && time.GetElapsedTime(_lastSeen) >= RemovalDelay)
                _handled = null;
            return true;
        }
        _lastSeen = time.GetTimestamp();
        var support = PassTicketFormat.SupportOf(code);
        if (string.Equals(support, _handled, StringComparison.Ordinal))
            return true;
        _handled = support;
        Handle(code);
        return true;
    }

    private void Handle(string code)
    {
        try
        {
            var outcome = _processor.Process(code, vehicle.Current(), lists.Current);
            health.Pass(outcome);
            bell.Ring();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Un code qui fait échouer le programme est refusé ; le suivant est traité normalement.
            CodeFailed(logger, ex);
            var signal = new PassengerSignal(false, EdgeSignalReasons.TerminalFault);
            hardware.Signal.Show(signal);
            health.Pass(new PassOutcome(null, signal, EquipmentFault: false));
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "The code reader does not answer: {Reason}")]
    private static partial void ReaderDown(ILogger logger, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "The code reader answers again.")]
    private static partial void ReaderBack(ILogger logger);

    [LoggerMessage(Level = LogLevel.Error, Message = "A code could not be processed.")]
    private static partial void CodeFailed(ILogger logger, Exception exception);
}
