namespace Janus.Domain.EdgeSync;

/// <summary>
/// Types d'anomalie détectés par la plateforme sur les passages remontés (ADR-009 §5).
/// Valeurs contractuelles (table <c>EdgeAnomalies</c>, label borné de la métrique
/// <c>janus_edge_anomalies_total</c>) : figées par test.
/// </summary>
public static class EdgeAnomalyTypes
{
    /// <summary>Trou dans le compteur de transactions de la carte (règlement, lot 6A.2).</summary>
    public const string CardCounterGap = "CARD_COUNTER_GAP";
    /// <summary>Compteur de la carte qui recule : vu par la borne (étape 2 bis) ou par la plateforme (deux écritures au même compteur, lot 6A.2).</summary>
    public const string CardCounterRewind = "CARD_COUNTER_REWIND";
    /// <summary>Sceau de transaction refusé par le SAM central : le passage n'entre pas en comptabilité.</summary>
    public const string CardMacInvalid = "CARD_MAC_INVALID";
    /// <summary>Solde de la carte différent du compte miroir (règlement, lot 6A.2).</summary>
    public const string MirrorMismatch = "MIRROR_MISMATCH";
    /// <summary>Horloge du véhicule au-delà de la tolérance : passage marqué, heure corrigée, débit conservé.</summary>
    public const string ClockSkew = "CLOCK_SKEW";
    /// <summary>Passage plus vieux que l'autonomie exigée (7 jours).</summary>
    public const string StaleEvent = "STALE_EVENT";
    /// <summary>Passage accepté avec une liste antérieure à l'opposition (lot 6B).</summary>
    public const string OpposedAtEventTime = "OPPOSED_AT_EVENT_TIME";
    /// <summary>Carte authentifiée et acceptée, absente de la base de l'organisation de la borne.</summary>
    public const string UnknownCardAccepted = "UNKNOWN_CARD_ACCEPTED";
    /// <summary>Passage décidé en mode dégradé (listes trop vieilles).</summary>
    public const string ListsStale = "LISTS_STALE";
    /// <summary>Trou dans la séquence du calculateur : passages possiblement perdus.</summary>
    public const string TerminalSequenceGap = "TERMINAL_SEQUENCE_GAP";
    /// <summary>Zone de montée par défaut de la ligne.</summary>
    public const string ZoneDefaulted = "ZONE_DEFAULTED";
    /// <summary>Aucun tarif dans la grille pour le passage : anomalie de configuration (décision du propriétaire du 7 décembre 2026).</summary>
    public const string FareNotFound = "FARE_NOT_FOUND";

    /// <summary>Toutes les valeurs, pour la cardinalité bornée des métriques.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        CardCounterGap, CardCounterRewind, CardMacInvalid, MirrorMismatch, ClockSkew, StaleEvent,
        OpposedAtEventTime, UnknownCardAccepted, ListsStale, TerminalSequenceGap, ZoneDefaulted, FareNotFound,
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
}
