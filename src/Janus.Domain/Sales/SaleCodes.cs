namespace Janus.Domain.Sales;

/// <summary>
/// Types de vente au guichet (lot 7.2a, ADR-010 §2.7, décision G5). Valeurs contractuelles : journal signé, contrainte
/// <c>CK_Sales_Type</c> et label borné de la métrique <c>janus_sales_total</c>.
/// </summary>
public static class SaleTypes
{
    /// <summary>Abonnement écrit sur la carte (une gratuité est vendue à 0).</summary>
    public const string Subscription = "SUBSCRIPTION";
    /// <summary>Émission d'une carte personnalisée (profil, fin de carte). La première carte est sans frais.</summary>
    public const string CardIssue = "CARD_ISSUE";
    /// <summary>Renouvellement du profil inscrit sur la carte (nouvelle fin de profil), sans frais.</summary>
    public const string ProfileRenewal = "PROFILE_RENEWAL";
    /// <summary>Abonnement reconstitué sur une carte de remplacement, à 0, rattaché à sa vente d'origine.</summary>
    public const string Reconstitution = "RECONSTITUTION";
    /// <summary>Frais de nouvelle carte, seulement pour un remplacement après perte ou vol.</summary>
    public const string NewCardFee = "NEW_CARD_FEE";

    /// <summary>Toutes les valeurs.</summary>
    public static IReadOnlyList<string> All { get; } = [Subscription, CardIssue, ProfileRenewal, Reconstitution, NewCardFee];

    /// <summary>Label de métrique d'une vente illisible (type absent ou inconnu).</summary>
    public const string Unknown = "UNKNOWN";

    /// <summary>
    /// La vente écrit-elle la carte après son émission ? Ces ventes portent le compteur et le sceau de l'écriture et
    /// entrent dans la suite des compteurs de la carte (G13). L'émission n'avance pas le compteur (ADR-010 §10.1) et les
    /// frais n'écrivent rien.
    /// </summary>
    public static bool WritesCard(string type) => type is Subscription or ProfileRenewal or Reconstitution;

    /// <summary>La vente écrit-elle un contrat (emplacement 0 à 3) ?</summary>
    public static bool WritesContract(string type) => type is Subscription or Reconstitution;

    /// <summary>La vente attribue-t-elle un profil (justificatif exigé hors civil) ?</summary>
    public static bool AttributesProfile(string type) => type is CardIssue or ProfileRenewal;
}

/// <summary>Résultat d'une vente d'un lot (mêmes valeurs que les lots des bornes). Valeurs contractuelles.</summary>
public static class SaleResults
{
    /// <summary>Vente enregistrée sans anomalie.</summary>
    public const string Recorded = "RECORDED";
    /// <summary>Vente déjà enregistrée à l'identique : aucun effet.</summary>
    public const string Duplicate = "DUPLICATE";
    /// <summary>Numéro de vente déjà enregistré avec une autre ligne : aucun effet, anomalie <see cref="SaleAnomalyTypes.NumberConflict"/>.</summary>
    public const string Conflict = "CONFLICT";
    /// <summary>Vente enregistrée (elle compte dans la recette) avec au moins une anomalie.</summary>
    public const string Anomaly = "ANOMALY";
    /// <summary>Vente refusée : mal formée, mal signée, chaîne rompue ou d'une autre organisation. Rien n'est enregistré.</summary>
    public const string Invalid = "INVALID";

    /// <summary>Toutes les valeurs.</summary>
    public static IReadOnlyList<string> All { get; } = [Recorded, Duplicate, Conflict, Anomaly, Invalid];
}

