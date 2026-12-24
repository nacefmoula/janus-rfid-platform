using System.Text.Json;
using Janus.Domain.EdgeSync;
using Janus.Domain.Network;
using Janus.Domain.Subscriptions;
using Janus.Edge.Processing;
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
/// Position écrite dans un fichier par l'ordinateur de bord : <c>{"line":"20","section":"S1","source":"GPS","at":"2026-12-24T08:00:00Z"}</c>.
/// Absente, trop vieille ou illisible, elle laisse la place à la ligne et à la section par défaut, et la plateforme en est informée
/// (<c>SECTION_DEFAULTED</c>) : un passage n'est jamais refusé faute de position.
/// </summary>
internal sealed partial class FileVehicle(TerminalFiles files, IOptions<TerminalOptions> options, TimeProvider time, ILogger<FileVehicle> logger) : IVehicle
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly BoardingRequest _default = new(options.Value.Line, options.Value.Section, SectionSource.LineDefault);
    private DateTime _read;
    private Position? _position;

    private sealed record Position(string? Line, string? Section, string? Source, DateTimeOffset At);

    public BoardingRequest Current()
    {
        try
        {
            // Date nulle si le fichier n'existe pas : aucune exception sur le chemin d'un passage.
            var written = File.GetLastWriteTimeUtc(files.Boarding);
            if (written != _read)
            {
                _read = written;
                _position = File.Exists(files.Boarding) ? JsonSerializer.Deserialize<Position>(File.ReadAllText(files.Boarding), Json) : null;
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            _position = null;
            Unreadable(logger, ex.Message);
        }

        var now = time.GetUtcNow();
        return _position is { Line: { } line, Section: { } section, Source: { } code } position
            && NetworkCodes.IsValid(line) && NetworkCodes.IsValid(section)
            && EdgeContractCodes.TryParseSectionSource(code, out var source)
            && position.At <= now + SignedLists.ClockTolerance && now - position.At <= options.Value.MaxBoardingAge
                ? new BoardingRequest(line, section, source)
                : _default;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The position written by the vehicle cannot be read: {Reason}")]
    private static partial void Unreadable(ILogger logger, string reason);
}
