namespace Janus.Domain.Network;

/// <summary>
/// Nom arabe d'un nom français du référentiel (arrêt, produit, profil ou jour férié), en ajout seul : le dernier l'emporte. Il est
/// rattaché au <b>nom</b>, pas à l'objet : un arrêt cité par six lignes se traduit une fois, et un objet renommé perd sa traduction
/// plutôt que d'en montrer une fausse.
/// </summary>
public sealed class ArabicName
{
    /// <summary>Identifiant technique, croissant dans l'ordre d'écriture.</summary>
    public long Id { get; set; }
    /// <summary>Organisation propriétaire.</summary>
    public int OrganizationId { get; set; }
    /// <summary>Nom français, tel qu'il est écrit dans le référentiel.</summary>
    public required string Name { get; set; }
    /// <summary>Nom arabe ; null quand il est retiré.</summary>
    public string? Arabic { get; set; }
    /// <summary>Acteur authentifié.</summary>
    public required string CreatedBy { get; set; }
    /// <summary>Horodatage serveur.</summary>
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Règles des noms arabes.</summary>
public static class ArabicNameRules
{
    /// <summary>
    /// Normalise un nom arabe ; null s'il est vide, trop long, sans lettre arabe, ou s'il contient un caractère invisible. Les marques
    /// de sens d'écriture sont refusées : elles retourneraient le texte autour, et l'application isole déjà chaque nom.
    /// </summary>
    public static string? Normalize(string? name) =>
        NetworkCodes.NormalizeName(name) is { } trimmed && trimmed.Any(IsArabicLetter) && !trimmed.Any(IsInvisible) ? trimmed : null;

    /// <summary>Noms arabes en vigueur, par nom français.</summary>
    public static IReadOnlyDictionary<string, string> Current(IEnumerable<ArabicName> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        return names.GroupBy(n => n.Name, StringComparer.Ordinal)
            .Select(g => g.MaxBy(n => n.Id)!)
            .Where(n => n.Arabic is not null)
            .ToDictionary(n => n.Name, n => n.Arabic!, StringComparer.Ordinal);
    }

    private static bool IsArabicLetter(char c) => c is >= '\u0620' and <= '\u064A' or >= '\u0671' and <= '\u06D3';

    private static bool IsInvisible(char c) => char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format;
}
