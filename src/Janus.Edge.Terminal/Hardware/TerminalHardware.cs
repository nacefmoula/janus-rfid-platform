using Janus.CardSecurity;
using Janus.Edge.Hardware;
using Janus.Edge.PcSc;
using Janus.Edge.Simulated;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Janus.Edge.Terminal.Hardware;

/// <summary>
/// Matériel d'une borne : ce qui change entre une borne simulée et une vraie, et rien d'autre. Ajouter un matériel, c'est écrire une
/// classe comme celle-ci, l'ajouter à <see cref="HardwareKind"/>, et lui faire passer le kit de conformité
/// (<c>tests/Janus.Edge.Conformance</c>).
/// </summary>
internal interface ITerminalHardware : IDisposable
{
    /// <summary>Nom affiché par <c>janus-terminal check</c>.</summary>
    string Description { get; }
    /// <summary>Lecteur de cartes.</summary>
    ICardReader Reader { get; }
    /// <summary>Module de sécurité.</summary>
    ISecureModule SecureModule { get; }
    /// <summary>Signal du voyageur.</summary>
    IPassengerSignal Signal { get; }
}

/// <summary>
/// Matériel simulé : module de sécurité logiciel (clés de test publiques) et cartes virtuelles. Le champ est un fichier, ou un vrai
/// lecteur PC/SC sur lequel n'importe quelle carte joue le rôle de la carte virtuelle du même numéro.
/// </summary>
internal sealed class SimulatedHardware : ITerminalHardware
{
    private readonly ICardField _field;

    public SimulatedHardware(IOptions<TerminalOptions> options, TerminalFiles files, PlatformConnection platform, TerminalHealth health, TimeProvider time, ILoggerFactory loggers)
    {
        var physical = options.Value.Hardware == HardwareKind.SimulatedCards;
        _field = physical ? new PcScCardField(options.Value.ReaderName is { Length: > 0 } name ? name : null) : new FileCardField(files.Field, time);
        Description = physical ? "lecteur PC/SC, cartes simulées" : "tout est simulé";
        Reader = new TwinCardReader(_field, new TwinCards(files.Cards, new PlatformCardSource(platform, health), loggers.CreateLogger<TwinCards>()));
        Signal = new LoggedSignal(loggers.CreateLogger<LoggedSignal>());
    }

    public string Description { get; }
    public ICardReader Reader { get; }
    public ISecureModule SecureModule { get; } = new SoftwareSam(SimulationKeySet.Test);
    public IPassengerSignal Signal { get; }

    public void Dispose() => (_field as IDisposable)?.Dispose();
}

/// <summary>Champ simulé : la carte posée est celle dont le numéro est écrit dans un fichier (<c>janus-terminal tap</c>).</summary>
internal sealed class FileCardField(string path, TimeProvider time) : ICardField
{
    /// <summary>Une carte oubliée là par une commande interrompue ne reste pas posée.</summary>
    internal static readonly TimeSpan MaxAge = TimeSpan.FromSeconds(10);

    public string? ReadUid()
    {
        try
        {
            if (!File.Exists(path) || time.GetUtcNow() - File.GetLastWriteTimeUtc(path) > MaxAge)
                return null;
            var uid = File.ReadAllText(path).Trim().ToUpperInvariant();
            return uid.Length > 0 ? uid : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null; // fichier en cours d'écriture ou déjà retiré
        }
    }
}

/// <summary>Signal d'une borne sans voyants : une ligne dans son journal technique.</summary>
internal sealed partial class LoggedSignal(ILogger<LoggedSignal> logger) : IPassengerSignal
{
    public void Show(PassengerSignal signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        if (signal.Accepted)
            Green(logger, signal.Reason);
        else
            Red(logger, signal.Reason);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "GREEN {Reason}")]
    private static partial void Green(ILogger logger, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "RED {Reason}")]
    private static partial void Red(ILogger logger, string reason);
}