/// <summary>
/// Anomalies des ventes (lot 7.2a, décision G4). Valeurs contractuelles (table <c>SaleAnomalies</c>, contrainte
/// <c>CK_SaleAnomalies_Type</c>). Une vente bien signée n'est jamais refusée pour une raison métier : l'argent est déjà
/// encaissé. Elle est enregistrée et l'anomalie est levée.
/// </summary>
public static class SaleAnomalyTypes
{
    /// <summary>Refus : ligne mal formée (champ absent, interdit pour le type, ou hors format).</summary>
    public const string Malformed = "SALE_MALFORMED";
    /// <summary>Refus : signature absente ou fausse pour la clé du guichet.</summary>
    public const string SignatureInvalid = "SALE_SIGNATURE_INVALID";
    /// <summary>Refus : empreinte précédente différente de la ligne précédente enregistrée (journal réécrit).</summary>
    public const string ChainBroken = "SALE_CHAIN_BROKEN";
    /// <summary>Refus : carte, porteur, justificatif ou carte remplacée d'une autre organisation, ou porteur inconnu.</summary>
    public const string OtherOrganization = "SALE_OTHER_ORGANIZATION";
    /// <summary>Conflit : numéro de vente déjà enregistré avec une autre ligne signée.</summary>
    public const string NumberConflict = "SALE_NUMBER_CONFLICT";
    /// <summary>Numéros de vente manquants avant cette vente (ventes perdues ou pas encore reçues).</summary>
    public const string SequenceGap = "SALE_SEQUENCE_GAP";
    /// <summary>Montant différent du prix attendu (grille du jour de la vente, gratuité, première carte).</summary>
    public const string PriceMismatch = "SALE_PRICE_MISMATCH";
    /// <summary>Produit, profil ou prix absent du catalogue en vigueur le jour de la vente.</summary>
    public const string NotInGrid = "SALE_NOT_IN_GRID";
    /// <summary>Début de l'abonnement avant le jour de la vente ou plus de 30 journées après (G6).</summary>
    public const string StartOutOfRange = "SALE_START_OUT_OF_RANGE";
    /// <summary>Dates écrites sur la carte différentes des règles (durée, troncature au profil, fin du profil, reconstitution).</summary>
    public const string TermMismatch = "SALE_TERM_MISMATCH";
    /// <summary>Profil non civil attribué sans justificatif du porteur qui couvre le jour de la vente.</summary>
    public const string ProofMissing = "SALE_PROOF_MISSING";
    /// <summary>Profil scolaire, universitaire ou de gratuité sans porteur lié (G8).</summary>
    public const string HolderRequired = "SALE_HOLDER_REQUIRED";
    /// <summary>Porteur différent de celui déjà lié à la carte (ou à la carte remplacée) : le lien ne change pas (G8).</summary>
    public const string HolderMismatch = "SALE_HOLDER_MISMATCH";
    /// <summary>Emplacement d'un contrat pas encore terminé réutilisé (G7).</summary>
    public const string SlotInUse = "SALE_SLOT_IN_USE";
    /// <summary>Carte inconnue de l'organisation pour une vente qui suppose une carte émise.</summary>
    public const string CardUnknown = "SALE_CARD_UNKNOWN";
    /// <summary>Émission d'une carte déjà émise.</summary>
    public const string CardAlreadyIssued = "SALE_CARD_ALREADY_ISSUED";
    /// <summary>Sceau de l'écriture carte refusé : la vente n'entre pas dans la suite des compteurs.</summary>
    public const string CardSealInvalid = "SALE_CARD_SEAL_INVALID";
    /// <summary>Reconstitution dont la vente d'origine n'a pas été reçue.</summary>
    public const string OriginalNotFound = "SALE_ORIGINAL_NOT_FOUND";
    /// <summary>
    /// Frais de nouvelle carte sans déclaration de perte ou de vol de la carte remplacée (G5 : frais seulement après perte
    /// ou vol ; depuis le lot 7.2b-2, décision H12, une simple opposition ne suffit plus).
    /// </summary>
    public const string FeeWithoutLoss = "SALE_FEE_WITHOUT_LOSS";
    /// <summary>Émission d'une carte de remplacement qui cite une carte sans déclaration de perte ou de vol (lot 7.2b-2, H12).</summary>
    public const string ReplacementWithoutLoss = "SALE_REPLACEMENT_WITHOUT_LOSS";
    /// <summary>Reconstitution d'une vente d'origine déjà reconstituée par une autre vente (lot 7.2b-2, H12).</summary>
    public const string AlreadyReconstituted = "SALE_ALREADY_RECONSTITUTED";
    /// <summary>
    /// Reconstitution dont la vente d'origine a écrit une autre carte que celle que la carte présente remplace (lot 7.2b-2,
    /// H12) : la carte n'a pas été émise en remplacement de la carte d'origine.
    /// </summary>
    public const string OriginalNotReplaced = "SALE_ORIGINAL_NOT_REPLACED";
    /// <summary>
    /// Abonnement ou renouvellement de profil vendu sur une carte déjà bloquée à l'heure de la vente : déclarée perdue ou
    /// volée, ou en opposition (guichet guidé 1b-1). Le guichet était hors réseau et ne pouvait pas le savoir. Une
    /// reconstitution n'est jamais concernée : elle écrit la carte de remplacement.
    /// </summary>
    public const string CardBlocked = "SALE_CARD_BLOCKED";

    /// <summary>Types qui refusent la vente (<see cref="SaleResults.Invalid"/>).</summary>
    public static IReadOnlyList<string> Refusals { get; } = [Malformed, SignatureInvalid, ChainBroken, OtherOrganization];

    /// <summary>Toutes les valeurs.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        Malformed, SignatureInvalid, ChainBroken, OtherOrganization, NumberConflict, SequenceGap, PriceMismatch, NotInGrid,
        StartOutOfRange, TermMismatch, ProofMissing, HolderRequired, HolderMismatch, SlotInUse, CardUnknown, CardAlreadyIssued,
        CardSealInvalid, OriginalNotFound, FeeWithoutLoss, ReplacementWithoutLoss, AlreadyReconstituted, OriginalNotReplaced,
        CardBlocked,
    ];
}

/// <summary>Résultat du contrôle du sceau de l'écriture carte d'une vente, tel que stocké.</summary>
public static class SaleCardSealStatuses
{
    /// <summary>La vente n'écrit pas la carte.</summary>
    public const string Absent = "ABSENT";
    /// <summary>Sceau vérifié par le SAM central.</summary>
    public const string Valid = "VALID";
    /// <summary>Sceau refusé.</summary>
    public const string Invalid = "INVALID";
}
