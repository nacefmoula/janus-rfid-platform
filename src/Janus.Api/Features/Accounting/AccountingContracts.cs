using Janus.Api.Features.Tills;

namespace Janus.Api.Features.Accounting;

/// <summary>Mois comptable.</summary>
/// <param name="Month">Mois <c>yyyy-MM</c>.</param>
/// <param name="Closed">Indique que ses écritures sont figées.</param>
public sealed record MonthItem(string Month, bool Closed, DateTimeOffset? ClosedAt, string? ClosedBy, int? EntryCount, long? TotalMillimes, string? EntriesHash);

/// <summary>Recette d'un guichet dans le mois.</summary>
public sealed record MonthCounter(string CounterCode, string Label, long AmountMillimes);

/// <summary>Part hors taxe des ventes du mois gagnée dans un mois donné.</summary>
public sealed record MonthShare(string Month, long NetMillimes);

/// <summary>Chemin de l'argent du mois : d'un guichet, pour un produit, vers les mois où il est gagné.</summary>
/// <param name="CounterCode">Guichet.</param>
/// <param name="Type">Type de vente.</param>
/// <param name="ProductCode">Produit, pour un abonnement.</param>
/// <param name="ProductName">Nom du produit.</param>
/// <param name="CashMillimes">Payé en espèces.</param>
/// <param name="CardMillimes">Payé par carte bancaire.</param>
/// <param name="VatMillimes">Taxe comprise dans ces deux montants.</param>
/// <param name="ThisMonthMillimes">Gagné au plus tard dans le mois, hors taxe.</param>
/// <param name="NextMonthMillimes">Gagné le mois suivant, hors taxe.</param>
/// <param name="LaterMillimes">Gagné ensuite, hors taxe.</param>
public sealed record MonthFlow(
    string CounterCode, string Type, string? ProductCode, string? ProductName, long CashMillimes, long CardMillimes, long VatMillimes,
    long ThisMonthMillimes, long NextMonthMillimes, long LaterMillimes);

/// <summary>Où est l'argent des ventes du mois : en caisse, en route vers la banque ou sur le compte.</summary>
public sealed record MonthMoney(
    long CashNotCountedMillimes, long CashInTillsMillimes, long CashOnTheWayMillimes, long CashBankedMillimes, long CardWaitingMillimes, long CardBankedMillimes);

/// <summary>Ce qui empêche de fermer le mois.</summary>
/// <param name="Code">Code stable.</param>
/// <param name="Count">Nombre d'éléments à traiter.</param>
public sealed record MonthBlocker(string Code, long Count);

/// <summary>Résumé d'un mois. Un mois ouvert est provisoire : les ventes reçues ensuite s'y ajoutent.</summary>
public sealed record MonthSummary(
    MonthItem Month, long SaleCount, long LateSaleCount, long CollectedMillimes, long CashMillimes, long CardMillimes, long VatMillimes, int VatPermille,
    long EarnedNetMillimes, long DeferredNetMillimes, long TillDifferenceMillimes, IReadOnlyList<MonthCounter> Counters, IReadOnlyList<MonthShare> EarnedIn,
    IReadOnlyList<MonthFlow> Flows, MonthMoney Money, IReadOnlyList<MonthBlocker> Blockers);

/// <summary>Validation d'une caisse.</summary>
public sealed record TillReviewView(long? RecountedCashMillimes, string? Note, string ReviewedBy, DateTimeOffset ReviewedAt);

/// <summary>Caisse vue par le comptable.</summary>
/// <param name="Closing">Fermeture faite par l'agent.</param>
/// <param name="CounterLabel">Nom du guichet.</param>
/// <param name="Review">Validation, si elle est faite.</param>
/// <param name="DifferenceMillimes">Écart retenu, espèces et carte, après recomptage éventuel.</param>
/// <param name="ToDepositMillimes">Espèces à remettre en banque, fond de caisse déduit.</param>
/// <param name="DepositReference">Remise en banque, si elle est faite.</param>
public sealed record AccountantTill(
    TillClosingView Closing, string CounterLabel, TillReviewView? Review, long DifferenceMillimes, long ToDepositMillimes, string? DepositReference);

/// <summary>Demande de validation d'une caisse.</summary>
public sealed record TillReviewRequest(long? RecountedCashMillimes, string? Note);

