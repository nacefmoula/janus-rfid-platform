using System.Globalization;
using Janus.Domain.Network;

namespace Janus.Domain.Catalog;

/// <summary>
/// Natures de profil fixées par le code (ADR-010 §2.5, lot 7.1b). Une société crée ses propres profils rattachés à une
/// nature (par exemple <c>GRATUIT-MILITAIRE</c> de nature <see cref="Free"/>) ; la nature d'un profil ne change jamais.
/// </summary>
public static class ProfileNatures
{
    /// <summary>Civil : sans date de fin.</summary>
    public const string Civil = "CIVIL";
    /// <summary>Scolaire : jusqu'à la fin d'année réglée pour le profil.</summary>
    public const string School = "SCHOOL";
    /// <summary>Universitaire : jusqu'à la fin d'année réglée pour le profil.</summary>
    public const string University = "UNIVERSITY";
    /// <summary>Gratuité (militaires, personnes handicapées) : jusqu'à la fin du justificatif, au plus un an ; prix toujours 0.</summary>
    public const string Free = "FREE";

    /// <summary>Normalise une nature saisie ; null si elle est inconnue.</summary>
    public static string? Normalize(string? nature) => nature?.Trim().ToUpperInvariant() switch
    {
        Civil => Civil,
        School => School,
        University => University,
        Free => Free,
        _ => null
    };

    /// <summary>La nature se termine-t-elle à une fin d'année réglée par la société ?</summary>
    public static bool HasEndOfYear(string nature) => nature is School or University;
}

/// <summary>Statuts d'une version de profil (contrainte CK_ProfileVersions_Status).</summary>
public static class ProfileStatuses
{
    /// <summary>Profil attribuable et présent dans les grilles.</summary>
    public const string Active = "ACTIVE";
    /// <summary>Profil retiré : il ne peut plus figurer dans une grille de prix.</summary>
    public const string Inactive = "INACTIVE";

    /// <summary>Normalise un statut saisi ; null s'il est inconnu.</summary>
    public static string? Normalize(string? status) => status?.Trim().ToUpperInvariant() switch
    {
        Active => Active,
        Inactive => Inactive,
        _ => null
    };
}

/// <summary>Profil d'une organisation : identité et nature, immuables (table en ajout seul).</summary>
public sealed class Profile
{
    /// <summary>Identifiant technique.</summary>
    public int Id { get; set; }
    /// <summary>Organisation propriétaire.</summary>
    public int OrganizationId { get; set; }
    /// <summary>Code du profil (format <see cref="NetworkCodes"/>), unique dans l'organisation, inscrit sur la carte.</summary>
    public required string Code { get; set; }
    /// <summary>Nature (voir <see cref="ProfileNatures"/>), jamais modifiée.</summary>
    public required string Nature { get; set; }
    /// <summary>Acteur authentifié.</summary>
    public required string CreatedBy { get; set; }
    /// <summary>Horodatage serveur.</summary>
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Version datée d'un profil : nom, statut et fin d'année (scolaire et universitaire seulement).</summary>
public sealed class ProfileVersion : IDatedVersion
{
    /// <summary>Identifiant technique.</summary>
    public int Id { get; set; }
    /// <summary>Organisation propriétaire (celle du profil).</summary>
    public int OrganizationId { get; set; }
    /// <summary>Profil versionné.</summary>
    public int ProfileId { get; set; }
    /// <inheritdoc />
    public int Version { get; set; }
    /// <inheritdoc />
    public DateOnly EffectiveFrom { get; set; }
    /// <summary>Statut (voir <see cref="ProfileStatuses"/>).</summary>
    public required string Status { get; set; }
    /// <summary>Nom lisible.</summary>
    public required string Name { get; set; }
    /// <summary>Mois de la fin d'année (1 à 12), pour une nature scolaire ou universitaire.</summary>
    public int? EndOfYearMonth { get; set; }
    /// <summary>Jour de la fin d'année, pour une nature scolaire ou universitaire.</summary>
    public int? EndOfYearDay { get; set; }
    /// <summary>Motif obligatoire.</summary>
    public required string Reason { get; set; }
    /// <summary>Acteur authentifié.</summary>
    public required string CreatedBy { get; set; }
    /// <summary>Horodatage serveur.</summary>
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Fin d'année d'un profil scolaire ou universitaire : un jour et un mois qui existent chaque année.</summary>
/// <param name="Month">Mois, de 1 à 12.</param>
/// <param name="Day">Jour, valide pour ce mois dans une année non bissextile (le 29 février est refusé).</param>
public readonly record struct EndOfYear(int Month, int Day)
{
    /// <summary>Lit une fin d'année au format <c>MM-dd</c> (par exemple <c>06-30</c>) ; null si le format ou la date est invalide.</summary>
    public static EndOfYear? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)
            || !DateOnly.TryParseExact("2001-" + text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var probe))
            return null;
        return new EndOfYear(probe.Month, probe.Day);
    }

    /// <summary>Indique si le jour et le mois existent chaque année.</summary>
    public bool IsValid => Month is >= 1 and <= 12 && Day >= 1 && Day <= DateTime.DaysInMonth(2001, Month);

    /// <inheritdoc />
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Month:00}-{Day:00}");
}

