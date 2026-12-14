namespace Janus.Domain.Cards;

/// <summary>Motif de refus du rattachement d'une carte à une organisation.</summary>
public enum CardOrganizationRejection
{
    /// <summary>Aucun refus.</summary>
    None,
    /// <summary>Organisation demandée différente de celle de la carte existante (une carte ne change jamais d'organisation).</summary>
    OrganizationMismatch
}

/// <summary>
/// Règles de rattachement d'une carte à son organisation émettrice. Une carte ne naît que d'une vente <c>CARD_ISSUE</c>
/// (lot 7.3b), dans l'organisation du guichet.
/// </summary>
public static class CardOrganizationPolicy
{
    /// <summary>Vérifie qu'une mise à jour ne tente pas de déplacer une carte existante vers une autre organisation.</summary>
    public static CardOrganizationRejection ValidateForExistingCard(int? requestedOrganizationId, int cardOrganizationId) =>
        requestedOrganizationId is int requested && requested != cardOrganizationId
            ? CardOrganizationRejection.OrganizationMismatch
            : CardOrganizationRejection.None;
}
