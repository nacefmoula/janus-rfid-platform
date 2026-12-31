using Janus.Edge.Hardware;
using Janus.Edge.Storage;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Systemd;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Janus.Edge.Terminal.Services;

/// <summary>
/// Écrit l'état de la borne, éprouve son disque, et nourrit le chien de garde de systemd, mais seulement si la boucle des passages
/// tourne : un programme bloqué est redémarré sans intervention.
/// </summary>
internal sealed partial class StatusService(
    TerminalHealth health, SqliteEdgeStore store, TerminalFiles files, IOptions<TerminalOptions> options, TimeProvider time,
    ILogger<StatusService> logger, ISystemdNotifier? systemd = null) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);
    // Un disque plein se découvre avant le voyageur suivant ; en panne, il est réessayé plus souvent.
    private static readonly TimeSpan DiskCheck = TimeSpan.FromSeconds(60), DiskRetry = TimeSpan.FromSeconds(5);
    // Plus long que le délai le plus long d'un lecteur en panne.
    private static readonly TimeSpan StuckAfter = TimeSpan.FromSeconds(20);

    private readonly Deadline _refresh = new(time), _disk = new(time);
    private TerminalSnapshot? _written;
    private (TerminalState State, string? Problem)? _logged;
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

    /// <inheritdoc />
    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken).ConfigureAwait(false);
        Write(health.Snapshot(options.Value, Unsent(), stopped: true));
    }

    /// <summary>Un tour : chien de garde, disque, puis état s'il a changé ou s'il date.</summary>
    internal void Step()
    {
        if (health.SincePassageLoop < StuckAfter)
            systemd?.Notify(new ServiceState("WATCHDOG=1"));
        else
            Stuck(logger, health.SincePassageLoop);
        CheckDisk();

        var now = health.Snapshot(options.Value, Unsent());
        if (_logged != (now.State, now.Problem))
        {
            if (now.State is TerminalState.InService && now.Problem is null)
                Healthy(logger, now.State);
            else
                Unhealthy(logger, now.State, now.Problem);
            _logged = (now.State, now.Problem);
        }
        var same = _written is { } before && now with { UpdatedAt = before.UpdatedAt, LastContactAt = before.LastContactAt, ListsIssuedAt = before.ListsIssuedAt } == before;
        if (!same || _refresh.IsDue)
            Write(now);
    }

    private void Write(TerminalSnapshot snapshot)
    {
        try
        {
            TerminalFiles.Replace(files.Status, snapshot.Write(), durable: false, shared: true);
            _written = snapshot;
            _refresh.In(TerminalSnapshot.Refresh);
            _failed = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (!_failed)
                NotWritten(logger, ex.Message);
            _failed = true;
        }
    }

    private void CheckDisk()
    {
        if (!_disk.IsDue && !(health.DiskFault && _disk.IsDueAfter(DiskRetry)))
            return;
        _disk.In(DiskCheck);
        try
        {
            store.CheckWritable();
            health.Disk(fault: null);
        }
        catch (JournalUnavailableException ex)
        {
            health.Disk(Problem.DiskRefuses);
            _disk.In(DiskRetry);
            if (_logged?.State != TerminalState.Fault)
                DiskRefuses(logger, ex.Message);
        }
    }

    private int Unsent()
    {
        try
        {
            return store.Journal.UnsentCount + store.Passes.UnsentCount;
        }
        catch (JournalUnavailableException ex)
        {
            health.Disk(Problem.Of(ex));
            return -1;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "State: {State}.")]
    private static partial void Healthy(ILogger logger, TerminalState state);

    [LoggerMessage(Level = LogLevel.Warning, Message = "State: {State}. {Problem}")]
    private static partial void Unhealthy(ILogger logger, TerminalState state, string? problem);

    [LoggerMessage(Level = LogLevel.Error, Message = "The disk refuses to write: {Reason}")]
    private static partial void DiskRefuses(ILogger logger, string reason);

    [LoggerMessage(Level = LogLevel.Critical, Message = "The passage loop has been stuck for {Since}.")]
    private static partial void Stuck(ILogger logger, TimeSpan since);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The status cannot be written: {Reason}")]
    private static partial void NotWritten(ILogger logger, string reason);
}
