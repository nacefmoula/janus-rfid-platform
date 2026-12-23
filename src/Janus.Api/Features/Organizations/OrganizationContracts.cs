namespace Janus.Api.Features.Organizations;

/// <summary>Création d'une organisation cliente.</summary>
/// <param name="Code">Code public unique (majuscules, chiffres, tirets ; 2 à 32 caractères).</param>
/// <param name="Name">Nom lisible (1 à 120 caractères).</param>
public sealed record OrganizationCreateRequest(string? Code, string? Name);

/// <summary>Vue d'une organisation.</summary>
public sealed record OrganizationDto(string Code, string Name, string Status, DateTimeOffset CreatedAt);

/// <summary>Suspension (<c>Suspended</c>) ou reprise (<c>Active</c>) d'une organisation.</summary>
public sealed record OrganizationStatusRequest(string? Status, string? Reason);

/// <summary>Dernière décision sur une organisation.</summary>
public sealed record PlatformStatusChange(DateTimeOffset At, string By, string Reason);

/// <summary>Organisation vue par l'administrateur de la plateforme : des comptages, aucun nom de personne et aucun montant.</summary>
public sealed record PlatformOrganization(
    string Code, string Name, string Status, DateTimeOffset CreatedAt, int Cards, int Terminals, int Counters, int Accounts, int PassagesToday, int SalesToday, PlatformStatusChange? LastChange);

/// <summary>Version de clé rencontrée sur les cartes.</summary>
/// <param name="Version">Version écrite dans la carte.</param>
/// <param name="Cards">Cartes écrites à un guichet avec cette version.</param>
/// <param name="Passages">Passages scellés avec cette version pendant les derniers jours.</param>
/// <param name="FirstUsedAt">Première vente.</param>
/// <param name="LastUsedAt">Dernière preuve reçue.</param>
public sealed record PlatformKeyVersion(short Version, int Cards, int Passages, DateTimeOffset? FirstUsedAt, DateTimeOffset? LastUsedAt);

/// <summary>Équipements en service, par version de logiciel ; <c>Version</c> est null tant que l'équipement n'en a pas annoncé.</summary>
public sealed record PlatformSoftware(string EquipmentType, string? Version, int Equipment, DateTimeOffset? LastSeenAt);

/// <summary>État de la plateforme.</summary>
public sealed record PlatformOverview(
    DateTimeOffset CheckedAt, DateOnly ServiceDay, IReadOnlyList<PlatformOrganization> Organizations, IReadOnlyList<PlatformKeyVersion> Keys, IReadOnlyList<PlatformSoftware> Software);
