namespace Janus.Domain.Passes;

/// <summary>Réponses d'une borne à un titre numérique (ADR-022) : celles du contrôleur, et une de plus.</summary>
public static class PassPassageReasons
{
    /// <summary>Le même titre vient d'être accepté dans ce bus : le téléphone est peut-être passé à quelqu'un d'autre.</summary>
    public const string AlreadyUsed = "ALREADY_USED";

    /// <summary>Toutes les valeurs.</summary>
    public static IReadOnlyList<string> All { get; } = [.. PassReasons.All, AlreadyUsed];
}

/// <summary>Titre numérique présenté au lecteur d'un bus (ADR-022) : la règle du contrôleur, puis le refus d'un second passage.</summary>
public static class PassPassageRules
{
    /// <summary>
    /// Un titre accepté ne l'est plus dans le même bus pendant ce temps. C'est le délai qui sépare déjà deux trajets d'un autocollant
    /// (ADR-021).
    /// </summary>
    public static readonly TimeSpan ReuseWindow = TimeSpan.FromMinutes(10);

    /// <summary>Décide d'un code lu à la montée.</summary>
    /// <param name="code">Texte lu.</param>
    /// <param name="material">De quoi vérifier un titre sans réseau.</param>
    /// <param name="lineCode">Ligne du bus.</param>
    /// <param name="sectionCode">Section de montée.</param>
    /// <param name="now">Heure de la borne.</param>
    /// <param name="acceptedBetween">Ce titre a-t-il été accepté dans ce bus entre ces deux instants ?</param>
    public static PassInspectionResult Decide(
        string? code, PassInspectionMaterial material, string lineCode, string sectionCode, DateTimeOffset now, Func<long, DateTimeOffset, DateTimeOffset, bool> acceptedBetween)
    {
        ArgumentNullException.ThrowIfNull(acceptedBetween);
        var result = PassInspection.Decide(code, material, lineCode, sectionCode, now);
        // Des deux côtés de l'heure : une horloge remise en arrière n'ouvre pas un second passage.
        return result.Accepted && acceptedBetween(result.Ticket!.PassId, now - ReuseWindow, now + ReuseWindow)
            ? result with { Reason = PassPassageReasons.AlreadyUsed }
            : result;
    }
}

/// <summary>Ce que la plateforme remarque en recevant un passage. Il est gardé quand même : la porte s'est déjà ouverte, ou non.</summary>
public static class PassPassageFlags
{
    /// <summary>Titre que la société ne connaît pas.</summary>
    public const string UnknownPass = "UNKNOWN_PASS";
    /// <summary>Heure dans le futur : l'horloge de la borne avance.</summary>
    public const string ClockSkew = "CLOCK_SKEW";
    /// <summary>Titre accepté alors qu'il était déjà bloqué : la borne avait une liste ancienne.</summary>
    public const string BlockedPass = "BLOCKED_PASS";

    /// <summary>Toutes les valeurs.</summary>
    public static IReadOnlyList<string> All { get; } = [UnknownPass, ClockSkew, BlockedPass];
}

/// <summary>Passage d'un titre numérique devant le lecteur d'une borne, en ajout seul.</summary>
public sealed class PassPassage
{
    /// <summary>Identifiant technique.</summary>
    public long Id { get; set; }
    /// <summary>Société.</summary>
    public int OrganizationId { get; set; }
    /// <summary>Borne.</summary>
    public required string TerminalId { get; set; }
    /// <summary>Clé d'idempotence générée par la borne.</summary>
    public Guid EventId { get; set; }
    /// <summary>Titre authentique ; null si le code était illisible ou fabriqué, ou si la société ne connaît pas ce titre.</summary>
    public long? PassId { get; set; }
    /// <summary>Support présenté.</summary>
    public string? CredentialCode { get; set; }
    /// <summary>Feu vert.</summary>
    public bool Accepted { get; set; }
    /// <summary>Réponse de la borne (<see cref="PassPassageReasons"/>).</summary>
    public required string Reason { get; set; }
    /// <summary>Ligne.</summary>
    public required string LineCode { get; set; }
    /// <summary>Section de montée.</summary>
    public required string SectionCode { get; set; }
    /// <summary>Origine de la section.</summary>
    public required string SectionSource { get; set; }
    /// <summary>Version des listes de la borne.</summary>
    public long ListVersion { get; set; }
    /// <summary>Les listes de la borne avaient plus de 24 heures.</summary>
    public bool ListsStale { get; set; }
    /// <summary>Heure du passage, d'après la borne.</summary>
    public DateTimeOffset OccurredAt { get; set; }
    /// <summary>Journée de service.</summary>
    public DateOnly ServiceDay { get; set; }
    /// <summary>Réception.</summary>
    public DateTimeOffset ReceivedAt { get; set; }
    /// <summary>Remarque de la plateforme (<see cref="PassPassageFlags"/>), ou null.</summary>
    public string? Flag { get; set; }
}