/// <summary>Version de profil validée.</summary>
/// <param name="EffectiveFrom">Première journée de service.</param>
/// <param name="Status">Statut normalisé.</param>
/// <param name="Name">Nom normalisé.</param>
/// <param name="EndOfYear">Fin d'année (scolaire et universitaire seulement).</param>
public sealed record ValidProfileVersion(DateOnly EffectiveFrom, string Status, string Name, EndOfYear? EndOfYear);

/// <summary>Règles des profils (ADR-010 §2.5, lot 7.1b).</summary>
public static class ProfileRules
{
    /// <summary>
    /// Valide une version de profil. Une nature scolaire ou universitaire exige une fin d'année <c>MM-dd</c> (le 29 février
    /// est refusé : il n'existe pas chaque année) ; les autres natures n'en ont pas. Prise d'effet au plus tôt le lendemain.
    /// </summary>
    public static (ValidProfileVersion? Version, NetworkRefusal? Refusal) Validate(
        string nature, string? name, string? status, string? endOfYear, DateOnly? effectiveFrom, DateOnly today)
    {
        var normalizedName = NetworkCodes.NormalizeName(name);
        if (normalizedName is null)
            return Refuse("invalid_name", $"Profile name must be 1 to {JanusSchemaLimits.NetworkNameMaxLength} characters, without control characters.");
        var normalizedStatus = ProfileStatuses.Normalize(status ?? ProfileStatuses.Active);
        if (normalizedStatus is null)
            return Refuse("invalid_status", "Profile status must be ACTIVE or INACTIVE.");

        EndOfYear? end = null;
        if (ProfileNatures.HasEndOfYear(nature))
        {
            end = EndOfYear.Parse(endOfYear);
            if (end is null)
                return Refuse("invalid_end_of_year", "A school or university profile needs endOfYear 'MM-dd', a day that exists every year (not 02-29).");
        }
        else if (endOfYear is not null)
            return Refuse("invalid_end_of_year", "Only school and university profiles have an end of year.");

        if (effectiveFrom is not { } day)
            return Refuse("invalid_effective_from", "effectiveFrom (yyyy-MM-dd service day) is required.");
        if (!ReferentialChangeWindow.IsOpen(day, today))
            return Refuse("effective_from_too_early", "A profile version takes effect at the earliest on the next service day.");
        return (new ValidProfileVersion(day, normalizedStatus, normalizedName, end), null);
    }

    private static (ValidProfileVersion?, NetworkRefusal?) Refuse(string code, string message) => (null, new NetworkRefusal(code, message));
}

/// <summary>
/// Fin d'un profil attribué (ADR-010 §2.5, lot 7.1b ; utilisée à l'attribution au lot 7.1c). Toutes les dates sont des
/// journées de service, la fin est incluse.
/// </summary>
public static class ProfileEndRule
{
    /// <summary>
    /// Scolaire et universitaire : la première occurrence de la fin d'année <b>strictement après</b> la journée
    /// d'attribution. Une attribution le 30 juin avec une fin d'année au 30 juin va donc jusqu'au 30 juin suivant.
    /// </summary>
    public static DateOnly EndOfYearAfter(DateOnly attributionDay, EndOfYear endOfYear)
    {
        if (!endOfYear.IsValid)
            throw new ArgumentOutOfRangeException(nameof(endOfYear), endOfYear, "End of year must exist every year.");
        var candidate = new DateOnly(attributionDay.Year, endOfYear.Month, endOfYear.Day);
        return candidate > attributionDay ? candidate : candidate.AddYears(1);
    }

    /// <summary>
    /// Gratuité : la fin du justificatif, au plus la veille du premier anniversaire de l'attribution. L'anniversaire d'un
    /// 29 février est le 1er mars : la gratuité finit au plus tard le 28 février suivant.
    /// </summary>
    public static DateOnly FreeEnd(DateOnly attributionDay, DateOnly proofLastDay)
    {
        var anniversary = attributionDay is { Month: 2, Day: 29 }
            ? new DateOnly(attributionDay.Year + 1, 3, 1)
            : attributionDay.AddYears(1);
        var cap = anniversary.AddDays(-1);
        return proofLastDay < cap ? proofLastDay : cap;
    }

    /// <summary>Dernière journée du profil selon sa nature ; null pour un civil (sans fin).</summary>
    /// <exception cref="ArgumentException">Fin d'année absente pour une nature scolaire ou universitaire, ou justificatif absent pour une gratuité.</exception>
    public static DateOnly? LastServiceDay(string nature, DateOnly attributionDay, EndOfYear? endOfYear, DateOnly? proofLastDay) => nature switch
    {
        ProfileNatures.Civil => null,
        ProfileNatures.School or ProfileNatures.University => EndOfYearAfter(attributionDay,
            endOfYear ?? throw new ArgumentException("A school or university profile needs an end of year.", nameof(endOfYear))),
        ProfileNatures.Free => FreeEnd(attributionDay,
            proofLastDay ?? throw new ArgumentException("A free profile needs the last day of its proof.", nameof(proofLastDay))),
        _ => throw new ArgumentOutOfRangeException(nameof(nature), nature, "Unknown profile nature.")
    };
}