/// <summary>Demande de remise en banque de caisses validées.</summary>
public sealed record DepositRequest(Guid RequestId, string? Reference, string? Day, IReadOnlyList<long>? ClosingIds);

/// <summary>Remise en banque.</summary>
public sealed record DepositView(long Id, string Reference, DateOnly Day, long AmountMillimes, int TillCount, string CreatedBy, DateTimeOffset CreatedAt, long? MatchId);

/// <summary>Ligne d'un relevé bancaire à importer.</summary>
public sealed record BankLineDraft(string? Day, string? Label, string? Reference, long? AmountMillimes);

/// <summary>Import d'un relevé. Une ligne déjà connue par sa référence est laissée telle quelle.</summary>
public sealed record BankImportRequest(IReadOnlyList<BankLineDraft>? Lines);

/// <summary>Résultat d'un import.</summary>
public sealed record BankImportResult(int Added, int AlreadyKnown);

/// <summary>Rapprochement en vigueur d'une ligne de banque.</summary>
public sealed record BankMatchView(long Id, string Kind, long? DepositId, DateOnly? CardDay, long ExpectedMillimes, string? Note, string MatchedBy, DateTimeOffset MatchedAt);

/// <summary>Ligne de banque.</summary>
public sealed record BankLineView(long Id, DateOnly Day, string Label, string Reference, long AmountMillimes, BankMatchView? Match);

/// <summary>Demande de rapprochement.</summary>
public sealed record BankMatchRequest(long? BankLineId, string? Kind, long? DepositId, string? CardDay, string? Note);

/// <summary>Annulation d'un rapprochement.</summary>
public sealed record CancelRequest(string? Reason);

/// <summary>Une journée suivie des ventes signées à la banque.</summary>
/// <param name="Day">Journée de service.</param>
/// <param name="SalesMillimes">Ventes signées reçues.</param>
/// <param name="CountedMillimes">Compté dans les caisses, fonds de caisse déduits.</param>
/// <param name="BankedMillimes">Crédité par la banque pour cette journée.</param>
/// <param name="ExpectedBankMillimes">Attendu à la banque pour les règlements déjà rapprochés.</param>
/// <param name="TillsToReview">Caisses à valider.</param>
/// <param name="CountersNotClosed">Guichets qui ont vendu ce jour-là sans fermeture de caisse.</param>
public sealed record ReconciliationDay(
    DateOnly Day, long SalesMillimes, long CountedMillimes, long BankedMillimes, long ExpectedBankMillimes, int TillsToReview, int CountersNotClosed);

/// <summary>Règlement attendu à la banque.</summary>
/// <param name="Kind">DEPOSIT ou CARDS.</param>
/// <param name="DepositId">Remise, pour DEPOSIT.</param>
/// <param name="CardDay">Journée des paiements par carte, pour CARDS.</param>
/// <param name="Label">Référence de la remise.</param>
/// <param name="Day">Jour de la remise ou des paiements.</param>
/// <param name="ExpectedMillimes">Montant attendu.</param>
/// <param name="SuggestedBankLineId">Ligne de banque proposée : même montant, la plus proche dans les sept jours qui suivent.</param>
public sealed record ExpectedSettlement(string Kind, long? DepositId, DateOnly? CardDay, string? Label, DateOnly Day, long ExpectedMillimes, long? SuggestedBankLineId);

/// <summary>Rapprochement d'un mois.</summary>
public sealed record ReconciliationView(string Month, IReadOnlyList<ReconciliationDay> Days, IReadOnlyList<ExpectedSettlement> Expected, IReadOnlyList<BankLineView> UnmatchedLines);

/// <summary>Manque à gagner d'un profil dans un mois.</summary>
/// <param name="Count">Abonnements vendus.</param>
/// <param name="WithoutProof">Vendus sans justificatif : retirés de la demande.</param>
/// <param name="WithoutFullPrice">Sans prix plein connu pour ce produit : retirés de la demande.</param>
/// <param name="FullMillimes">Prix plein des titres retenus.</param>
/// <param name="PaidMillimes">Prix payé pour les titres retenus.</param>
/// <param name="DueMillimes">Montant à compenser.</param>
public sealed record CompensationLine(
    string ProfileCode, string ProfileName, long Count, long WithoutProof, long WithoutFullPrice, long FullMillimes, long PaidMillimes, long DueMillimes);

