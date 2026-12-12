namespace Janus.Domain.Cards;

/// <summary>
/// Déclaration de perte ou de vol d'une carte (lot 7.2b-2, ADR-010 §2.7, décisions H7 à H9 et H14). Table en ajout seul :
/// une seule déclaration par carte, jamais modifiée ni supprimée. La déclaration met la carte en opposition dans la même
/// transaction, et l'opposition devient irréversible (trigger sur <c>Cards</c>, 409 <c>card_declared_lost</c> sur le
/// <c>PUT</c> du porte-monnaie). Aucune donnée personnelle.
/// </summary>
public sealed class CardLossDeclaration
{
    /// <summary>Identifiant technique.</summary>
    public long Id { get; set; }
    /// <summary>Organisation de la carte.</summary>
    public int OrganizationId { get; set; }
    /// <summary>Carte déclarée (une seule déclaration par carte).</summary>
    public int CardId { get; set; }
    /// <summary>Motif (<see cref="CardLossReasons"/>).</summary>
    public required string Reason { get; set; }
    /// <summary>Identifiant de la demande, généré par le client (idempotence).</summary>
    public Guid RequestId { get; set; }
    /// <summary>Heure de la déclaration (serveur).</summary>
    public DateTimeOffset DeclaredAt { get; set; }
    /// <summary>Journée de service de la déclaration.</summary>
    public DateOnly ServiceDay { get; set; }
    /// <summary>Administrateur authentifié qui a déclaré.</summary>
    public required string Actor { get; set; }
}

/// <summary>Motifs d'une déclaration (liste fermée, contrainte <c>CK_CardLossDeclarations_Reason</c>, label de métrique).</summary>
public static class CardLossReasons
{
    /// <summary>Carte perdue.</summary>
    public const string Lost = "LOST";
    /// <summary>Carte volée.</summary>
    public const string Stolen = "STOLEN";

    /// <summary>Toutes les valeurs.</summary>
    public static IReadOnlyList<string> All { get; } = [Lost, Stolen];
}

/// <summary>Actions d'audit de carte écrites par une déclaration (<c>CardAuditLogs.Action</c>).</summary>
public static class CardLossAuditActions
{
    /// <summary>Carte mise en opposition par une déclaration de perte ou de vol.</summary>
    public const string Declared = "CARD_LOSS_DECLARED";
}
