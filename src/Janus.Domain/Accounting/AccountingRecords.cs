namespace Janus.Domain.Accounting;

/// <summary>
/// Réglages comptables d'une société : numéros de compte et taux de TVA. Chaque changement est une nouvelle version ; un mois fermé
/// garde la sienne.
/// </summary>
public sealed class AccountingSettings
{
    /// <summary>Clé interne.</summary>
    public long Id { get; set; }
    /// <summary>Société.</summary>
    public int OrganizationId { get; set; }
    /// <summary>Version, à partir de 1.</summary>
    public int Version { get; set; }
    /// <summary>Compte des caisses.</summary>
    public required string CashAccount { get; set; }
    /// <summary>Compte de la banque.</summary>
    public required string BankAccount { get; set; }
    /// <summary>Compte des paiements par carte attendus de la banque.</summary>
    public required string CardAccount { get; set; }
    /// <summary>Compte des ventes de titres.</summary>
    public required string SalesAccount { get; set; }
    /// <summary>Compte des produits constatés d'avance.</summary>
    public required string DeferredAccount { get; set; }
    /// <summary>Compte de la TVA collectée.</summary>
    public required string VatAccount { get; set; }
    /// <summary>Compte des écarts de caisse et des frais de banque.</summary>
    public required string DifferenceAccount { get; set; }
    /// <summary>Taux de TVA compris dans les prix, en pour mille.</summary>
    public int VatPermille { get; set; }
    /// <summary>Motif.</summary>
    public required string Reason { get; set; }
    /// <summary>Auteur.</summary>
    public required string CreatedBy { get; set; }
    /// <summary>Heure.</summary>
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Validation d'une caisse fermée par le comptable. Une caisse n'est validée qu'une fois.</summary>
public sealed class TillReview
{
    /// <summary>Clé interne.</summary>
    public long Id { get; set; }
    /// <summary>Société.</summary>
    public int OrganizationId { get; set; }
    /// <summary>Fermeture validée.</summary>
    public long ClosingId { get; set; }
    /// <summary>Espèces recomptées par le comptable ; null s'il accepte le comptage de l'agent.</summary>
    public long? RecountedCashMillimes { get; set; }
    /// <summary>Explication, obligatoire quand il reste un écart.</summary>
    public string? Note { get; set; }
    /// <summary>Comptable.</summary>
    public required string ReviewedBy { get; set; }
    /// <summary>Heure.</summary>
    public DateTimeOffset ReviewedAt { get; set; }
}

/// <summary>Remise d'espèces en banque, qui regroupe des caisses validées.</summary>
public sealed class BankDeposit
{
    /// <summary>Longueur maximale du numéro de bordereau.</summary>
    public const int ReferenceMaxLength = 32;

    /// <summary>Clé interne.</summary>
    public long Id { get; set; }
    /// <summary>Société.</summary>
    public int OrganizationId { get; set; }
    /// <summary>Clé d'idempotence.</summary>
    public Guid RequestId { get; set; }
    /// <summary>Numéro du bordereau.</summary>
    public required string Reference { get; set; }
    /// <summary>Journée de la remise.</summary>
    public DateOnly Day { get; set; }
    /// <summary>Montant : les espèces des caisses, sans leur fond.</summary>
    public long AmountMillimes { get; set; }
    /// <summary>Auteur.</summary>
    public required string CreatedBy { get; set; }
    /// <summary>Heure.</summary>
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Caisse comprise dans une remise. Une caisse n'est remise qu'une fois.</summary>
public sealed class BankDepositTill
{
    /// <summary>Fermeture de caisse.</summary>
    public long ClosingId { get; set; }
    /// <summary>Remise.</summary>
    public long DepositId { get; set; }
    /// <summary>Société.</summary>
    public int OrganizationId { get; set; }
}

/// <summary>Ligne d'un relevé de banque importé.</summary>
public sealed class BankLine
{
    /// <summary>Longueur maximale du libellé.</summary>
    public const int LabelMaxLength = 140;
    /// <summary>Longueur maximale de la référence donnée par la banque.</summary>
    public const int ReferenceMaxLength = 40;

