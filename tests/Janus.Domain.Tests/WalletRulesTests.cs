using Janus.Domain.Wallet;

namespace Janus.Domain.Tests;

public class LedgerIdempotencyKeysTests
{
    private static readonly Guid Id = Guid.Parse("3f2504e0-4f89-41d3-9a0c-0305e82c3301");

    [Fact]
    public void Keys_HaveStableContractualFormats()
    {
        // Formats figés : ils sont stockés dans l'index unique du journal comptable.
        Assert.Equal("fare:TERMINAL-DEMO-01:3f2504e04f8941d39a0c0305e82c3301", LedgerIdempotencyKeys.FareDebit("TERMINAL-DEMO-01", Id));
        Assert.Equal("credit:3f2504e04f8941d39a0c0305e82c3301", LedgerIdempotencyKeys.AdminCredit(Id));
        Assert.Equal("admin-set:3f2504e04f8941d39a0c0305e82c3301", LedgerIdempotencyKeys.AdminSet(Id));
        Assert.Equal("opening:seed:04A1B2C3D4E5F6", LedgerIdempotencyKeys.SeedOpening("04A1B2C3D4E5F6"));
        // Lot 6A.2 (S5) : une clé par écriture carte, identifiée par le compteur de la carte.
        Assert.Equal("edge-credit:42:7", LedgerIdempotencyKeys.EdgeCredit(42, 7));
        Assert.Equal("edge-adjust:42:7", LedgerIdempotencyKeys.EdgeAdjust(42, 7));
        Assert.Equal("edge-gap:42:3-5", LedgerIdempotencyKeys.EdgeGap(42, 3, 5));
        Assert.Equal("edge-late:42:4", LedgerIdempotencyKeys.EdgeLate(42, 4));
    }

    [Fact]
    public void EdgeKeys_FitTheColumn_ForTheLargestIdentifiers()
    {
        Assert.True(LedgerIdempotencyKeys.EdgeGap(int.MaxValue, long.MaxValue - 1, long.MaxValue).Length <= JanusSchemaLimits.LedgerIdempotencyKeyMaxLength);
    }

    [Fact]
    public void EntryTypes_AreFrozen_AndFitTheColumn()
    {
        // Valeurs de la contrainte CK_WalletLedgerEntries_EntryType : une nouvelle valeur impose une migration.
        Assert.Equal(["OPENING_BALANCE", "FARE_DEBIT", "ADMIN_CREDIT", "ADMIN_ADJUSTMENT", "ACTION_CREDIT", "RECONCILIATION_ADJUSTMENT"], LedgerEntryTypes.All);
        Assert.All(LedgerEntryTypes.All, t => Assert.True(t.Length <= JanusSchemaLimits.LedgerEntryTypeMaxLength));
    }

    [Fact]
    public void FareDebitKey_FitsTheColumnForTheLongestTerminalId()
    {
        var key = LedgerIdempotencyKeys.FareDebit(new string('T', 80), Id);

        Assert.True(key.Length <= JanusSchemaLimits.LedgerIdempotencyKeyMaxLength);
    }
}
