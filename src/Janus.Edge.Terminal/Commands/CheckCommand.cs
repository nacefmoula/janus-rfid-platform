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
        ok &= DataDirectory(options);
        ok &= await PlatformAsync(host.Services.GetRequiredService<PlatformConnection>(), options, time);
        return ok ? 0 : 1;
    }

    private static bool Reader(TerminalOptions options)
    {
        IReadOnlyList<string> readers;
        try
        {
            readers = PcScReaders.List();
        }
        catch (CardReaderUnavailableException ex)
        {
            return options.Hardware == HardwareKind.Simulated ? Line(true, "Lecteur", "simulé") : Line(false, "Lecteur", ex.Message);
        }
        var found = readers.Count > 0 ? string.Join(", ", readers) : "aucun lecteur branché";
        return options.Hardware == HardwareKind.Simulated ? Line(true, "Lecteur", $"simulé (PC/SC : {found})") : Line(readers.Count > 0, "Lecteur", found);
    }

    private static bool DataDirectory(TerminalOptions options)
    {
        var probe = Path.Combine(options.DataDirectory, ".check");
        try
        {
            TerminalFiles.Replace(probe, "", durable: true);
            File.Delete(probe);
            return Line(true, "Dossier", options.DataDirectory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Line(false, "Dossier", ex.Message);
        }
    }

    private static async Task<bool> PlatformAsync(PlatformConnection platform, TerminalOptions options, TimeProvider time)
    {
        try
        {
            if (!platform.Load())
                return Line(false, "Identité", "pas encore enrôlée : janus-terminal enroll");
            Line(true, "Identité", $"valable jusqu'au {platform.Identity!.ExpiresAt:yyyy-MM-dd}");
            var document = await platform.GetListsAsync(CancellationToken.None);
            // Heure de la borne remplacée par une date lointaine : une horloge en retard est annoncée plus bas, pas cachée par un refus.
            var lists = SignedLists.Open(document, platform.ListsPublicKey, options.Organization, 0, DateTimeOffset.MaxValue - TimeSpan.FromDays(1));
            Line(true, "Plateforme", $"{options.Platform} répond ; {lists.Cards.Count} cartes bloquées, {lists.Holidays.Count} jours fériés");
            var gap = time.GetUtcNow() - DateTimeOffset.FromUnixTimeSeconds(lists.IssuedAt);
            return Line(gap.Duration() < ClockWarning, "Horloge", $"écart de {gap.TotalSeconds:0} s avec la plateforme");
        }
        catch (Exception ex) when (ex is CryptographicException or EdgePlatformException or EdgePlatformUnavailableException or SignedListsException)
        {
            return Line(false, "Plateforme", ex.InnerException?.Message ?? ex.Message);
        }
    }

    private static bool Line(bool ok, string what, string detail)
    {
        Console.WriteLine($"{(ok ? "OK   " : "ÉCHEC")}  {what,-11} {detail}");
        return ok;
    }
}
