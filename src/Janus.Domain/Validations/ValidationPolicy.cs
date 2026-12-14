namespace Janus.Domain.Validations;

/// <summary>
/// Règles communes aux passages. La décision du débit en ligne a été retirée au lot 7.3b (ADR-010) : la décision d'un passage
/// est celle de la borne (<see cref="Janus.Domain.Subscriptions.SubscriptionValidationPolicy"/>).
/// </summary>
public static class ValidationPolicy
{
    /// <summary>Normalisation canonique d'un UID de carte (insensible à la casse et aux espaces de bord).</summary>
    public static string NormalizeCardUid(string cardUid)
    {
        ArgumentNullException.ThrowIfNull(cardUid);
        return cardUid.Trim().ToUpperInvariant();
    }
}
