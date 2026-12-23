namespace Janus.Domain.Field;

/// <summary>
/// Heure d'un acte du terrain envoyé par un téléphone. Sans réseau, il part plus tard avec sa vraie heure : la réponse est celle qui
/// valait à ce moment-là.
/// </summary>
public static class FieldTime
{
    /// <summary>Âge maximal d'un acte envoyé plus tard, comme celui d'un passage de borne avant son anomalie.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromHours(72);
    /// <summary>Avance d'horloge acceptée ; l'heure du serveur est alors retenue.</summary>
    public static readonly TimeSpan ClockTolerance = TimeSpan.FromMinutes(2);

    /// <summary>Heure retenue ; null si l'heure donnée est future ou trop ancienne.</summary>
    /// <param name="occurredAt">Heure donnée par le téléphone ; null pour un acte envoyé tout de suite.</param>
    /// <param name="now">Heure du serveur.</param>
    public static DateTimeOffset? Resolve(DateTimeOffset? occurredAt, DateTimeOffset now)
    {
        if (occurredAt is not { } at)
            return now;
        if (at > now + ClockTolerance || at < now - MaxAge)
            return null;
        return at > now ? now : at.ToUniversalTime();
    }
}
