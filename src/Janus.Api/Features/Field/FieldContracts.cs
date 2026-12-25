namespace Janus.Api.Features.Field;

/// <summary>Contrôle demandé par un contrôleur.</summary>
/// <param name="RequestId">Clé d'idempotence générée par l'appareil.</param>
/// <param name="CardUid">Carte présentée : dans le corps, jamais dans l'adresse.</param>
/// <param name="LineCode">Ligne du véhicule.</param>
/// <param name="SectionCode">Section de montée.</param>
/// <param name="OccurredAt">Heure du contrôle, s'il a été fait sans réseau et part maintenant ; sinon absent.</param>
/// <param name="Deferred">L'application dit que le contrôle a été fait sans réseau, même si son heure est toute proche.</param>
/// <param name="Source">Numéro lu ou tapé (<see cref="Janus.Domain.Field.InspectionSources"/>).</param>
public sealed record InspectionCheckRequest(
    Guid RequestId, string? CardUid, string? LineCode, string? SectionCode, DateTimeOffset? OccurredAt = null, bool Deferred = false, string? Source = null);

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
public sealed record InspectionCheckView(long Id, DateTimeOffset CheckedAt, string CardEnd, string LineCode, string SectionCode, bool Accepted, string Reason, bool Reported, long? PassId = null);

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
/// <param name="Deferred">L'application dit que le signalement a été fait sans réseau.</param>
/// <param name="PassCheckId">Contrôle d'un titre numérique, à la place de celui d'une carte.</param>
public sealed record FieldReportRequest(
    Guid RequestId, long? CheckId, string? Kind, string? LineCode, string? SectionCode, string? Note, DateTimeOffset? OccurredAt = null, bool Deferred = false, long? PassCheckId = null);

/// <summary>Contrôle à l'origine d'un constat, tel que le responsable doit le voir avant de décider.</summary>
/// <param name="CardEnd">Fin du numéro de la carte.</param>
/// <param name="CheckedAt">Heure du contrôle, d'après le téléphone s'il a été envoyé plus tard.</param>
/// <param name="ReceivedAt">Heure de réception, s'il a été envoyé plus tard.</param>
/// <param name="Accepted">Réponse du serveur.</param>
/// <param name="Reason">Motif de cette réponse.</param>
/// <param name="Source">Numéro lu ou tapé, d'après l'application.</param>
/// <param name="Contradicted">Un autre contrôle de la même carte, le même jour, a reçu la réponse contraire.</param>
/// <param name="PassId">Titre numérique contrôlé, à la place d'une carte ; 0 si le code était faux ou illisible.</param>
public sealed record ReportedCheckView(string CardEnd, DateTimeOffset CheckedAt, DateTimeOffset? ReceivedAt, bool Accepted, string Reason, string? Source, bool Contradicted, long? PassId = null);

/// <summary>Signalement vu par le responsable.</summary>
/// <param name="Id">Numéro.</param>
/// <param name="Category">Constat ou incident.</param>
/// <param name="Kind">Motif.</param>
/// <param name="LineCode">Ligne.</param>
/// <param name="SectionCode">Section, si elle est connue.</param>
/// <param name="Note">Note courte.</param>
/// <param name="ReportedAt">Heure du signalement, d'après le téléphone s'il a été envoyé plus tard.</param>
/// <param name="ReceivedAt">Heure de réception, s'il a été envoyé plus tard.</param>
/// <param name="CreatedBy">Contrôleur.</param>
/// <param name="Check">Contrôle d'un constat ; absent pour un incident.</param>
public sealed record FieldReportView(
    long Id, string Category, string Kind, string LineCode, string? SectionCode, string? Note, DateTimeOffset ReportedAt, DateTimeOffset? ReceivedAt, string CreatedBy, ReportedCheckView? Check);

/// <summary>Message à envoyer aux contrôleurs.</summary>
public sealed record FieldMessageRequest(string? Text);

/// <summary>Message du responsable.</summary>
/// <param name="AuthorName">Nom de la personne, si son compte en a un.</param>
public sealed record FieldMessageView(long Id, string Text, string CreatedBy, string? AuthorName, DateTimeOffset CreatedAt);

/// <summary>Contrôles d'une journée, par contrôleur.</summary>
public sealed record FieldActivityLine(string Login, string? DisplayName, int Checked, int Accepted, int Reports);

/// <summary>Activité du terrain dans la journée.</summary>
public sealed record FieldActivityResponse(DateOnly ServiceDay, IReadOnlyList<FieldActivityLine> Inspectors);
