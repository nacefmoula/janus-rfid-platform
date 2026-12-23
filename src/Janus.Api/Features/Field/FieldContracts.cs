namespace Janus.Api.Features.Field;

/// <summary>Contrôle demandé par un contrôleur.</summary>
/// <param name="RequestId">Clé d'idempotence générée par l'appareil.</param>
/// <param name="CardUid">Carte présentée : dans le corps, jamais dans l'adresse.</param>
/// <param name="LineCode">Ligne du véhicule.</param>
/// <param name="SectionCode">Section de montée.</param>
public sealed record InspectionCheckRequest(Guid RequestId, string? CardUid, string? LineCode, string? SectionCode);

/// <summary>Dernier passage accepté de la carte dans la journée.</summary>
public sealed record InspectionPassage(DateTimeOffset At, string LineCode, string SectionCode);

/// <summary>Réponse d'un contrôle. Aucun nom, aucun prix.</summary>
public sealed record InspectionCheckResponse(
    long Id, DateTimeOffset CheckedAt, string CardUid, string LineCode, string SectionCode, bool Accepted, string Reason,
    string? ProductName, DateOnly? LastServiceDay, string? ProfileName, InspectionPassage? LastPassage);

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
public sealed record FieldReportRequest(Guid RequestId, long? CheckId, string? Kind, string? LineCode, string? SectionCode, string? Note);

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
