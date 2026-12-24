namespace Janus.Edge.Terminal.Services;

/// <summary>
/// Échéance comptée en temps écoulé, pas en heure : une horloge corrigée d'une heure ou de vingt jours ne la déplace pas.
/// </summary>
internal sealed class Deadline(TimeProvider time)
{
    private long _set;
    private TimeSpan? _delay;

    /// <summary>L'échéance est passée, ou n'a jamais été posée.</summary>
    public bool IsDue => _delay is not { } delay || time.GetElapsedTime(_set) >= delay;

    /// <summary>Au moins <paramref name="elapsed"/> depuis que l'échéance a été posée.</summary>
    public bool IsDueAfter(TimeSpan elapsed) => _delay is null || time.GetElapsedTime(_set) >= elapsed;

    /// <summary>Repousse l'échéance à partir de maintenant.</summary>
    public void In(TimeSpan delay) => (_set, _delay) = (time.GetTimestamp(), delay);

    /// <summary>L'échéance est passée dès maintenant.</summary>
    public void Now() => _delay = null;
}
