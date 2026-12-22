using Janus.Domain.Catalog;
using Janus.Domain.Subscriptions;
using Janus.Edge.Hardware;

namespace Janus.Edge.Counter;

/// <summary>Profil du catalogue en vigueur au guichet.</summary>
/// <param name="Code">Code.</param>
/// <param name="Nature">Nature (<see cref="ProfileNatures"/>).</param>
/// <param name="Status">Statut (<see cref="ProfileStatuses"/>).</param>
/// <param name="EndOfYear">Fin d'année (scolaire et universitaire).</param>
public sealed record CounterCatalogProfile(string Code, string Nature, string Status, EndOfYear? EndOfYear);

/// <summary>Produit du catalogue : durée, variante et périmètre inscrits sur la carte.</summary>
/// <param name="Code">Code.</param>
/// <param name="DurationDays">Durée en journées de service.</param>
/// <param name="Variant">Variante.</param>
/// <param name="Perimeter">Périmètre.</param>
public sealed record CounterCatalogProduct(string Code, int DurationDays, SubscriptionVariant Variant, SubscriptionPerimeter Perimeter);

/// <summary>Prix d'un produit pour un profil.</summary>
/// <param name="ProductCode">Produit.</param>
/// <param name="ProfileCode">Profil.</param>
/// <param name="PriceMillimes">Prix de la grille.</param>
public sealed record CounterCatalogPrice(string ProductCode, string ProfileCode, int PriceMillimes);

/// <summary>Grille de prix en vigueur.</summary>
/// <param name="Version">Version.</param>
/// <param name="NewCardFeeMillimes">Frais de nouvelle carte.</param>
/// <param name="Prices">Prix.</param>
public sealed record CounterCatalogGrid(int Version, int NewCardFeeMillimes, IReadOnlyList<CounterCatalogPrice> Prices)
{
    /// <summary>Prix d'un couple produit et profil ; null s'il n'est pas vendu.</summary>
    public int? PriceOf(string productCode, string profileCode) =>
        Prices.FirstOrDefault(p => p.ProductCode == productCode && p.ProfileCode == profileCode)?.PriceMillimes;
}

/// <summary>
/// Catalogue vu par le guichet (<c>GET /api/counters/me/catalog</c>, G14) à une journée de service : de quoi vendre hors
/// réseau. Un guichet hors réseau vend avec le dernier catalogue reçu ; un écart de prix est relevé par la plateforme.
/// </summary>
/// <param name="ServiceDay">Journée de service du catalogue.</param>
/// <param name="Profiles">Profils en vigueur.</param>
/// <param name="Products">Produits.</param>
/// <param name="Grid">Grille en vigueur, ou null.</param>
public sealed record CounterCatalog(
    DateOnly ServiceDay,
    IReadOnlyList<CounterCatalogProfile> Profiles,
    IReadOnlyList<CounterCatalogProduct> Products,
    CounterCatalogGrid? Grid)
{
    /// <summary>Profil par code, ou null.</summary>
    public CounterCatalogProfile? Profile(string code) => Profiles.FirstOrDefault(p => p.Code == code);

    /// <summary>Produit par code, ou null.</summary>
    public CounterCatalogProduct? Product(string code) => Products.FirstOrDefault(p => p.Code == code);
}

