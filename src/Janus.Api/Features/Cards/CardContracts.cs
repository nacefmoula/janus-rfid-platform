namespace Janus.Api.Features.Cards;

/// <summary>Mise à jour d'une carte existante (lot 7.3b, ADR-010 R2) : statut, libellé et motif seulement.</summary>
/// <param name="BalanceMillimes">Retiré au lot 7.3b : présent, la requête est refusée (400 wallet_removed).</param>
/// <param name="Status">Statut cible (Active ou Revoked) ; absent = inchangé.</param>
/// <param name="Label">Libellé ; absent = inchangé.</param>
/// <param name="Reason">Motif d'audit.</param>
/// <param name="ExpectedBalanceMillimes">Retiré au lot 7.3b : présent, la requête est refusée (400 wallet_removed).</param>
/// <param name="OrganizationCode">
/// Organisation de la carte (LOT-5A) : absent = inchangé, différent = 409 organization_mismatch (une carte ne change jamais
/// d'organisation).
/// </param>
public sealed record CardUpdateRequest(int? BalanceMillimes, string? Status, string? Label, string? Reason = null, int? ExpectedBalanceMillimes = null, string? OrganizationCode = null);

/// <summary>Vue administrateur d'une carte dans l'inventaire (sans montant depuis le lot 7.3b, R3).</summary>
public sealed record AdminTransitCardDto(
    string Uid,
    string Status,
    string Label
);

/// <summary>Entrée d'audit administratif exposée par l'API.</summary>
public sealed record CardAuditLogDto(
    long Id,
    string Action,
    int? PreviousBalanceMillimes,
    int NewBalanceMillimes,
    string? PreviousStatus,
    string NewStatus,
    string? Reason,
    string Actor,
    DateTimeOffset CreatedAt
);
