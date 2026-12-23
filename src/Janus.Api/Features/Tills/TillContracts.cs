namespace Janus.Api.Features.Tills;

/// <summary>Ouverture d'une caisse.</summary>
/// <param name="RequestId">Clé d'idempotence générée par le guichet.</param>
/// <param name="FloatMillimes">Fond de caisse.</param>
public sealed record TillOpenRequest(Guid RequestId, long? FloatMillimes);

/// <summary>Moyen d'encaissement d'une vente. Le montant n'est pas demandé : c'est celui de la vente signée.</summary>
public sealed record SalePaymentRequest(long? SaleNumber, string? Method);

/// <summary>Fermeture d'une caisse : ce que l'agent a compté.</summary>
/// <param name="RequestId">Clé d'idempotence générée par le guichet.</param>
/// <param name="Pieces">Nombre de billets et de pièces, par valeur en millimes.</param>
/// <param name="CardMillimes">Total imprimé par le terminal de paiement.</param>
/// <param name="Note">Explication de l'agent.</param>
public sealed record TillCloseRequest(Guid RequestId, Dictionary<int, int>? Pieces, long? CardMillimes, string? Note);

/// <summary>
/// Caisse d'un guichet vue par son agent. Avant la fermeture, elle ne dit jamais combien le serveur attend : le comptage est fait à
/// l'aveugle.
/// </summary>
public sealed record TillStateResponse(
    string CounterCode, string CounterLabel, bool Open, DateOnly? ServiceDay, DateTimeOffset? OpenedAt, string? OpenedBy, long? FloatMillimes,
    int SalesSinceOpening, TillClosingView? LastClosing);

/// <summary>Caisse fermée.</summary>
public sealed record TillClosingView(
    long Id, string CounterCode, DateOnly ServiceDay, DateTimeOffset ClosedAt, string ClosedBy, int SaleCount, long FloatMillimes,
    long ExpectedCashMillimes, long CountedCashMillimes, long CashDifferenceMillimes, long ExpectedCardMillimes, long CountedCardMillimes, long CardDifferenceMillimes,
    string Denominations, string? Note);
