namespace Janus.Api.Features.Sales;

/// <summary>Limites d'un lot de ventes (lot 7.2a).</summary>
public static class SaleBatchLimits
{
    /// <summary>Nombre maximal de ventes par lot.</summary>
    public const int MaxSales = 200;
    /// <summary>Taille maximale du corps (256 Kio).</summary>
    public const int MaxBodyBytes = 256 * 1024;
}

/// <summary>
/// Lot de ventes signées envoyé par un guichet (<c>POST /api/counters/me/sale-batches</c>). Le code du guichet n'est
/// jamais lu dans le corps : c'est celui du jeton, et il entre dans la ligne signée.
/// </summary>
/// <param name="BatchId">Identifiant du lot, généré par le guichet (rejouer le même lot renvoie les mêmes résultats).</param>
/// <param name="Sales">Ventes du journal, dans n'importe quel ordre (traitées par numéro croissant).</param>
/// <param name="SoftwareVersion">Version du logiciel du guichet (informatif).</param>
public sealed record SaleBatchRequest(Guid BatchId, IReadOnlyList<SaleLineDto?>? Sales, string? SoftwareVersion = null);

/// <summary>Une vente du journal signé : les champs de la ligne canonique (<c>SaleJournalFormat</c>) et la signature.</summary>
public sealed record SaleLineDto
{
    /// <summary>Numéro de vente du guichet, continu à partir de 1.</summary>
    public long SaleNumber { get; init; }
    /// <summary>Empreinte de la ligne précédente (64 zéros pour la vente 1).</summary>
    public string? PreviousHash { get; init; }
    /// <summary>Heure de la vente selon le guichet.</summary>
    public DateTimeOffset? SoldAt { get; init; }
    /// <summary>Type de vente.</summary>
    public string? Type { get; init; }
    /// <summary>UID de la carte.</summary>
    public string? CardUid { get; init; }
    /// <summary>Porteur choisi par l'agent.</summary>
    public long? HolderId { get; init; }
    /// <summary>Justificatif contrôlé (attribution de profil).</summary>
    public long? ProofId { get; init; }
    /// <summary>Profil inscrit sur la carte.</summary>
    public string? ProfileCode { get; init; }
    /// <summary>Dernière journée du profil.</summary>
    public DateOnly? ProfileLastServiceDay { get; init; }
    /// <summary>Émission : dernière journée de la carte.</summary>
    public DateOnly? CardLastServiceDay { get; init; }
    /// <summary>Contrat : produit.</summary>
    public string? ProductCode { get; init; }
    /// <summary>Contrat : emplacement.</summary>
    public int? ContractIndex { get; init; }
    /// <summary>Contrat : première journée.</summary>
    public DateOnly? FirstServiceDay { get; init; }
    /// <summary>Contrat : dernière journée.</summary>
    public DateOnly? LastServiceDay { get; init; }
    /// <summary>Reconstitution : guichet de la vente d'origine.</summary>
    public string? OriginalSaleCounterCode { get; init; }
    /// <summary>Reconstitution : numéro de la vente d'origine.</summary>
    public long? OriginalSaleNumber { get; init; }
    /// <summary>Carte remplacée.</summary>
    public string? ReplacedCardUid { get; init; }
    /// <summary>Montant encaissé, en millimes.</summary>
    public int AmountMillimes { get; init; }
    /// <summary>Version de la grille utilisée.</summary>
    public int? GridVersion { get; init; }
    /// <summary>Écriture carte : compteur après l'écriture.</summary>
    public long? CardCounter { get; init; }
    /// <summary>Écriture carte : sceau.</summary>
    public string? CardSeal { get; init; }
    /// <summary>Écriture carte : version de clé.</summary>
    public short? KeyVersion { get; init; }
    /// <summary>Signature ECDSA P-256 de la ligne canonique (IEEE P1363, hexadécimal).</summary>
    public string? Signature { get; init; }
}

/// <summary>Résultat d'une vente du lot.</summary>
/// <param name="SaleNumber">Numéro de vente.</param>
/// <param name="Result">RECORDED, DUPLICATE, CONFLICT, ANOMALY ou INVALID.</param>
/// <param name="Anomalies">Anomalies levées (pour DUPLICATE : celles de l'enregistrement d'origine).</param>
/// <param name="Reason">Raison d'un refus (champ mal formé, chaîne rompue…), ou null.</param>
public sealed record SaleResultDto(long SaleNumber, string Result, IReadOnlyList<string> Anomalies, string? Reason = null);

/// <summary>Réponse à un lot de ventes.</summary>
/// <param name="BatchId">Lot.</param>
/// <param name="Replayed">Lot déjà reçu : résultats enregistrés renvoyés à l'identique.</param>
/// <param name="ProcessedAt">Heure de la plateforme.</param>
/// <param name="Results">Résultats, dans l'ordre de la requête.</param>
public sealed record SaleBatchResponse(Guid BatchId, bool Replayed, DateTimeOffset ProcessedAt, IReadOnlyList<SaleResultDto> Results);

