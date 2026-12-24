namespace Janus.Domain.EdgeSync;

/// <summary>
/// Types d'anomalie détectés par la plateforme sur les passages remontés (ADR-009 §5, ADR-010 §7.1).
/// Valeurs contractuelles (table <c>EdgeAnomalies</c>, label borné de la métrique
/// <c>janus_edge_anomalies_total</c>) : figées par test. <see cref="MirrorMismatch"/>, <see cref="ZoneDefaulted"/>
/// et <see cref="FareNotFound"/> ne sont plus levées depuis le lot 7.0b (plus de porte-monnaie ni de zone) :
/// elles restent valides pour l'historique v1, qui reste lisible et filtrable.
/// </summary>
public static class EdgeAnomalyTypes
{
    /// <summary>Trou dans le compteur de transactions de la carte (règlement, lot 6A.2).</summary>
    public const string CardCounterGap = "CARD_COUNTER_GAP";
    /// <summary>Compteur de la carte qui recule : vu par la borne (étape 2 bis) ou par la plateforme (deux écritures au même compteur, lot 6A.2).</summary>
    public const string CardCounterRewind = "CARD_COUNTER_REWIND";
    /// <summary>Sceau de transaction refusé par le SAM central : le passage n'entre pas en comptabilité.</summary>
    public const string CardMacInvalid = "CARD_MAC_INVALID";
    /// <summary>Historique v1 : solde de la carte différent du compte miroir (règlement du lot 6A.2).</summary>
    public const string MirrorMismatch = "MIRROR_MISMATCH";
    /// <summary>Horloge du véhicule au-delà de la tolérance : passage marqué, heure corrigée, débit conservé.</summary>
    public const string ClockSkew = "CLOCK_SKEW";
    /// <summary>Passage plus vieux que l'autonomie exigée (7 jours).</summary>
    public const string StaleEvent = "STALE_EVENT";
    /// <summary>
    /// Passage accepté d'une carte déjà déclarée perdue ou volée à l'heure du passage : la liste d'opposition n'avait pas
    /// encore atteint la borne (levée depuis le lot 7.2b-2, décision H13 ; mesure de la fenêtre de risque).
    /// </summary>
    public const string OpposedAtEventTime = "OPPOSED_AT_EVENT_TIME";
    /// <summary>Carte authentifiée et acceptée, absente de la base de l'organisation de la borne.</summary>
    public const string UnknownCardAccepted = "UNKNOWN_CARD_ACCEPTED";
    /// <summary>Passage décidé en mode dégradé (listes trop vieilles).</summary>
    public const string ListsStale = "LISTS_STALE";
    /// <summary>Trou dans la séquence du calculateur : passages possiblement perdus.</summary>
    public const string TerminalSequenceGap = "TERMINAL_SEQUENCE_GAP";
    /// <summary>Historique v1 : zone de montée par défaut de la ligne.</summary>
    public const string ZoneDefaulted = "ZONE_DEFAULTED";
    /// <summary>Historique v1 : aucun tarif dans la grille pour le passage (décision du propriétaire du 7 décembre 2026).</summary>
    public const string FareNotFound = "FARE_NOT_FOUND";
    /// <summary>Sceau d'environnement ou de contrat refusé par la borne : donnée modifiée ou copiée d'une autre carte (étape 1).</summary>
    public const string CardDataInvalid = "CARD_DATA_INVALID";
    /// <summary>
    /// Journée de service déclarée par la borne différente de celle que la plateforme calcule depuis l'heure du
    /// passage (fuseau ou heure de fin mal réglés sur la borne) : la valeur de la plateforme est conservée.
    /// </summary>
    public const string ServiceDayMismatch = "SERVICE_DAY_MISMATCH";
    /// <summary>Section de montée par défaut de la ligne (ni GPS ni pupitre).</summary>
    public const string SectionDefaulted = "SECTION_DEFAULTED";
    /// <summary>
    /// Passage sur un abonnement dont la vente (guichet et numéro inscrits sur la carte) n'est toujours pas reçue
    /// 7 jours après le premier passage qui la cite (lot 7.2a, décision G12) : contrat écrit hors du journal signé.
    /// </summary>
    public const string ContractWithoutSale = "CONTRACT_WITHOUT_SALE";

    /// <summary>Toutes les valeurs, pour la cardinalité bornée des métriques.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        CardCounterGap, CardCounterRewind, CardMacInvalid, MirrorMismatch, ClockSkew, StaleEvent,
        OpposedAtEventTime, UnknownCardAccepted, ListsStale, TerminalSequenceGap, ZoneDefaulted, FareNotFound,
        CardDataInvalid, ServiceDayMismatch, SectionDefaulted, ContractWithoutSale,
    ];
}

/// <summary>Résultat d'un événement d'un lot remonté (ADR-006 §2.3, adapté par l'ADR-009 §4.1). Valeurs contractuelles.</summary>
public static class EdgeEventResults
{
    /// <summary>Nouvel événement enregistré sans anomalie.</summary>
    public const string Recorded = "RECORDED";
    /// <summary>Événement déjà enregistré, à l'identique : aucun effet.</summary>
    public const string Duplicate = "DUPLICATE";
    /// <summary>Même eventId, mais contenu ou décision différents : aucun effet.</summary>
    public const string Conflict = "CONFLICT";
    /// <summary>Enregistré, avec au moins une anomalie.</summary>
    public const string Anomaly = "ANOMALY";
    /// <summary>Événement mal formé ou pas encore terminé : rien n'est enregistré, la borne le garde.</summary>
    public const string Invalid = "INVALID";

    /// <summary>Résultat prévu par le contrat ? Une borne n'efface jamais un passage sur la foi d'un autre.</summary>
    public static bool IsKnown(string? result) => result is Recorded or Duplicate or Conflict or Anomaly or Invalid;
}

/// <summary>
/// Contrat sans vente (lot 7.2a, décision G12) : un passage cite une vente que la plateforme n'a pas reçue. Le guichet a
/// pu être hors réseau : l'anomalie n'est levée que 7 jours après le premier passage qui cite cette vente, comme le délai
/// d'un trou de compteurs.
/// </summary>
public static class ContractWithoutSaleRule
{
    /// <summary>Attente d'une vente citée avant de lever l'anomalie.</summary>
    public static readonly TimeSpan Deadline = TimeSpan.FromDays(7);

    /// <summary>L'anomalie est-elle due ? Oui dès que 7 jours se sont écoulés depuis la réception du premier passage.</summary>
    public static bool IsDue(DateTimeOffset firstPassageReceivedAt, DateTimeOffset now) => now - firstPassageReceivedAt >= Deadline;

    /// <summary>Dernière réception d'un premier passage dont l'anomalie est due à <paramref name="now"/>.</summary>
    public static DateTimeOffset Cutoff(DateTimeOffset now) => now - Deadline;
}
