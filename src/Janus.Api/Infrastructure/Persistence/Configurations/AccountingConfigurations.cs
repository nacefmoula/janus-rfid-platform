using Janus.Domain;
using Janus.Domain.Accounting;
using Janus.Domain.Organizations;
using Janus.Domain.Tills;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Janus.Api.Infrastructure.Persistence.Configurations;

// Comptabilité : réglages, validations de caisse, remises, relevé de banque, rapprochements et mois fermés. Tout est en ajout seul
// (triggers de la migration AddFieldTillsAndAccounting), sauf l'annulation d'un rapprochement, une seule fois.

internal sealed class AccountingSettingsConfiguration : IEntityTypeConfiguration<AccountingSettings>
{
    public void Configure(EntityTypeBuilder<AccountingSettings> e)
    {
        e.ToTable("AccountingSettings", t =>
        {
            t.HasCheckConstraint("CK_AccountingSettings_Version", "\"Version\" >= 1");
            t.HasCheckConstraint("CK_AccountingSettings_Vat", $"\"VatPermille\" BETWEEN 0 AND {AccountingRules.MaxVatPermille}");
        });
        e.HasKey(x => x.Id);
        e.HasIndex(x => new { x.OrganizationId, x.Version }).IsUnique();
        foreach (var account in new[]
                 {
                     nameof(AccountingSettings.CashAccount), nameof(AccountingSettings.BankAccount), nameof(AccountingSettings.CardAccount),
                     nameof(AccountingSettings.SalesAccount), nameof(AccountingSettings.DeferredAccount), nameof(AccountingSettings.VatAccount),
                     nameof(AccountingSettings.DifferenceAccount)
                 })
            e.Property(account).HasMaxLength(AccountingRules.AccountMaxLength).IsRequired();
        e.Property(x => x.Reason).HasMaxLength(JanusSchemaLimits.AuditReasonMaxLength).IsRequired();
        e.Property(x => x.CreatedBy).HasMaxLength(JanusSchemaLimits.LedgerActorMaxLength).IsRequired();
        e.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class TillReviewConfiguration : IEntityTypeConfiguration<TillReview>
{
    public void Configure(EntityTypeBuilder<TillReview> e)
    {
        e.ToTable("TillReviews", t => t.HasCheckConstraint("CK_TillReviews_Recount", "\"RecountedCashMillimes\" IS NULL OR \"RecountedCashMillimes\" >= 0"));
        e.HasKey(x => x.Id);
        e.HasIndex(x => x.ClosingId).IsUnique();
        e.Property(x => x.Note).HasMaxLength(AccountingRules.NoteMaxLength);
        e.Property(x => x.ReviewedBy).HasMaxLength(JanusSchemaLimits.LedgerActorMaxLength).IsRequired();
        e.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<TillClosing>().WithMany().HasForeignKey(x => new { x.ClosingId, x.OrganizationId })
            .HasPrincipalKey(c => new { c.Id, c.OrganizationId }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class BankDepositConfiguration : IEntityTypeConfiguration<BankDeposit>
{
    public void Configure(EntityTypeBuilder<BankDeposit> e)
    {
        e.ToTable("BankDeposits", t => t.HasCheckConstraint("CK_BankDeposits_Amount", "\"AmountMillimes\" > 0"));
        e.HasKey(x => x.Id);
        e.HasAlternateKey(x => new { x.Id, x.OrganizationId }).HasName("AK_BankDeposits_Id_OrganizationId");
        e.HasIndex(x => new { x.OrganizationId, x.Reference }).IsUnique();
        e.HasIndex(x => new { x.OrganizationId, x.RequestId }).IsUnique();
        e.HasIndex(x => new { x.OrganizationId, x.Day });
        e.Property(x => x.Reference).HasMaxLength(BankDeposit.ReferenceMaxLength).IsRequired();
        e.Property(x => x.CreatedBy).HasMaxLength(JanusSchemaLimits.LedgerActorMaxLength).IsRequired();
        e.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class BankDepositTillConfiguration : IEntityTypeConfiguration<BankDepositTill>
{
    public void Configure(EntityTypeBuilder<BankDepositTill> e)
    {
        e.ToTable("BankDepositTills");
        // La clé est la caisse : elle ne peut pas être remise deux fois.
        e.HasKey(x => x.ClosingId);
        e.Property(x => x.ClosingId).ValueGeneratedNever();
        e.HasIndex(x => x.DepositId);
        e.HasOne<TillClosing>().WithMany().HasForeignKey(x => new { x.ClosingId, x.OrganizationId })
            .HasPrincipalKey(c => new { c.Id, c.OrganizationId }).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<BankDeposit>().WithMany().HasForeignKey(x => new { x.DepositId, x.OrganizationId })
            .HasPrincipalKey(d => new { d.Id, d.OrganizationId }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class BankLineConfiguration : IEntityTypeConfiguration<BankLine>
{
    public void Configure(EntityTypeBuilder<BankLine> e)
    {
        e.ToTable("BankLines", t => t.HasCheckConstraint("CK_BankLines_Amount", "\"AmountMillimes\" <> 0"));
        e.HasKey(x => x.Id);
        e.HasAlternateKey(x => new { x.Id, x.OrganizationId }).HasName("AK_BankLines_Id_OrganizationId");
        e.HasIndex(x => new { x.OrganizationId, x.Reference }).IsUnique();
        e.HasIndex(x => new { x.OrganizationId, x.Day });
        e.Property(x => x.Label).HasMaxLength(BankLine.LabelMaxLength).IsRequired();
        e.Property(x => x.Reference).HasMaxLength(BankLine.ReferenceMaxLength).IsRequired();
        e.Property(x => x.ImportedBy).HasMaxLength(JanusSchemaLimits.LedgerActorMaxLength).IsRequired();
        e.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class BankMatchConfiguration : IEntityTypeConfiguration<BankMatch>
{
    private const string Open = "\"CancelledAt\" IS NULL";

    public void Configure(EntityTypeBuilder<BankMatch> e)
    {
        e.ToTable("BankMatches", t =>
        {
            t.HasCheckConstraint("CK_BankMatches_Kind",
                "(\"Kind\" = 'DEPOSIT' AND \"DepositId\" IS NOT NULL AND \"CardDay\" IS NULL) OR (\"Kind\" = 'CARDS' AND \"DepositId\" IS NULL AND \"CardDay\" IS NOT NULL) "
                + "OR (\"Kind\" = 'OTHER' AND \"DepositId\" IS NULL AND \"CardDay\" IS NULL)");
            t.HasCheckConstraint("CK_BankMatches_Cancelled",
                "(\"CancelledAt\" IS NULL) = (\"CancelledBy\" IS NULL) AND (\"CancelledAt\" IS NULL) = (\"CancelReason\" IS NULL)");
        });
        e.HasKey(x => x.Id);
        // Une ligne, une remise et une journée de carte ne sont rapprochées qu'une fois tant que le rapprochement tient.
        e.HasIndex(x => x.BankLineId).IsUnique().HasFilter(Open);
        e.HasIndex(x => x.DepositId).IsUnique().HasFilter(Open + " AND \"DepositId\" IS NOT NULL");
        e.HasIndex(x => new { x.OrganizationId, x.CardDay }).IsUnique().HasFilter(Open + " AND \"CardDay\" IS NOT NULL");
        e.Property(x => x.Kind).HasMaxLength(JanusSchemaLimits.SaleCodeMaxLength).IsRequired();
        e.Property(x => x.Note).HasMaxLength(AccountingRules.NoteMaxLength);
        e.Property(x => x.MatchedBy).HasMaxLength(JanusSchemaLimits.LedgerActorMaxLength).IsRequired();
        e.Property(x => x.CancelledBy).HasMaxLength(JanusSchemaLimits.LedgerActorMaxLength);
        e.Property(x => x.CancelReason).HasMaxLength(JanusSchemaLimits.AuditReasonMaxLength);
        e.HasOne<BankLine>().WithMany().HasForeignKey(x => new { x.BankLineId, x.OrganizationId })
            .HasPrincipalKey(l => new { l.Id, l.OrganizationId }).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<BankDeposit>().WithMany().HasForeignKey(x => new { x.DepositId, x.OrganizationId })
            .HasPrincipalKey(d => new { d.Id, d.OrganizationId }).IsRequired(false).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class AccountingMonthConfiguration : IEntityTypeConfiguration<AccountingMonth>
{
    public void Configure(EntityTypeBuilder<AccountingMonth> e)
    {
        e.ToTable("AccountingMonths", t => t.HasCheckConstraint("CK_AccountingMonths_Month", "EXTRACT(DAY FROM \"Month\") = 1"));
        e.HasKey(x => x.Id);
        e.HasAlternateKey(x => new { x.Id, x.OrganizationId }).HasName("AK_AccountingMonths_Id_OrganizationId");
        e.HasIndex(x => new { x.OrganizationId, x.Month }).IsUnique();
        e.Property(x => x.EntriesHash).HasMaxLength(JanusSchemaLimits.Sha256HexLength).IsFixedLength().IsRequired();
        e.Property(x => x.ClosedBy).HasMaxLength(JanusSchemaLimits.LedgerActorMaxLength).IsRequired();
        e.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class AccountingEntryConfiguration : IEntityTypeConfiguration<AccountingEntry>
{
    /// <summary>Longueur maximale d'un code de journal.</summary>
    private const int JournalMaxLength = 4;

    public void Configure(EntityTypeBuilder<AccountingEntry> e)
    {
        e.ToTable("AccountingEntries", t => t.HasCheckConstraint("CK_AccountingEntries_Side",
            "(\"DebitMillimes\" > 0 AND \"CreditMillimes\" = 0) OR (\"DebitMillimes\" = 0 AND \"CreditMillimes\" > 0)"));
        e.HasKey(x => x.Id);
        e.HasIndex(x => new { x.MonthId, x.Number }).IsUnique();
        e.Property(x => x.Journal).HasMaxLength(JournalMaxLength).IsRequired();
        e.Property(x => x.Account).HasMaxLength(AccountingRules.AccountMaxLength).IsRequired();
        e.Property(x => x.Label).HasMaxLength(AccountingEntry.LabelMaxLength).IsRequired();
        e.HasOne<AccountingMonth>().WithMany().HasForeignKey(x => new { x.MonthId, x.OrganizationId })
            .HasPrincipalKey(m => new { m.Id, m.OrganizationId }).OnDelete(DeleteBehavior.Restrict);
    }
}
