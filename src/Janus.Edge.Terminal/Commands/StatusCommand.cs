using Microsoft.Extensions.DependencyInjection;

namespace Janus.Edge.Terminal.Commands;

/// <summary>État de la borne en marche, lu dans son fichier : utilisable par un technicien comme par un superviseur.</summary>
internal static class StatusCommand
{
    public static int Run()
    {
        using var host = TerminalHost.Build([]);
        var status = TerminalSnapshot.Read(host.Services.GetRequiredService<TerminalFiles>().Status);
        if (status is null)
        {
            Console.Error.WriteLine("La borne est arrêtée, ou ce compte n'a pas le droit de lire son état.");
            return 1;
        }
        Console.WriteLine(status.Write());
        if (host.Services.GetRequiredService<TimeProvider>().GetUtcNow() - status.UpdatedAt > TerminalSnapshot.MaxAge && status.State != TerminalState.Stopped)
        {
            Console.Error.WriteLine("La borne ne répond plus : cet état date.");
            return 1;
        }
        return status.State is TerminalState.InService or TerminalState.Degraded ? 0 : 1;
    }
}
