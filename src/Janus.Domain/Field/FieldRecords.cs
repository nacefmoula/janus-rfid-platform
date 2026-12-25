namespace Janus.Domain.Field;

/// <summary>Contrôle d'une carte à bord. La carte n'est jamais écrite et aucun nom n'est lu.</summary>
public sealed class InspectionCheck
{
    /// <summary>Clé interne.</summary>
    public long Id { get; set; }
    /// <summary>Société.</summary>
    public int OrganizationId { get; set; }
    /// <summary>Clé d'idempotence générée par l'appareil du contrôleur.</summary>
    public Guid RequestId { get; set; }
    /// <summary>Contrôleur.</summary>
    public long AccountId { get; set; }
    /// <summary>Heure du contrôle.</summary>
    public DateTimeOffset CheckedAt { get; set; }
    /// <summary>Journée de service.</summary>
    public DateOnly ServiceDay { get; set; }
    /// <summary>Ligne contrôlée.</summary>
    public required string LineCode { get; set; }
    /// <summary>Section de montée.</summary>
    public required string SectionCode { get; set; }
    /// <summary>Carte présentée.</summary>
    public required string CardUid { get; set; }
    /// <summary>Voyageur en règle.</summary>
    public bool Accepted { get; set; }
    /// <summary>Motif, le même que celui d'une borne.</summary>
    public required string Reason { get; set; }
    /// <summary>Heure de réception d'un contrôle fait sans réseau ; null s'il a été reçu au moment même.</summary>
    public DateTimeOffset? ReceivedAt { get; set; }
    /// <summary>
    /// Comment le numéro a été obtenu (<see cref="InspectionSources"/>), d'après l'application ; null si elle ne le dit pas. Le serveur
    /// ne peut pas le vérifier : c'est un indice pour le responsable, pas une preuve.
    /// </summary>
    public string? Source { get; set; }
}

/// <summary>Façons d'obtenir le numéro d'une carte.</summary>
public static class InspectionSources
{
    /// <summary>Lu sans contact par le téléphone.</summary>
    public const string Reader = "READER";
    /// <summary>Tapé par le contrôleur.</summary>
    public const string Typed = "TYPED";
    /// <summary>Toutes les valeurs.</summary>
    public static IReadOnlyList<string> All { get; } = [Reader, Typed];
}

/// <summary>Nature d'un signalement du terrain.</summary>
public static class FieldReportCategories
{
    /// <summary>Constat dressé après un contrôle.</summary>
    public const string Offence = "OFFENCE";
    /// <summary>Panne ou incident.</summary>
    public const string Incident = "INCIDENT";
    /// <summary>Toutes les natures.</summary>
    public static IReadOnlyList<string> All { get; } = [Offence, Incident];
}

/// <summary>Motifs d'un signalement, par nature.</summary>
public static class FieldReportKinds
{
    /// <summary>Aucun titre valable.</summary>
    public const string NoValidTicket = "NO_VALID_TICKET";
    /// <summary>Titre d'une autre ligne.</summary>
    public const string WrongLine = "WRONG_LINE";
    /// <summary>Carte d'une autre personne.</summary>
    public const string OtherPerson = "OTHER_PERSON";
    /// <summary>Document du tarif réduit absent.</summary>
    public const string MissingDocument = "MISSING_DOCUMENT";
    /// <summary>Borne en panne.</summary>
    public const string EquipmentDown = "EQUIPMENT_DOWN";
    /// <summary>Borne abîmée.</summary>
    public const string EquipmentDamaged = "EQUIPMENT_DAMAGED";
    /// <summary>Écran illisible.</summary>
    public const string ScreenUnreadable = "SCREEN_UNREADABLE";
    /// <summary>Autre incident, décrit dans la note.</summary>
    public const string Other = "OTHER";

    private static readonly string[] Offences = [NoValidTicket, WrongLine, OtherPerson, MissingDocument];
    private static readonly string[] Incidents = [EquipmentDown, EquipmentDamaged, ScreenUnreadable, Other];

    /// <summary>Tous les motifs.</summary>
    public static IReadOnlyList<string> All { get; } = [.. Offences, .. Incidents];

    /// <summary>
    /// Motifs qui disent que la carte n'était pas en règle. Quand le serveur l'a jugée en règle, ils seraient faux ; les deux autres
    /// parlent de la personne et de son document, que lui ne voit pas.
    /// </summary>
    public static bool DeniesTheCard(string kind) => kind is NoValidTicket or WrongLine;

    /// <summary>Nature d'un motif ; null s'il est inconnu.</summary>
    public static string? CategoryOf(string? kind) =>
        Offences.Contains(kind, StringComparer.Ordinal) ? FieldReportCategories.Offence
        : Incidents.Contains(kind, StringComparer.Ordinal) ? FieldReportCategories.Incident
        : null;
}

/// <summary>Constat ou incident envoyé par un contrôleur au responsable.</summary>
public sealed class FieldReport
{
    /// <summary>Longueur maximale de la note.</summary>
    public const int NoteMaxLength = 300;

    /// <summary>Clé interne.</summary>
    public long Id { get; set; }
    /// <summary>Société.</summary>
    public int OrganizationId { get; set; }
    /// <summary>Clé d'idempotence générée par l'appareil.</summary>
    public Guid RequestId { get; set; }
    /// <summary>Contrôleur.</summary>
    public long AccountId { get; set; }
    /// <summary>Contrôle à l'origine d'un constat ; null pour un incident.</summary>
    public long? CheckId { get; set; }
    /// <summary>Contrôle d'un titre numérique à l'origine d'un constat, à la place de celui d'une carte.</summary>
    public long? PassCheckId { get; set; }
    /// <summary>Nature (<see cref="FieldReportCategories"/>).</summary>
    public required string Category { get; set; }
    /// <summary>Motif (<see cref="FieldReportKinds"/>).</summary>
    public required string Kind { get; set; }
    /// <summary>Ligne.</summary>
    public required string LineCode { get; set; }
    /// <summary>Section, si elle est connue.</summary>
    public string? SectionCode { get; set; }
    /// <summary>Note courte, sans nom de voyageur.</summary>
    public string? Note { get; set; }
    /// <summary>Journée de service.</summary>
    public DateOnly ServiceDay { get; set; }
    /// <summary>Heure d'envoi.</summary>
    public DateTimeOffset ReportedAt { get; set; }
    /// <summary>Heure de réception d'un signalement fait sans réseau ; null s'il a été reçu au moment même.</summary>
    public DateTimeOffset? ReceivedAt { get; set; }
    /// <summary>Identifiant du contrôleur au moment de l'envoi.</summary>
    public required string CreatedBy { get; set; }
}

/// <summary>Message du responsable à tous les contrôleurs de la société.</summary>
public sealed class FieldMessage
{
    /// <summary>Longueur maximale du texte.</summary>
    public const int TextMaxLength = 160;

    /// <summary>Clé interne.</summary>
    public long Id { get; set; }
    /// <summary>Société.</summary>
    public int OrganizationId { get; set; }
    /// <summary>Texte.</summary>
    public required string Text { get; set; }
    /// <summary>Auteur.</summary>
    public required string CreatedBy { get; set; }
    /// <summary>Heure d'envoi.</summary>
    public DateTimeOffset CreatedAt { get; set; }
}
