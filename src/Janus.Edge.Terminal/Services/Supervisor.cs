using System.Net.Sockets;
using Microsoft.Extensions.Hosting.Systemd;

namespace Janus.Edge.Terminal.Services;

/// <summary>
/// Canal vers systemd (prêt, vivant, arrêt). S'il disparaît un instant, par exemple quand systemd se remplace lui-même, la borne
/// continue : surveiller une borne ne doit jamais l'arrêter.
/// </summary>
internal sealed class Supervisor : ISystemdNotifier
{
    private readonly SystemdNotifier _systemd = new();

    /// <inheritdoc />
    public bool IsEnabled => _systemd.IsEnabled;

    /// <inheritdoc />
    public void Notify(ServiceState state)
    {
        try
        {
            _systemd.Notify(state);
        }
        catch (SocketException)
        {
            // Le chien de garde laisse une minute ; le prochain signal part dans une seconde.
        }
    }
}
