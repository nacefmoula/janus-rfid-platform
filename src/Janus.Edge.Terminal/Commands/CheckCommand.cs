using System.Security.Cryptography;
using Janus.Domain.EdgeSync;
using Janus.Edge.Hardware;
using Janus.Edge.PcSc;
using Janus.Edge.Upload;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Janus.Edge.Terminal.Commands;

/// <summary>Contrôle avant mise en service, ou devant une borne en panne. Il ne change rien et peut tourner à côté de la borne.</summary>
internal static class CheckCommand
{
    private static readonly TimeSpan ClockWarning = TimeSpan.FromSeconds(30);

    public static async Task<int> RunAsync()
    {
        using var host = TerminalHost.Build([]);
        var options = host.Services.GetRequiredService<IOptions<TerminalOptions>>().Value;
        var time = host.Services.GetRequiredService<TimeProvider>();
        var ok = Line(true, "Réglages", $"{options.Code}, société {options.Organization}, ligne {options.Line}, section {options.Section}");
        ok &= Reader(options);
        ok &= DataDirectory(options, host.Services.GetRequiredService<TerminalFiles>());
        ok &= await PlatformAsync(host.Services.GetRequiredService<PlatformConnection>(), options, time);
        return ok ? 0 : 1;
    }

    private static bool Reader(TerminalOptions options)
    {
        if (options.Hardware == HardwareKind.Simulated)
            return Line(true, "Lecteur", "simulé");
        // Le même choix que la borne : un nom qui ne correspond à rien se voit ici, pas dans le bus.
        using var field = new PcScCardField(options.ReaderName is { Length: > 0 } name ? name : null);
        try
        {
            field.ReadUid();
            return Line(true, "Lecteur", field.ReaderName!);
        }
        catch (CardReaderUnavailableException ex)
        {
            return Line(false, "Lecteur", Problem.Of(ex));
        }
    }

    private static bool DataDirectory(TerminalOptions options, TerminalFiles files)
    {
        try
        {
            files.CheckWritable();
            return Line(true, "Dossier", options.DataDirectory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Line(false, "Dossier", $"{options.DataDirectory} : {ex.Message}");
        }
    }

    private static async Task<bool> PlatformAsync(PlatformConnection platform, TerminalOptions options, TimeProvider time)
    {
        try
        {
            if (!platform.Load())
                return Line(false, "Identité", "pas encore enrôlée : lancez « janus-terminal enroll »");
            Line(true, "Identité", $"valable jusqu'au {platform.Identity!.ExpiresAt.ToLocalTime():yyyy-MM-dd}");
            var document = await platform.GetListsAsync(CancellationToken.None);
            // Heure de la borne remplacée par une date lointaine : une horloge en retard est annoncée plus bas, pas cachée par un refus.
            var lists = SignedLists.Open(document, platform.ListsPublicKey, options.Organization, 0, DateTimeOffset.MaxValue - TimeSpan.FromDays(1));
            Line(true, "Plateforme", $"{options.Platform} répond ; {lists.Cards.Count} cartes bloquées, {lists.Holidays.Count} jours fériés");
            var gap = time.GetUtcNow() - DateTimeOffset.FromUnixTimeSeconds(lists.IssuedAt);
            return Line(gap.Duration() < ClockWarning, "Horloge", $"écart de {gap.TotalSeconds:0} s avec la plateforme");
        }
        catch (Exception ex) when (ex is CryptographicException or EdgePlatformException or EdgePlatformUnavailableException or SignedListsException)
        {
            var problem = Problem.Of(ex);
            return Line(false, platform.Identity is null ? "Identité" : "Plateforme", problem == Problem.Unreachable
                ? $"{options.Platform} ne répond pas : vérifiez l'adresse, le port (8444, ou 4444 en local) et le réseau"
                : problem);
        }
    }

    private static bool Line(bool ok, string what, string detail)
    {
        Console.WriteLine($"{(ok ? "OK   " : "ÉCHEC")}  {what,-11} {detail}");
        return ok;
    }
}
