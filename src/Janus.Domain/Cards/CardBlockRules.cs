namespace Janus.Domain.Cards;

/// <summary>
/// État d'une carte vu par un guichet (route <c>card-checks</c>, guichet guidé 1b-1). Valeurs contractuelles : réponse de
/// la route, détail de l'anomalie <c>SALE_CARD_BLOCKED</c>.
/// </summary>
public static class CardBlockStates
{
    /// <summary>Carte utilisable : ni opposition ni déclaration.</summary>
    public const string Usable = "USABLE";
    /// <summary>Carte en opposition sans déclaration de perte ou de vol : le responsable peut la réactiver.</summary>
    public const string Blocked = "BLOCKED";
    /// <summary>Carte déclarée perdue : à remplacer, jamais réactivée.</summary>
    public const string Lost = "LOST";
    /// <summary>Carte déclarée volée : à remplacer, jamais réactivée.</summary>
    public const string Stolen = "STOLEN";

    /// <summary>Toutes les valeurs.</summary>
    public static IReadOnlyList<string> All { get; } = [Usable, Blocked, Lost, Stolen];
}

/// <summary>Changement de statut d'une carte, tel qu'écrit dans <c>CardAuditLogs</c>.</summary>
/// <param name="At">Heure du changement (horloge de la plateforme).</param>
/// <param name="Order">Ordre d'écriture (identifiant de la ligne d'audit), pour départager deux changements à la même heure.</param>
/// <param name="Revoked">La carte est-elle en opposition après ce changement ?</param>
public sealed record CardStatusChange(DateTimeOffset At, long Order, bool Revoked);

/// <summary>Déclaration de perte ou de vol d'une carte.</summary>
/// <param name="Reason">Motif (<see cref="CardLossReasons"/>).</param>
/// <param name="DeclaredAt">Heure de la déclaration (horloge de la plateforme).</param>
public sealed record CardLossFact(string Reason, DateTimeOffset DeclaredAt);

/// <summary>
/// État d'une carte à un instant donné (guichet guidé 1b-1) : fonction pure. Une déclaration faite à cet instant ou avant
/// l'emporte (perdue ou volée, comme <c>OPPOSED_AT_EVENT_TIME</c> pour les passages) ; sinon, le dernier statut écrit à cet
/// instant ou avant dit si la carte était en opposition. Sans historique, la carte est utilisable (une carte naît active).
/// </summary>
public static class CardBlockRules
{
    /// <summary>État de la carte à l'instant donné.</summary>
    /// <param name="instant">Heure à juger : maintenant pour un guichet en ligne, heure de la vente pour une vente reçue.</param>
    /// <param name="history">Changements de statut de la carte, dans n'importe quel ordre.</param>
    /// <param name="declaration">Déclaration de perte ou de vol, ou null.</param>
    public static string StateAt(DateTimeOffset instant, IEnumerable<CardStatusChange> history, CardLossFact? declaration)
    {
        ArgumentNullException.ThrowIfNull(history);
        if (declaration is not null && declaration.DeclaredAt <= instant)
            return declaration.Reason == CardLossReasons.Stolen ? CardBlockStates.Stolen : CardBlockStates.Lost;
        var last = history.Where(c => c.At <= instant).OrderBy(c => c.At).ThenBy(c => c.Order).LastOrDefault();
        return last is { Revoked: true } ? CardBlockStates.Blocked : CardBlockStates.Usable;
    }
}