/// <summary>Motifs de refus du guichet, avant toute écriture (liste fermée, décision H3).</summary>
public static class CounterRefusals
{
    /// <summary>Aucune carte sur le lecteur.</summary>
    public const string NoCard = "NO_CARD";
    /// <summary>Authentification de la carte échouée (clone, carte étrangère).</summary>
    public const string CardAuthenticationFailed = "CARD_AUTHENTICATION_FAILED";
    /// <summary>SAM du guichet absent ou muet.</summary>
    public const string SecureModuleUnavailable = "SECURE_MODULE_UNAVAILABLE";
    /// <summary>Sceau de profil ou d'abonnement faux : données modifiées ou copiées sans la clé.</summary>
    public const string CardDataInvalid = "CARD_DATA_INVALID";
    /// <summary>Carte d'une autre version de clés que celle du SAM.</summary>
    public const string CardKeyVersionUnsupported = "CARD_KEY_VERSION_UNSUPPORTED";
    /// <summary>Carte expirée le jour de la vente.</summary>
    public const string CardExpired = "CARD_EXPIRED";
    /// <summary>Aucun emplacement libre (G7).</summary>
    public const string CardFull = "CARD_FULL";
    /// <summary>Catalogue d'une journée future, ou sans grille.</summary>
    public const string CatalogNotUsable = "CATALOG_NOT_USABLE";
    /// <summary>Produit inconnu, ou couple produit et profil absent de la grille.</summary>
    public const string NotInGrid = "NOT_IN_GRID";
    /// <summary>Profil inconnu ou inactif : il ne s'attribue pas.</summary>
    public const string ProfileNotSold = "PROFILE_NOT_SOLD";
    /// <summary>Première journée au-delà de 30 journées après la vente (G6).</summary>
    public const string StartOutOfRange = "START_OUT_OF_RANGE";
    /// <summary>Profil non civil sans justificatif, ou gratuité sans fin de justificatif.</summary>
    public const string ProofRequired = "PROOF_REQUIRED";
    /// <summary>Prix ou fin réelle différents de ceux affichés avant le paiement.</summary>
    public const string QuoteChanged = "QUOTE_CHANGED";
    /// <summary>Une vente est en attente : la trancher d'abord (rejouer ou abandonner).</summary>
    public const string PendingSale = "PENDING_SALE";
    /// <summary>Aucune vente en attente.</summary>
    public const string NoPendingSale = "NO_PENDING_SALE";
    /// <summary>Journal indisponible avant l'écriture : la carte n'est pas écrite.</summary>
    public const string JournalUnavailable = "JOURNAL_UNAVAILABLE";
    /// <summary>Carte retirée pendant l'écriture : la vente reste en attente, présenter à nouveau la carte.</summary>
    public const string CardWriteInterrupted = "CARD_WRITE_INTERRUPTED";
    /// <summary>La carte a changé depuis la vente en attente : celle-ci est abandonnée.</summary>
    public const string CardChanged = "CARD_CHANGED";
    /// <summary>Carte présentée différente de celle de la vente en attente, ou carte de remplacement égale à la carte perdue.</summary>
    public const string WrongCard = "WRONG_CARD";
    /// <summary>Carte déjà personnalisée.</summary>
    public const string CardNotBlank = "CARD_NOT_BLANK";
    /// <summary>Abonnement d'origine terminé : rien à reconstituer.</summary>
    public const string ContractEnded = "CONTRACT_ENDED";
    /// <summary>Dernière journée de la carte avant la journée de la vente.</summary>
    public const string InvalidCardLastServiceDay = "INVALID_CARD_LAST_SERVICE_DAY";
    /// <summary>Plan de reconstitution sans profil reçu : l'agent choisit le profil et émet la carte sans le plan (lot 7.2b-2).</summary>
    public const string NoReplacementProfile = "NO_REPLACEMENT_PROFILE";
    /// <summary>La carte perdue ou volée a déjà une carte de remplacement émise (lot 7.2b-2).</summary>
    public const string AlreadyReplaced = "ALREADY_REPLACED";
    /// <summary>Carte déclarée perdue ou volée, lue en ligne avant la vente (guichet guidé 1b-1) : elle se remplace.</summary>
    public const string CardDeclaredLost = "CARD_DECLARED_LOST";
    /// <summary>Carte en opposition sans déclaration, lue en ligne avant la vente (guichet guidé 1b-1) : voir le responsable.</summary>
    public const string CardBlocked = "CARD_BLOCKED";
    /// <summary>
    /// Carte de remplacement pas terminée (guichet guidé 1b-2) : reconstituer les abonnements et encaisser les frais avant de
    /// vendre un abonnement. Un renouvellement de profil reste permis : il ne prend pas d'emplacement.
    /// </summary>
    public const string ReplacementIncomplete = "REPLACEMENT_INCOMPLETE";
}

