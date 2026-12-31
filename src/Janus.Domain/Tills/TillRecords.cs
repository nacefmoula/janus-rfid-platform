namespace Janus.Domain.Tills;

/// <summary>Moyens d'encaissement au guichet.</summary>
public static class PaymentMethods
{
    /// <summary>Espèces. Une vente sans moyen déclaré compte en espèces : l'agent en répond.</summary>
    public const string Cash = "CASH";
    /// <summary>Carte bancaire.</summary>
    public const string BankCard = "CARD";
    /// <summary>Tous les moyens.</summary>
    public static IReadOnlyList<string> All { get; } = [Cash, BankCard];
}

/// <summary>
/// Moyen d'encaissement d'une vente, tenu hors de la ligne signée. Il ne porte aucun montant : le montant est celui de la vente
/// signée, retrouvée par son guichet et son numéro, même si elle arrive plus tard.
/// </summary>
public sealed class SalePayment
{
    /// <summary>Clé interne.</summary>
    public long Id { get; set; }
    /// <summary>Société.</summary>
    public int OrganizationId { get; set; }
    /// <summary>Guichet.</summary>
    public int CounterId { get; set; }
    /// <summary>Numéro de vente du guichet.</summary>
    public long SaleNumber { get; set; }
    /// <summary>Moyen (<see cref="PaymentMethods"/>).</summary>
    public required string Method { get; set; }
    /// <summary>Agent.</summary>
    public required string RecordedBy { get; set; }
    /// <summary>Heure d'enregistrement.</summary>
    public DateTimeOffset RecordedAt { get; set; }
}

/// <summary>
/// Titre numérique vendu au guichet (ADR-020), en ajout seul. Il est rattaché à une caisse ouverte : sa clôture compte cet argent, avec
/// celui des autres ventes. Un titre délivré sans cette ligne a été payé en ligne.
/// </summary>
public sealed class CounterPassSale
{
    /// <summary>Clé interne.</summary>
    public long Id { get; set; }
    /// <summary>Société.</summary>
    public int OrganizationId { get; set; }
    /// <summary>Guichet.</summary>
    public int CounterId { get; set; }
    /// <summary>Code du guichet.</summary>
    public required string CounterCode { get; set; }
    /// <summary>Caisse ouverte au moment de la vente.</summary>
    public long OpeningId { get; set; }
    /// <summary>Titre vendu : une seule vente par titre.</summary>
    public long PassId { get; set; }
    /// <summary>Montant encaissé, en millimes.</summary>
    public int AmountMillimes { get; set; }
    /// <summary>Moyen (<see cref="PaymentMethods"/>) ; null si le titre est gratuit.</summary>
    public string? Method { get; set; }
    /// <summary>Agent.</summary>
    public required string SoldBy { get; set; }
    /// <summary>Heure de la vente.</summary>
    public DateTimeOffset SoldAt { get; set; }
}

/// <summary>Ouverture d'une caisse avec son fond. Une caisse est ouverte tant qu'aucune fermeture ne la cite.</summary>
public sealed class TillOpening
{
    /// <summary>Clé interne.</summary>
    public long Id { get; set; }
    /// <summary>Société.</summary>
    public int OrganizationId { get; set; }
    /// <summary>Guichet.</summary>
    public int CounterId { get; set; }
    /// <summary>Clé d'idempotence.</summary>
    public Guid RequestId { get; set; }
    /// <summary>Journée de service.</summary>
    public DateOnly ServiceDay { get; set; }
    /// <summary>Fond de caisse, en millimes.</summary>
    public long FloatMillimes { get; set; }
    /// <summary>Agent.</summary>
    public required string OpenedBy { get; set; }
    /// <summary>Heure d'ouverture.</summary>
    public DateTimeOffset OpenedAt { get; set; }
}

/// <summary>
/// Fermeture d'une caisse : ce que l'agent a compté sans connaître le montant attendu, et ce que le serveur attendait. Elle ne se
/// modifie plus. Les fermetures d'un guichet couvrent ses numéros de vente sans trou ni recouvrement.
/// </summary>
public sealed class TillClosing
{
    /// <summary>Longueur maximale de l'explication de l'agent.</summary>
    public const int NoteMaxLength = 300;

    /// <summary>Clé interne.</summary>
    public long Id { get; set; }
    /// <summary>Société.</summary>
    public int OrganizationId { get; set; }
    /// <summary>Guichet.</summary>
    public int CounterId { get; set; }
    /// <summary>Code du guichet.</summary>
    public required string CounterCode { get; set; }
    /// <summary>Ouverture fermée.</summary>
    public long OpeningId { get; set; }
    /// <summary>Clé d'idempotence.</summary>
    public Guid RequestId { get; set; }
    /// <summary>Journée de service de l'ouverture.</summary>
    public DateOnly ServiceDay { get; set; }
    /// <summary>Premier numéro de vente couvert.</summary>
    public long FirstSaleNumber { get; set; }
    /// <summary>Dernier numéro de vente couvert ; inférieur au premier si aucune vente n'est couverte.</summary>
    public long LastSaleNumber { get; set; }
    /// <summary>Ventes reçues dans cet intervalle à la fermeture.</summary>
    public int SaleCount { get; set; }
    /// <summary>Fond de caisse.</summary>
    public long FloatMillimes { get; set; }
    /// <summary>Espèces attendues : fond compris.</summary>
    public long ExpectedCashMillimes { get; set; }
    /// <summary>Carte bancaire attendue.</summary>
    public long ExpectedCardMillimes { get; set; }
    /// <summary>Espèces comptées, fond compris.</summary>
    public long CountedCashMillimes { get; set; }
    /// <summary>Total du terminal de paiement.</summary>
    public long CountedCardMillimes { get; set; }
    /// <summary>Comptage, coupure par coupure : <c>50000x3,20000x12</c>.</summary>
    public required string Denominations { get; set; }
    /// <summary>Explication de l'agent.</summary>
    public string? Note { get; set; }
    /// <summary>Agent.</summary>
    public required string ClosedBy { get; set; }
    /// <summary>Heure de fermeture.</summary>
    public DateTimeOffset ClosedAt { get; set; }
}
