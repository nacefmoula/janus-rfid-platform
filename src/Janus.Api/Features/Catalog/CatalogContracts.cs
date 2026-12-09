namespace Janus.Api.Features.Catalog;

/// <summary>Création d'un profil avec sa version 1.</summary>
/// <param name="Code">Code du profil (1 à 16 caractères : A-Z, 0-9, '-'), unique dans l'organisation.</param>
/// <param name="Nature">CIVIL, SCHOOL, UNIVERSITY ou FREE ; ne change jamais.</param>
/// <param name="Name">Nom lisible.</param>
/// <param name="EndOfYear">Fin d'année <c>MM-dd</c>, obligatoire pour SCHOOL et UNIVERSITY, absente sinon.</param>
/// <param name="EffectiveFrom">Première journée de service (yyyy-MM-dd), au plus tôt le lendemain.</param>
/// <param name="Reason">Motif obligatoire.</param>
public sealed record ProfileCreateRequest(string? Code, string? Nature, string? Name, string? EndOfYear, DateOnly? EffectiveFrom, string? Reason);

/// <summary>Publication d'une nouvelle version d'un profil.</summary>
/// <param name="BaseVersion">Dernière version connue du client (409 stale_version sinon).</param>
/// <param name="Name">Nom lisible.</param>
/// <param name="Status">ACTIVE (par défaut) ou INACTIVE.</param>
/// <param name="EndOfYear">Fin d'année <c>MM-dd</c> (SCHOOL et UNIVERSITY).</param>
/// <param name="EffectiveFrom">Première journée de service, au plus tôt le lendemain.</param>
/// <param name="Reason">Motif obligatoire.</param>
public sealed record ProfileVersionRequest(int? BaseVersion, string? Name, string? Status, string? EndOfYear, DateOnly? EffectiveFrom, string? Reason);

/// <summary>Version d'un profil.</summary>
public sealed record ProfileVersionDto(
    string ProfileCode,
    string OrganizationCode,
    string Nature,
    int Version,
    DateOnly EffectiveFrom,
    string Status,
    string Name,
    string? EndOfYear,
    string Reason,
    string CreatedBy,
    DateTimeOffset CreatedAt);

/// <summary>Profils en vigueur une journée de service.</summary>
public sealed record ProfilesInEffectDto(string OrganizationCode, DateOnly ServiceDay, IReadOnlyList<ProfileVersionDto> Profiles);

/// <summary>Ligne du périmètre d'un produit.</summary>
/// <param name="LineCode">Code de la ligne.</param>
/// <param name="SectionCodes">Sections couvertes ; absent ou vide = toutes les sections de la dernière version publiée.</param>
public sealed record PerimeterLineRequest(string? LineCode, IReadOnlyList<string?>? SectionCodes);

/// <summary>Création d'un produit (jamais modifié ensuite).</summary>
/// <param name="Code">Code du produit, unique dans l'organisation et jamais réutilisé.</param>
/// <param name="Name">Nom lisible.</param>
/// <param name="DurationDays">7, 30, 182 ou 365.</param>
/// <param name="Variant">ALL_DAYS (par défaut) ou SUNDAYS_AND_HOLIDAYS.</param>
/// <param name="WholeNetwork">Tout le réseau (sinon <paramref name="Lines"/>).</param>
/// <param name="Lines">Lignes et sections couvertes.</param>
/// <param name="Reason">Motif obligatoire.</param>
public sealed record ProductCreateRequest(string? Code, string? Name, int? DurationDays, string? Variant, bool? WholeNetwork, IReadOnlyList<PerimeterLineRequest>? Lines, string? Reason);

/// <summary>Ligne couverte par un produit.</summary>
public sealed record PerimeterLineDto(string LineCode, IReadOnlyList<string> SectionCodes);

/// <summary>Produit.</summary>
public sealed record ProductDto(
    string Code,
    string OrganizationCode,
    string Name,
    int DurationDays,
    string Variant,
    bool WholeNetwork,
    IReadOnlyList<PerimeterLineDto> Lines,
    string Reason,
    string CreatedBy,
    DateTimeOffset CreatedAt);

/// <summary>Prix proposé dans une grille.</summary>
public sealed record PriceRequest(string? ProductCode, string? ProfileCode, int? PriceMillimes);

/// <summary>Publication d'une grille de prix complète.</summary>
/// <param name="BaseVersion">Dernière version connue du client, 0 s'il n'existe encore aucune grille (409 stale_version sinon).</param>
/// <param name="EffectiveFrom">Première journée de service, au plus tôt le lendemain.</param>
/// <param name="NewCardFeeMillimes">Frais de nouvelle carte, de 0 à 1 000 000 millimes.</param>
/// <param name="Prices">Prix de chaque couple produit et profil vendu ; un couple absent n'est pas vendu.</param>
/// <param name="Reason">Motif obligatoire.</param>
public sealed record PriceGridRequest(int? BaseVersion, DateOnly? EffectiveFrom, int? NewCardFeeMillimes, IReadOnlyList<PriceRequest>? Prices, string? Reason);

/// <summary>Prix d'une grille.</summary>
public sealed record PriceDto(string ProductCode, string ProfileCode, int PriceMillimes);

/// <summary>Grille de prix.</summary>
public sealed record PriceGridDto(
    string OrganizationCode,
    int Version,
    DateOnly EffectiveFrom,
    int NewCardFeeMillimes,
    IReadOnlyList<PriceDto> Prices,
    string Reason,
    string CreatedBy,
    DateTimeOffset CreatedAt);