/// <summary>Motifs d'abandon d'une vente en attente.</summary>
public static class CounterAbandonReasons
{
    /// <summary>Abandon décidé par l'agent (client parti, carte non représentée).</summary>
    public const string AgentDecision = "AGENT_DECISION";
    /// <summary>La carte a changé depuis la vente en attente (passage à une borne entre-temps).</summary>
    public const string CardChanged = "CARD_CHANGED";
    /// <summary>Personnalisation interrompue avant toute écriture.</summary>
    public const string CardNotPersonalized = "CARD_NOT_PERSONALIZED";
}

/// <summary>Justificatif contrôlé au guichet pour un profil non civil (référence seulement, jamais de copie, D3).</summary>
/// <param name="HolderId">Porteur du justificatif.</param>
/// <param name="ProofId">Justificatif enregistré.</param>
/// <param name="LastValidDay">Fin du document (obligatoire pour une gratuité).</param>
public sealed record CounterProof(long HolderId, long ProofId, DateOnly? LastValidDay);

/// <summary>Émission d'une carte (première carte, ou remplacement après perte ou vol).</summary>
public sealed record CardIssueRequest
{
    /// <summary>UID de la carte vierge.</summary>
    public required string CardUid { get; init; }
    /// <summary>Profil attribué.</summary>
    public required string ProfileCode { get; init; }
    /// <summary>Dernière journée de service de la carte.</summary>
    public required DateOnly CardLastServiceDay { get; init; }
    /// <summary>Justificatif (obligatoire pour un profil non civil).</summary>
    public CounterProof? Proof { get; init; }
    /// <summary>Porteur choisi pour une carte civile nominative (facultatif).</summary>
    public long? HolderId { get; init; }
    /// <summary>Carte remplacée après perte ou vol.</summary>
    public string? ReplacedCardUid { get; init; }
}

/// <summary>Abonnement demandé au guichet pour la carte présente.</summary>
/// <param name="ProductCode">Produit.</param>
/// <param name="FirstServiceDay">Première journée choisie ; null pour la journée de la vente.</param>
public sealed record SubscriptionRequest(string ProductCode, DateOnly? FirstServiceDay = null);

/// <summary>Renouvellement du profil de la carte présente.</summary>
/// <param name="ProfileCode">Profil attribué.</param>
/// <param name="Proof">Justificatif (obligatoire pour un profil non civil).</param>
/// <param name="HolderId">Porteur choisi pour un profil civil (facultatif).</param>
public sealed record ProfileRenewalRequest(string ProfileCode, CounterProof? Proof = null, long? HolderId = null);

/// <summary>
/// Abonnement à reconstituer sur la carte de remplacement présente (ADR-010 §2.7, plan de la plateforme, H10) : même
/// produit et même dernière journée que le contrat d'origine, au même emplacement s'il est libre, sinon au premier libre.
/// </summary>
/// <param name="OriginalSale">Vente qui a écrit ce contrat sur la carte perdue.</param>
/// <param name="ProductCode">Produit.</param>
/// <param name="ContractIndex">Emplacement d'origine.</param>
/// <param name="OriginalFirstServiceDay">Première journée du contrat d'origine.</param>
/// <param name="LastServiceDay">Dernière journée du contrat d'origine.</param>
public sealed record ReconstitutionRequest(
    SaleReference OriginalSale,
    string ProductCode,
    int ContractIndex,
    DateOnly OriginalFirstServiceDay,
    DateOnly LastServiceDay);

