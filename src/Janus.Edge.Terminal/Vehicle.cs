using System.Text.Json;
using Janus.Domain.EdgeSync;
using Janus.Domain.Network;
using Janus.Domain.Subscriptions;
using Janus.Edge.Processing;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Janus.Edge.Terminal;

/// <summary>Position du véhicule au moment d'un passage.</summary>
internal interface IVehicle
{
    /// <summary>Ligne et section de montée.</summary>
    BoardingRequest Current();
}

/// <summary>
/// Position écrite dans un fichier par l'ordinateur de bord : <c>{"line":"4","section":"S04","source":"GPS","at":"2026-12-24T08:00:00Z"}</c>.
/// Absente, trop vieille ou illisible, elle laisse la place à la ligne et à la section par défaut, et la plateforme en est informée
/// (<c>SECTION_DEFAULTED</c>) : un passage n'est jamais refusé faute de position.
/// </summary>
/// <remarks>
/// Ce fichier vient d'un autre programme : il est lu à part, sur son propre fil. Quoi qu'on mette à sa place, la boucle des passages ne
/// l'attend jamais.
/// </remarks>
internal sealed partial class FileVehicle(IOptions<TerminalOptions> options, TimeProvider time, ILogger<FileVehicle> logger) : IVehicle, IHostedService
{
    private const int MaxBytes = 4096;
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(500);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly BoardingRequest _default = new(options.Value.Line, options.Value.Section, SectionSource.LineDefault);
    private readonly CancellationTokenSource _stopping = new();
    private DateTime _read;
    private volatile Position? _position;

    private sealed record Position(string? Line, string? Section, string? Source, DateTimeOffset At);

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        // Un fil d'arrière-plan : bloqué sur un faux fichier, il n'empêche pas le programme de s'arrêter.
        if (options.Value.BoardingFile.Length > 0)
            new Thread(Follow) { IsBackground = true, Name = "vehicle" }.Start();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => _stopping.CancelAsync();

    /// <inheritdoc />
    public BoardingRequest Current()
    {
        var now = time.GetUtcNow();
        return _position is { Line: { } line, Section: { } section, Source: { } code } position
            && NetworkCodes.IsValid(line) && NetworkCodes.IsValid(section)
            && EdgeContractCodes.TryParseSectionSource(code, out var source)
            && position.At <= now + SignedLists.ClockTolerance && now - position.At <= options.Value.MaxBoardingAge
                ? new BoardingRequest(line, section, source)
                : _default;
    }

    /// <summary>Relit la position si le fichier a changé.</summary>
    internal void Refresh()
    {
        try
        {
            var file = new FileInfo(options.Value.BoardingFile);
            // Un lien, un canal ou un fichier démesuré n'est pas une position : rien n'est ouvert.
            if (!file.Exists || file.LinkTarget is not null || file.Length is 0 or > MaxBytes)
            {
                (_read, _position) = (default, null);
                return;
            }
            if (file.LastWriteTimeUtc == _read)
                return;
            _read = file.LastWriteTimeUtc;
            using var stream = file.OpenRead();
            var buffer = new byte[MaxBytes];
            var length = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            _position = JsonSerializer.Deserialize<Position>(buffer.AsSpan(0, length), Json);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            _position = null;
            Unreadable(logger, ex.GetType().Name);
        }
    }

    private void Follow()
    {
        while (!_stopping.IsCancellationRequested)
        {
            Refresh();
            _stopping.Token.WaitHandle.WaitOne(Interval);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The position written by the vehicle cannot be read ({Reason}).")]
    private static partial void Unreadable(ILogger logger, string reason);
}
