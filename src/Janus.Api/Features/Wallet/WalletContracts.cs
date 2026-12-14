namespace Janus.Api.Features.Wallet;

/// <summary>Écriture du journal comptable exposée par l'API.</summary>
public sealed record LedgerEntryDto(
    long Id,
    string EntryType,
    int AmountMillimes,
    int BalanceAfterMillimes,
    string Actor,
    string? Reason,
    DateTimeOffset CreatedAt
);
