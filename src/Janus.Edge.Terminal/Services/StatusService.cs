using Janus.Edge.Hardware;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Systemd;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Janus.Edge.Terminal.Services;

/// <summary>
/// Écrit l'état de la borne et nourrit le chien de garde de systemd, mais seulement si la boucle des passages tourne : un programme
/// bloqué est redémarré sans intervention.
/// </summary>
internal sealed partial class StatusService(
    TerminalHealth health, IEventJournal journal, TerminalFiles files, IOptions<TerminalOptions> options, TimeProvider time,
    ILogger<StatusService> logger, ISystemdNotifier? systemd = null) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan Refresh = TimeSpan.FromSeconds(30);
    // Plus long que le délai le plus long d'un lecteur en panne.
    private static readonly TimeSpan StuckAfter = TimeSpan.FromSeconds(20);

    private TerminalSnapshot? _written;
    private bool _failed;

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            Step();
            await Task.Delay(Interval, time, stoppingToken).ConfigureAwait(false);
        }
    }

    /// <summary>Écrit l'état s'il a changé, ou s'il date.</summary>
    internal void Step()
    {
        if (health.SincePassageLoop < StuckAfter)
            systemd?.Notify(new ServiceState("WATCHDOG=1"));
        else
            Stuck(logger, health.SincePassageLoop);

        var now = health.Snapshot(options.Value.Code, SoftwareInfo.Version, Unsent());
        if (_written is { } before && now.UpdatedAt - before.UpdatedAt < Refresh && now with { UpdatedAt = before.UpdatedAt, LastContactAt = before.LastContactAt, ListsIssuedAt = before.ListsIssuedAt } == before)
            return;
        try
        {
            TerminalFiles.Replace(files.Status, now.Write(), durable: false, shared: true);
            _written = now;
            _failed = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (!_failed)
                NotWritten(logger, ex.Message);
            _failed = true;
        }
    }

    private int Unsent()
    {
        try
        {
            return journal.UnsentCount;
        }
        catch (JournalUnavailableException ex)
        {
            health.Journal(ex.Message);
            return -1;
        }
    }

    [LoggerMessage(Level = LogLevel.Critical, Message = "The passage loop has been stuck for {Since}.")]
    private static partial void Stuck(ILogger logger, TimeSpan since);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The status cannot be written: {Reason}")]
    private static partial void NotWritten(ILogger logger, string reason);
}
