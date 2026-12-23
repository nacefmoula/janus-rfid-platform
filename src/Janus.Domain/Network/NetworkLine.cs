namespace Janus.Domain.Network;

/// <summary>
/// Ligne du réseau d'une organisation (lot 7.1a). Seule l'identité est ici ; le nom, le statut et les sections sont
/// portés par des <see cref="NetworkLineVersion"/> datées. Table en ajout seul : rien n'y est jamais modifié.
/// </summary>
public sealed class NetworkLine
{
    /// <summary>Identifiant technique.</summary>
    public int Id { get; set; }
    /// <summary>Organisation propriétaire.</summary>
    public int OrganizationId { get; set; }
    /// <summary>Code de la ligne (voir <see cref="NetworkCodes"/>), unique dans l'organisation.</summary>
    public required string Code { get; set; }
    /// <summary>Acteur authentifié qui a créé la ligne.</summary>
    public required string CreatedBy { get; set; }
    /// <summary>Horodatage serveur de création.</summary>
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Statuts d'une version de ligne (valeurs stockées, contrainte CK_NetworkLineVersions_Status).</summary>
public static class LineStatuses
{
    /// <summary>Ligne exploitée : au moins une section.</summary>
    public const string Active = "ACTIVE";
    /// <summary>Ligne désactivée : aucune section.</summary>
    public const string Inactive = "INACTIVE";

    /// <summary>Normalise un statut saisi ; null s'il est inconnu.</summary>
    public static string? Normalize(string? status) => status?.Trim().ToUpperInvariant() switch
    {
        Active => Active,
        Inactive => Inactive,
        _ => null
    };
}

/// <summary>Modes de transport d'une ligne (valeurs stockées, contrainte CK_NetworkLineVersions_Mode).</summary>
public static class TransportModes
{
    /// <summary>Autobus.</summary>
    public const string Bus = "BUS";
    /// <summary>Métro léger ou tramway.</summary>
    public const string Metro = "METRO";
    /// <summary>Train de banlieue.</summary>
    public const string Train = "TRAIN";

    /// <summary>Normalise un mode saisi ; null s'il est inconnu.</summary>
    public static string? Normalize(string? mode) => mode?.Trim().ToUpperInvariant() switch
    {
        Bus => Bus,
        Metro => Metro,
        Train => Train,
        _ => null
    };
}

/// <summary>Couleur d'une ligne sur les plans et les écrans, au format <c>#RRGGBB</c>.</summary>
public static partial class LineColors
{
    /// <summary>Couleur d'une ligne dont la société n'a choisi aucune couleur.</summary>
    public const string Default = "#3346A8";

    /// <summary>Même règle, pour la contrainte CK_NetworkLineVersions_Color.</summary>
    public const string SqlPattern = "^#[0-9A-F]{6}$";

    /// <summary>Normalise une couleur saisie ; null si elle n'est pas au format <c>#RRGGBB</c>.</summary>
    public static string? Normalize(string? color)
    {
        var normalized = color?.Trim().ToUpperInvariant();
        return normalized is not null && Pattern().IsMatch(normalized) ? normalized : null;
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"\A#[0-9A-F]{6}\z", System.Text.RegularExpressions.RegexOptions.CultureInvariant)]
    private static partial System.Text.RegularExpressions.Regex Pattern();
}

/// <summary>
/// Version d'une ligne : nom, mode, couleur, statut et liste ordonnée des sections, en vigueur à partir d'une journée de service.
/// Une version n'est jamais modifiée ; une correction est une nouvelle version (ADR-010 §10.1, lot 7.1a).
/// </summary>
public sealed class NetworkLineVersion : IDatedVersion
{
    /// <summary>Identifiant technique.</summary>
    public int Id { get; set; }
    /// <summary>Organisation propriétaire (celle de la ligne).</summary>
    public int OrganizationId { get; set; }
    /// <summary>Ligne versionnée.</summary>
    public int LineId { get; set; }
    /// <summary>Numéro de version, à partir de 1, continu par ligne.</summary>
    public int Version { get; set; }
    /// <summary>Première journée de service où la version s'applique.</summary>
    public DateOnly EffectiveFrom { get; set; }
    /// <summary>Statut (voir <see cref="LineStatuses"/>).</summary>
    public required string Status { get; set; }
    /// <summary>Nom lisible de la ligne.</summary>
    public required string Name { get; set; }
    /// <summary>Mode de transport (voir <see cref="TransportModes"/>).</summary>
    public string Mode { get; set; } = TransportModes.Bus;
    /// <summary>Couleur de la ligne (voir <see cref="LineColors"/>).</summary>
    public string Color { get; set; } = LineColors.Default;
    /// <summary>Motif obligatoire de la publication.</summary>
    public required string Reason { get; set; }
    /// <summary>Acteur authentifié qui a publié la version.</summary>
    public required string CreatedBy { get; set; }
    /// <summary>Horodatage serveur de publication.</summary>
    public DateTimeOffset CreatedAt { get; set; }
    /// <summary>Sections de la version, par position croissante.</summary>
    public ICollection<NetworkSection> Sections { get; } = new List<NetworkSection>();
}

/// <summary>
/// Section d'une version de ligne. La section en position 1 est la section par défaut de la ligne : celle que la borne
/// applique quand elle ne connaît pas la section courante (anomalie <c>SECTION_DEFAULTED</c>).
/// </summary>
public sealed class NetworkSection
{
    /// <summary>Identifiant technique.</summary>
    public long Id { get; set; }
    /// <summary>Organisation propriétaire (celle de la version).</summary>
    public int OrganizationId { get; set; }
    /// <summary>Version de ligne.</summary>
    public int LineVersionId { get; set; }
    /// <summary>Position dans la ligne, à partir de 1.</summary>
    public int Position { get; set; }
    /// <summary>Code de la section (voir <see cref="NetworkCodes"/>), unique dans la ligne.</summary>
    public required string Code { get; set; }
    /// <summary>Nom lisible (par exemple l'arrêt qui ouvre la section).</summary>
    public required string Name { get; set; }
}