    /// <summary>Clé interne.</summary>
    public long Id { get; set; }
    /// <summary>Société.</summary>
    public int OrganizationId { get; set; }
    /// <summary>Date de l'opération.</summary>
    public DateOnly Day { get; set; }
    /// <summary>Libellé.</summary>
    public required string Label { get; set; }
    /// <summary>Référence de la banque, unique dans la société : un relevé importé deux fois ne compte qu'une fois.</summary>
    public required string Reference { get; set; }
    /// <summary>Montant signé : positif quand la banque reçoit.</summary>
    public long AmountMillimes { get; set; }
    /// <summary>Auteur de l'import.</summary>
    public required string ImportedBy { get; set; }
    /// <summary>Heure de l'import.</summary>
    public DateTimeOffset ImportedAt { get; set; }
}

/// <summary>Ce qu'une ligne de banque règle.</summary>
public static class BankMatchKinds
{
    /// <summary>Une remise d'espèces.</summary>
    public const string Deposit = "DEPOSIT";
    /// <summary>Les paiements par carte d'une journée de service.</summary>
    public const string Cards = "CARDS";
    /// <summary>Des frais ou une opération sans rapport avec les ventes.</summary>
    public const string Other = "OTHER";
    /// <summary>Toutes les sortes.</summary>
    public static IReadOnlyList<string> All { get; } = [Deposit, Cards, Other];
}

/// <summary>Rapprochement d'une ligne de banque. Il peut être annulé, jamais modifié ni effacé.</summary>
public sealed class BankMatch
{
    /// <summary>Clé interne.</summary>
    public long Id { get; set; }
    /// <summary>Société.</summary>
    public int OrganizationId { get; set; }
    /// <summary>Ligne de banque.</summary>
    public long BankLineId { get; set; }
    /// <summary>Sorte (<see cref="BankMatchKinds"/>).</summary>
    public required string Kind { get; set; }
    /// <summary>Remise réglée.</summary>
    public long? DepositId { get; set; }
    /// <summary>Journée des paiements par carte réglés.</summary>
    public DateOnly? CardDay { get; set; }
    /// <summary>Montant attendu.</summary>
    public long ExpectedMillimes { get; set; }
    /// <summary>Explication, obligatoire quand le montant diffère.</summary>
    public string? Note { get; set; }
    /// <summary>Comptable.</summary>
    public required string MatchedBy { get; set; }
    /// <summary>Heure.</summary>
    public DateTimeOffset MatchedAt { get; set; }
    /// <summary>Heure d'annulation.</summary>
    public DateTimeOffset? CancelledAt { get; set; }
    /// <summary>Auteur de l'annulation.</summary>
    public string? CancelledBy { get; set; }
    /// <summary>Motif de l'annulation.</summary>
    public string? CancelReason { get; set; }
}

/// <summary>Mois comptable fermé : ses écritures sont figées et ne se recalculent plus.</summary>
public sealed class AccountingMonth
{
    /// <summary>Clé interne.</summary>
    public long Id { get; set; }
    /// <summary>Société.</summary>
    public int OrganizationId { get; set; }
    /// <summary>Premier jour du mois.</summary>
    public DateOnly Month { get; set; }
    /// <summary>Version des réglages utilisée.</summary>
    public int SettingsVersion { get; set; }
    /// <summary>Taux de TVA du mois, en pour mille.</summary>
    public int VatPermille { get; set; }
    /// <summary>Dernière vente comprise : une vente du mois reçue après compte dans le premier mois encore ouvert.</summary>
    public long LastSaleId { get; set; }
    /// <summary>Nombre d'écritures.</summary>
    public int EntryCount { get; set; }
    /// <summary>Total des débits, égal à celui des crédits.</summary>
    public long TotalMillimes { get; set; }
    /// <summary>Empreinte SHA-256 des écritures, chaînée avec celle du mois fermé précédent.</summary>
    public required string EntriesHash { get; set; }
    /// <summary>Comptable.</summary>
    public required string ClosedBy { get; set; }
    /// <summary>Heure.</summary>
    public DateTimeOffset ClosedAt { get; set; }
}

/// <summary>Écriture d'un mois fermé.</summary>
public sealed class AccountingEntry
{
    /// <summary>Longueur maximale du libellé.</summary>
    public const int LabelMaxLength = 160;

    /// <summary>Clé interne.</summary>
    public long Id { get; set; }
    /// <summary>Société.</summary>
    public int OrganizationId { get; set; }
    /// <summary>Mois.</summary>
    public long MonthId { get; set; }
    /// <summary>Numéro dans le mois, à partir de 1.</summary>
    public int Number { get; set; }
    /// <summary>Date.</summary>
    public DateOnly Day { get; set; }
    /// <summary>Journal (<see cref="LedgerJournals"/>).</summary>
    public required string Journal { get; set; }
    /// <summary>Compte.</summary>
    public required string Account { get; set; }
    /// <summary>Libellé.</summary>
    public required string Label { get; set; }
    /// <summary>Débit.</summary>
    public long DebitMillimes { get; set; }
    /// <summary>Crédit.</summary>
    public long CreditMillimes { get; set; }
}
