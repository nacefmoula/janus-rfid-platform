namespace Janus.Api.Features.Field;

/// <summary>Contrôle demandé par un contrôleur.</summary>
/// <param name="RequestId">Clé d'idempotence générée par l'appareil.</param>
/// <param name="CardUid">Carte présentée : dans le corps, jamais dans l'adresse.</param>
/// <param name="LineCode">Ligne du véhicule.</param>
/// <param name="SectionCode">Section de montée.</param>
/// <param name="OccurredAt">Heure du contrôle, s'il a été fait sans réseau et part maintenant ; sinon absent.</param>
public sealed record InspectionCheckRequest(Guid RequestId, string? CardUid, string? LineCode, string? SectionCode, DateTimeOffset? OccurredAt = null);

/// <summary>Cartes bloquées de la société.</summary>
/// <param name="IssuedAt">Heure de la liste.</param>
/// <param name="Cards">Numéros des cartes.</param>
public sealed record BlockedCardsResponse(DateTimeOffset IssuedAt, IReadOnlyList<string> Cards);

/// <summary>Dernier passage accepté de la carte dans la journée.</summary>
public sealed record InspectionPassage(DateTimeOffset At, string LineCode, string SectionCode);

/// <summary>Réponse d'un contrôle. Aucun nom, aucun prix. La famille du tarif dit s'il faut demander un justificatif.</summary>
public sealed record InspectionCheckResponse(
    long Id, DateTimeOffset CheckedAt, string CardUid, string LineCode, string SectionCode, bool Accepted, string Reason,
    string? ProductName, DateOnly? LastServiceDay, string? ProfileName, string? ProfileNature, InspectionPassage? LastPassage);

/// <summary>Contrôle dans la journée du contrôleur.</summary>
public sealed record InspectionCheckView(long Id, DateTimeOffset CheckedAt, string CardEnd, string LineCode, string SectionCode, bool Accepted, string Reason, bool Reported);

/// <summary>Journée d'un contrôleur.</summary>
public sealed record InspectionDayResponse(DateOnly ServiceDay, int Checked, int Accepted, int Reports, IReadOnlyList<InspectionCheckView> Items);

/// <summary>Constat ou incident à envoyer.</summary>
/// <param name="RequestId">Clé d'idempotence générée par l'appareil.</param>
/// <param name="CheckId">Contrôle à l'origine d'un constat ; absent pour un incident.</param>
/// <param name="Kind">Motif.</param>
/// <param name="LineCode">Ligne.</param>
/// <param name="SectionCode">Section, si elle est connue.</param>
/// <param name="Note">Note courte, sans nom.</param>
/// <param name="OccurredAt">Heure du signalement, s'il a été fait sans réseau et part maintenant ; sinon absent.</param>
public sealed record FieldReportRequest(Guid RequestId, long? CheckId, string? Kind, string? LineCode, string? SectionCode, string? Note, DateTimeOffset? OccurredAt = null);

/// <summary>Signalement vu par le responsable.</summary>
public sealed record FieldReportView(long Id, string Category, string Kind, string LineCode, string? SectionCode, string? Note, DateTimeOffset ReportedAt, string CreatedBy, string? CardEnd);

/// <summary>Message à envoyer aux contrôleurs.</summary>
public sealed record FieldMessageRequest(string? Text);

/// <summary>Message du responsable.</summary>
public sealed record FieldMessageView(long Id, string Text, string CreatedBy, DateTimeOffset CreatedAt);

/// <summary>Contrôles d'une journée, par contrôleur.</summary>
public sealed record FieldActivityLine(string Login, string? DisplayName, int Checked, int Accepted, int Reports);

/// <summary>Activité du terrain dans la journée.</summary>
public sealed record FieldActivityResponse(DateOnly ServiceDay, IReadOnlyList<FieldActivityLine> Inspectors);
