namespace Janus.Domain.Network;

/// <summary>Refus d'une modification du référentiel : code stable (renvoyé par l'API) et message.</summary>
/// <param name="Code">Code d'erreur contractuel.</param>
/// <param name="Message">Explication lisible.</param>
public sealed record NetworkRefusal(string Code, string Message);

/// <summary>Section proposée dans une publication de ligne, avant validation.</summary>
/// <param name="Code">Code saisi.</param>
/// <param name="Name">Nom saisi.</param>
public sealed record SectionDraft(string? Code, string? Name);

/// <summary>Version de ligne validée, prête à être enregistrée.</summary>
/// <param name="EffectiveFrom">Première journée de service.</param>
/// <param name="Status">Statut normalisé.</param>
/// <param name="Name">Nom normalisé.</param>
/// <param name="Sections">Sections normalisées, dans l'ordre de la ligne.</param>
public sealed record ValidLineVersion(DateOnly EffectiveFrom, string Status, string Name, IReadOnlyList<(string Code, string Name)> Sections);

/// <summary>
/// Fenêtre de modification du référentiel (lot 7.1a) : une modification ne touche que des journées de service qui n'ont
/// pas commencé. Le plus tôt possible est donc le lendemain de la journée en cours : les passages de la journée en cours
/// (et des précédentes) restent jugés avec le référentiel qui était en vigueur.
/// </summary>
public static class ReferentialChangeWindow
{
    /// <summary>La journée <paramref name="serviceDay"/> peut-elle encore être modifiée alors que la journée en cours est <paramref name="today"/> ?</summary>
    public static bool IsOpen(DateOnly serviceDay, DateOnly today) => serviceDay > today;
}

/// <summary>Règles de publication d'une version de ligne (ADR-010 §2.2 et §10.1, lot 7.1a).</summary>
public static class LineVersionRules
{
    /// <summary>Nombre maximal de sections d'une ligne.</summary>
    public const int MaxSectionsPerLine = 64;

    /// <summary>Code d'erreur : la version de base ne correspond plus à la dernière version publiée.</summary>
    public const string StaleVersion = "stale_version";

    /// <summary>
    /// Valide une version de ligne. Une ligne active a au moins une section ; une ligne inactive n'en a aucune. Les codes de
    /// section sont uniques dans la version. La journée d'effet est au plus tôt le lendemain de <paramref name="today"/>.
    /// </summary>
    /// <returns>La version normalisée, ou le refus.</returns>
    public static (ValidLineVersion? Version, NetworkRefusal? Refusal) Validate(
        string? name, string? status, DateOnly? effectiveFrom, IReadOnlyList<SectionDraft>? sections, DateOnly today)
    {
        var normalizedName = NetworkCodes.NormalizeName(name);
        if (normalizedName is null)
            return Refuse("invalid_name", $"Line name must be 1 to {JanusSchemaLimits.NetworkNameMaxLength} characters, without control characters.");

        var normalizedStatus = LineStatuses.Normalize(status ?? LineStatuses.Active);
        if (normalizedStatus is null)
            return Refuse("invalid_status", "Line status must be ACTIVE or INACTIVE.");

        if (effectiveFrom is not { } day)
            return Refuse("invalid_effective_from", "effectiveFrom (yyyy-MM-dd service day) is required.");
        if (!ReferentialChangeWindow.IsOpen(day, today))
            return Refuse("effective_from_too_early", "A line version takes effect at the earliest on the next service day.");

        sections ??= [];
        if (normalizedStatus == LineStatuses.Inactive)
        {
            if (sections.Count != 0)
                return Refuse("invalid_sections", "An inactive line version has no section.");
            return (new ValidLineVersion(day, normalizedStatus, normalizedName, []), null);
        }

        if (sections.Count == 0 || sections.Count > MaxSectionsPerLine)
            return Refuse("invalid_sections", $"An active line has 1 to {MaxSectionsPerLine} sections.");

        var valid = new List<(string Code, string Name)>(sections.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var section in sections)
        {
            var code = NetworkCodes.Normalize(section?.Code);
            if (!NetworkCodes.IsValid(code))
                return Refuse("invalid_section_code", $"Section code must be 1 to {JanusSchemaLimits.NetworkCodeMaxLength} characters: A-Z, 0-9 and '-', starting with a letter or digit.");
            var sectionName = NetworkCodes.NormalizeName(section!.Name);
            if (sectionName is null)
                return Refuse("invalid_section_name", $"Section name must be 1 to {JanusSchemaLimits.NetworkNameMaxLength} characters, without control characters.");
            if (!seen.Add(code!))
                return Refuse("duplicate_section_code", $"Section code '{code}' appears twice in the line.");
            valid.Add((code!, sectionName));
        }
        return (new ValidLineVersion(day, normalizedStatus, normalizedName, valid), null);
    }

    /// <summary>
    /// Version en vigueur une journée de service donnée : parmi les versions déjà entrées en vigueur ce jour-là, la dernière
    /// publiée. Une publication décrit donc la ligne à partir de sa journée d'effet et remplace toute version publiée avant
    /// elle, y compris une version future pas encore entrée en vigueur (correction d'une modification planifiée). Les
    /// journées passées ne changent jamais : une publication prend effet au plus tôt le lendemain. Null si la ligne
    /// n'est pas encore en vigueur.
    /// </summary>
    public static NetworkLineVersion? InEffect(IEnumerable<NetworkLineVersion> versions, DateOnly serviceDay)
    {
        ArgumentNullException.ThrowIfNull(versions);
        return versions
            .Where(v => v.EffectiveFrom <= serviceDay)
            .MaxBy(v => v.Version);
    }

    /// <summary>Section par défaut d'une version : la première de la ligne ; null pour une ligne inactive.</summary>
    public static NetworkSection? DefaultSection(NetworkLineVersion version)
    {
        ArgumentNullException.ThrowIfNull(version);
        return version.Sections.OrderBy(s => s.Position).FirstOrDefault();
    }

    private static (ValidLineVersion?, NetworkRefusal?) Refuse(string code, string message) => (null, new NetworkRefusal(code, message));
}
