namespace Janus.Api.Features.Network;

/// <summary>Section proposée dans une publication de ligne.</summary>
/// <param name="Code">Code de la section (1 à 16 caractères : A-Z, 0-9, '-'), unique dans la ligne.</param>
/// <param name="Name">Nom lisible (1 à 120 caractères).</param>
public sealed record SectionRequest(string? Code, string? Name);

/// <summary>Création d'une ligne avec sa version 1.</summary>
/// <param name="Code">Code de la ligne (1 à 16 caractères : A-Z, 0-9, '-'), unique dans l'organisation et jamais réutilisé.</param>
/// <param name="Name">Nom lisible.</param>
/// <param name="EffectiveFrom">Première journée de service (yyyy-MM-dd), au plus tôt le lendemain.</param>
/// <param name="Sections">Sections dans l'ordre de la ligne ; la première est la section par défaut.</param>
/// <param name="Reason">Motif obligatoire (1 à 256 caractères).</param>
/// <param name="Mode">Mode de transport : BUS, METRO ou TRAIN. Absent : BUS.</param>
/// <param name="Color">Couleur #RRGGBB. Absente : couleur par défaut.</param>
public sealed record LineCreateRequest(string? Code, string? Name, DateOnly? EffectiveFrom, IReadOnlyList<SectionRequest>? Sections, string? Reason,
    string? Mode = null, string? Color = null);

/// <summary>Publication d'une nouvelle version d'une ligne.</summary>
/// <param name="BaseVersion">Dernière version connue du client : si une autre version a été publiée depuis, la publication est refusée (409 stale_version).</param>
/// <param name="Name">Nom lisible.</param>
/// <param name="Status">ACTIVE (par défaut, au moins une section) ou INACTIVE (aucune section).</param>
/// <param name="EffectiveFrom">Première journée de service (yyyy-MM-dd), au plus tôt le lendemain.</param>
/// <param name="Sections">Liste complète des sections de la version, dans l'ordre de la ligne.</param>
/// <param name="Reason">Motif obligatoire (1 à 256 caractères).</param>
/// <param name="Mode">Mode de transport : BUS, METRO ou TRAIN. Absent : celui de la version précédente.</param>
/// <param name="Color">Couleur #RRGGBB. Absente : celle de la version précédente.</param>
public sealed record LineVersionRequest(int? BaseVersion, string? Name, string? Status, DateOnly? EffectiveFrom, IReadOnlyList<SectionRequest>? Sections, string? Reason,
    string? Mode = null, string? Color = null);

/// <summary>Section d'une version de ligne.</summary>
public sealed record SectionDto(int Position, string Code, string Name);

/// <summary>Version d'une ligne.</summary>
public sealed record LineVersionDto(
    string LineCode,
    string OrganizationCode,
    int Version,
    DateOnly EffectiveFrom,
    string Status,
    string Name,
    string Mode,
    string Color,
    string? DefaultSectionCode,
    IReadOnlyList<SectionDto> Sections,
    string Reason,
    string CreatedBy,
    DateTimeOffset CreatedAt);

/// <summary>Lignes en vigueur une journée de service.</summary>
public sealed record LinesInEffectDto(string OrganizationCode, DateOnly ServiceDay, IReadOnlyList<LineVersionDto> Lines);

/// <summary>Ajout d'un jour férié.</summary>
/// <param name="Day">Journée de service (yyyy-MM-dd), au plus tôt le lendemain.</param>
/// <param name="Name">Nom du jour férié (1 à 120 caractères).</param>
/// <param name="Reason">Motif obligatoire (1 à 256 caractères).</param>
public sealed record HolidayAddRequest(DateOnly? Day, string? Name, string? Reason);

/// <summary>Déplacement d'un jour férié (date lunaire confirmée tardivement).</summary>
/// <param name="To">Nouvelle journée (yyyy-MM-dd), au plus tôt le lendemain.</param>
/// <param name="Reason">Motif obligatoire (1 à 256 caractères).</param>
public sealed record HolidayMoveRequest(DateOnly? To, string? Reason);

/// <summary>Retrait d'un jour férié.</summary>
/// <param name="Reason">Motif obligatoire (1 à 256 caractères).</param>
public sealed record HolidayRemoveRequest(string? Reason);

/// <summary>Jour férié en vigueur.</summary>
public sealed record HolidayDto(DateOnly Day, string Name);

/// <summary>Calendrier des jours fériés en vigueur.</summary>
public sealed record HolidayCalendarDto(string OrganizationCode, DateOnly? From, DateOnly? To, IReadOnlyList<HolidayDto> Holidays);

/// <summary>Événement du journal des jours fériés.</summary>
public sealed record HolidayEventDto(long Id, DateOnly Day, string Action, string Name, DateOnly? MovedFrom, string Reason, string CreatedBy, DateTimeOffset CreatedAt);