/// <summary>Demande de compensation d'un mois.</summary>
public sealed record CompensationView(string Month, bool Closed, IReadOnlyList<CompensationLine> Lines, long TotalDueMillimes);

/// <summary>Abonnements d'un produit vendus dans une semaine, et leur durée de validité.</summary>
public sealed record SpreadWeek(DateOnly Week, string ProductCode, string ProductName, DateOnly FirstDay, DateOnly LastDay, long NetMillimes);

/// <summary>Étalement des ventes : cumul gagné à la fin de chaque journée.</summary>
/// <param name="From">Première journée.</param>
/// <param name="SoldNetMillimes">Cumul vendu, hors taxe, jour par jour.</param>
/// <param name="EarnedNetMillimes">Cumul gagné, hors taxe, jour par jour.</param>
/// <param name="Weeks">Semaines de vente.</param>
public sealed record SpreadView(DateOnly From, IReadOnlyList<long> SoldNetMillimes, IReadOnlyList<long> EarnedNetMillimes, IReadOnlyList<SpreadWeek> Weeks);

/// <summary>Part d'une ligne dans la recette gagnée du mois.</summary>
/// <param name="LineCode">Ligne.</param>
/// <param name="Passages">Cartes acceptées aux bornes.</param>
/// <param name="Boardings">Trajets faits avec un titre numérique : lus par une borne ou scannés sur l'autocollant.</param>
/// <param name="NetMillimes">Part de la ligne.</param>
public sealed record LineShare(string LineCode, long Passages, long Boardings, long NetMillimes);

/// <summary>Répartition de la recette gagnée du mois (ADR-021).</summary>
/// <param name="Month">Mois.</param>
/// <param name="EarnedNetMillimes">Recette gagnée.</param>
/// <param name="PassNetMillimes">Part des titres numériques dans cette recette.</param>
/// <param name="Lines">Part de chaque ligne.</param>
/// <param name="PassagesWithoutLine">Trajets dont la ligne n'est pas connue, hors du partage.</param>
public sealed record LineSharesView(string Month, long EarnedNetMillimes, long PassNetMillimes, IReadOnlyList<LineShare> Lines, long PassagesWithoutLine);

/// <summary>Écriture comptable.</summary>
public sealed record EntryView(DateOnly Day, string Journal, string Account, string Label, long DebitMillimes, long CreditMillimes);

/// <summary>Écritures d'un mois, provisoires tant qu'il est ouvert.</summary>
public sealed record EntriesView(MonthItem Month, IReadOnlyList<EntryView> Entries, long DebitMillimes, long CreditMillimes);

/// <summary>Réglages comptables.</summary>
public sealed record SettingsView(
    int Version, string CashAccount, string BankAccount, string CardAccount, string SalesAccount, string DeferredAccount, string VatAccount, string DifferenceAccount,
    int VatPermille, string Reason, string CreatedBy, DateTimeOffset? CreatedAt);

/// <summary>Nouvelle version des réglages.</summary>
public sealed record SettingsRequest(
    string? CashAccount, string? BankAccount, string? CardAccount, string? SalesAccount, string? DeferredAccount, string? VatAccount, string? DifferenceAccount,
    int? VatPermille, string? Reason);

/// <summary>Vente du journal signé, telle que le serveur la garde.</summary>
public sealed record SignedSale(
    long SaleNumber, DateTimeOffset SoldAt, string Type, int AmountMillimes, string PreviousHash, string LineHash, string Line, string Signature, bool HashValid, bool LinkValid, bool SignatureValid);

/// <summary>Contrôle du journal signé d'un guichet.</summary>
/// <param name="Checked">Ventes contrôlées.</param>
/// <param name="FromNumber">Première vente contrôlée.</param>
/// <param name="ToNumber">Dernière vente contrôlée.</param>
/// <param name="Valid">Indique que tout est valable.</param>
/// <param name="FirstInvalidNumber">Première vente fausse.</param>
/// <param name="MissingNumbers">Numéros absents : ventes que le guichet n'a pas encore envoyées.</param>
/// <param name="PublicKey">Clé publique du guichet, pour refaire le contrôle ailleurs.</param>
/// <param name="Latest">Dernières ventes.</param>
public sealed record JournalVerification(
    string CounterCode, string CounterLabel, int Checked, long? FromNumber, long? ToNumber, bool Valid, long? FirstInvalidNumber, long MissingNumbers, string? PublicKey,
    IReadOnlyList<SignedSale> Latest);