/// <summary>Vente vue par l'administrateur (aucune identité : porteur et justificatif par leur identifiant).</summary>
public sealed record SaleView(
    long Id,
    string CounterCode,
    long SaleNumber,
    string Type,
    DateTimeOffset SoldAt,
    DateOnly ServiceDay,
    string CardUid,
    long? HolderId,
    long? ProofId,
    string? ProfileCode,
    DateOnly? ProfileLastServiceDay,
    DateOnly? CardLastServiceDay,
    string? ProductCode,
    int? ContractIndex,
    DateOnly? FirstServiceDay,
    DateOnly? LastServiceDay,
    string? OriginalSaleCounterCode,
    long? OriginalSaleNumber,
    string? ReplacedCardUid,
    int AmountMillimes,
    int? GridVersion,
    long? CardCounter,
    string CardSealStatus,
    string Result,
    string LineHash,
    DateTimeOffset ReceivedAt);

/// <summary>Recette d'un type de vente sur la période.</summary>
/// <param name="Type">Type de vente.</param>
/// <param name="Count">Nombre de ventes enregistrées.</param>
/// <param name="AmountMillimes">Somme encaissée, en millimes.</param>
public sealed record SaleSummaryLine(string Type, long Count, long AmountMillimes);

/// <summary>Recette d'une organisation sur une période de journées de service (bornes incluses).</summary>
public sealed record SaleSummaryDto(
    string OrganizationCode, DateOnly From, DateOnly To, IReadOnlyList<SaleSummaryLine> Types, long TotalCount, long TotalAmountMillimes,
    IReadOnlyList<SaleSummaryDay> Days, IReadOnlyList<SaleSummaryCounter> Counters)
{
    /// <summary>Titres numériques, dans la recette par type : ils ne sont pas dans le journal signé des guichets.</summary>
    public const string DigitalPass = "DIGITAL_PASS";
}

/// <summary>Recette d'une journée ; une journée sans vente n'est pas listée.</summary>
public sealed record SaleSummaryDay(DateOnly ServiceDay, long Count, long AmountMillimes);

/// <summary>Recette d'un guichet.</summary>
public sealed record SaleSummaryCounter(string CounterCode, long Count, long AmountMillimes);

/// <summary>Anomalie de vente vue par l'administrateur.</summary>
public sealed record SaleAnomalyView(long Id, string CounterCode, string Type, long? SaleId, long? SaleNumber, string? CardUid, string? Detail, DateTimeOffset DetectedAt);

/// <summary>Lien carte-porteur vu par l'administrateur.</summary>
public sealed record CardHolderView(string CardUid, string OrganizationCode, long HolderId, long SaleId, DateTimeOffset LinkedAt);

/// <summary>Carte d'un porteur, avec ce qu'il faut pour la remplacer (guichet guidé 1b-2).</summary>
/// <param name="CardUid">Carte.</param>
/// <param name="OrganizationCode">Organisation.</param>
/// <param name="HolderId">Porteur.</param>
/// <param name="SaleId">Vente qui a posé le lien.</param>
/// <param name="LinkedAt">Heure du lien.</param>
/// <param name="State">État maintenant (<see cref="Domain.Cards.CardBlockStates"/>).</param>
/// <param name="ReplacementCardUid">Carte de remplacement déjà émise, ou null.</param>
public sealed record HolderCardView(
    string CardUid, string OrganizationCode, long HolderId, long SaleId, DateTimeOffset LinkedAt, string State, string? ReplacementCardUid);

/// <summary>Catalogue en vigueur vu par un guichet (G14) : de quoi vendre hors réseau, aucune donnée personnelle.</summary>
public sealed record CounterCatalogDto(
    string OrganizationCode,
    DateOnly ServiceDay,
    IReadOnlyList<CounterProfileDto> Profiles,
    IReadOnlyList<CounterProductDto> Products,
    CounterGridDto? PriceGrid);

/// <summary>Profil en vigueur.</summary>
public sealed record CounterProfileDto(string Code, string Nature, string Name, string Status, string? EndOfYear);

/// <summary>Produit et son périmètre.</summary>
public sealed record CounterProductDto(string Code, string Name, int DurationDays, string Variant, bool WholeNetwork, IReadOnlyList<CounterPerimeterLineDto> Lines);

/// <summary>Ligne du périmètre d'un produit.</summary>
public sealed record CounterPerimeterLineDto(string LineCode, IReadOnlyList<string> SectionCodes);

/// <summary>Grille en vigueur.</summary>
public sealed record CounterGridDto(int Version, DateOnly EffectiveFrom, int NewCardFeeMillimes, IReadOnlyList<CounterPriceDto> Prices);

/// <summary>Prix d'un produit pour un profil.</summary>
public sealed record CounterPriceDto(string ProductCode, string ProfileCode, int PriceMillimes);
