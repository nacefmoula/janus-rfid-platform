namespace Janus.Domain.Cards;

/// <summary>Carte émise. Depuis le lot 7.3b (ADR-010), elle ne porte plus d'argent : son solde historique est figé en base.</summary>
public sealed class TransitCard
{
    /// <summary>Identifiant technique.</summary>
    public int Id { get; set; }
    /// <summary>Organisation propriétaire (immuable, isolation multi-organisation).</summary>
    public int OrganizationId { get; set; }
    /// <summary>UID normalisé (majuscules, sans espaces).</summary>
    public required string Uid { get; set; }
    /// <summary>Statut d'exploitation.</summary>
    public CardStatus Status { get; set; }
    /// <summary>Libellé lisible (porteur, abonnement…).</summary>
    public required string Label { get; set; }
    /// <summary>
    /// Solde historique du porte-monnaie retiré, en millimes, figé depuis le lot 7.3b : égal à la somme des écritures du journal
    /// comptable. Un déclencheur refuse toute modification et toute nouvelle carte avec un solde non nul.
    /// </summary>
    public int BalanceMillimes { get; set; }
}