/// <summary>Profil de la carte de remplacement, d'après le plan de la plateforme (identifiants seulement, aucune identité).</summary>
/// <param name="ProfileCode">Profil de la dernière attribution de la carte perdue.</param>
/// <param name="CardLastServiceDay">Dernière journée de la carte perdue.</param>
/// <param name="HolderId">Porteur lié à la carte perdue, ou null (carte anonyme).</param>
/// <param name="ProofId">Justificatif qui justifie encore le profil, ou null (un nouveau justificatif est à contrôler).</param>
/// <param name="ProofLastValidDay">Dernière journée justifiée de ce justificatif.</param>
public sealed record CounterReplacementProfile(string ProfileCode, DateOnly? CardLastServiceDay, long? HolderId, long? ProofId, DateOnly? ProofLastValidDay);

/// <summary>
/// Plan de reconstitution lu à la plateforme (<c>POST /api/counters/me/replacement-plans</c>, lot 7.2b-2, H10 et H11) pour une
/// carte déclarée perdue ou volée.
/// </summary>
/// <param name="CardUid">Carte perdue ou volée.</param>
/// <param name="Profile">Profil à attribuer, ou null si aucune attribution n'a été reçue.</param>
/// <param name="Contracts">Abonnements à reconstituer.</param>
/// <param name="NewCardFeeMillimes">Frais de la grille en vigueur, ou null.</param>
/// <param name="NewCardFeeCharged">Frais déjà encaissés.</param>
/// <param name="ReplacementCardUid">Carte de remplacement déjà émise, ou null.</param>
/// <param name="UnreceivedContracts">Contrats vus en passage dont la vente n'est pas encore reçue (pas reconstituables).</param>
public sealed record CounterReplacementPlan(
    string CardUid,
    CounterReplacementProfile? Profile,
    IReadOnlyList<ReconstitutionRequest> Contracts,
    int? NewCardFeeMillimes,
    bool NewCardFeeCharged,
    string? ReplacementCardUid,
    int UnreceivedContracts);

/// <summary>Devis affiché avant le paiement (ADR-010 §2.5) : prix et fin réelle, ou motif de refus.</summary>
public sealed record CounterQuote
{
    /// <summary>Motif de refus (<see cref="CounterRefusals"/> ou <see cref="SubscriptionTermRefusals"/>), ou null.</summary>
    public string? Refusal { get; init; }
    /// <summary>La vente est-elle possible ?</summary>
    public bool IsAllowed => Refusal is null;
    /// <summary>Prix à encaisser (0 pour une gratuité).</summary>
    public int? AmountMillimes { get; init; }
    /// <summary>Première journée couverte.</summary>
    public DateOnly? FirstServiceDay { get; init; }
    /// <summary>Dernière journée réelle, tronquée à la fin du profil.</summary>
    public DateOnly? LastServiceDay { get; init; }
    /// <summary>La fin a-t-elle été ramenée à la fin du profil (plein tarif quand même) ?</summary>
    public bool TruncatedByProfile { get; init; }
    /// <summary>Emplacement qui sera écrit.</summary>
    public int? ContractIndex { get; init; }
    /// <summary>Version de la grille appliquée.</summary>
    public int? GridVersion { get; init; }

    internal static CounterQuote Refused(string refusal) => new() { Refusal = refusal };
}

/// <summary>Issue d'une opération du guichet.</summary>
public sealed record CounterSaleOutcome
{
    /// <summary>Motif de refus ou d'interruption, ou null si la vente est confirmée.</summary>
    public string? Refusal { get; init; }
    /// <summary>La vente est-elle confirmée (journal et carte) ?</summary>
    public bool Succeeded => Refusal is null;
    /// <summary>Entrée du journal (en attente si l'écriture a été interrompue).</summary>
    public CounterJournalEntry? Entry { get; init; }
    /// <summary>Preuve de l'écriture carte, si elle a eu lieu.</summary>
    public CardTransactionProof? Proof { get; init; }
    /// <summary>
    /// Le journal a refusé la confirmation après l'écriture : la carte est écrite, la vente reste en attente et le guichet
    /// doit passer en défaut jusqu'à ce qu'elle soit tranchée.
    /// </summary>
    public bool EquipmentFault { get; init; }

    internal static CounterSaleOutcome Refused(string refusal, CounterJournalEntry? entry = null) => new() { Refusal = refusal, Entry = entry };
}
