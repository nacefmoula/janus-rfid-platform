using Janus.Domain;
using Janus.Domain.Accounts;
using Janus.Domain.Catalog;
using Janus.Domain.Holders;
using Janus.Domain.OnlineSales;
using Janus.Domain.Organizations;
using Janus.Domain.Passes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Janus.Api.Infrastructure.Persistence.Configurations;

// ADR-018 et ADR-019 : dossiers en ligne. Seules les colonnes listées dans les droits de janus_runtime se modifient ; aucune ligne
// ne se supprime, une image s'efface en vidant sa colonne.

internal sealed class SubscriptionApplicationConfiguration : IEntityTypeConfiguration<SubscriptionApplication>
{
    public void Configure(EntityTypeBuilder<SubscriptionApplication> e)
    {
        e.ToTable("SubscriptionApplications", t =>
        {
            t.HasCheckConstraint("CK_SubscriptionApplications_Status", $"\"Status\" IN ({AccountConfiguration.SqlList(ApplicationStatuses.All)})");
            t.HasCheckConstraint("CK_SubscriptionApplications_Reason", $"\"DecisionReason\" IS NULL OR \"DecisionReason\" IN ({AccountConfiguration.SqlList(ApplicationReasons.All)})");
            // Un dossier accordé ou délivré a toujours son prix.
            t.HasCheckConstraint("CK_SubscriptionApplications_Price", "(\"PriceMillimes\" IS NOT NULL AND \"PriceMillimes\" >= 0 AND \"GridVersion\" IS NOT NULL) OR \"Status\" NOT IN ('APPROVED', 'ISSUED')");
        });
        e.HasKey(x => x.Id);
        e.HasAlternateKey(x => new { x.Id, x.OrganizationId }).HasName("AK_SubscriptionApplications_Id_OrganizationId");
        e.HasIndex(x => new { x.OrganizationId, x.RequestId }).IsUnique();
        e.HasIndex(x => new { x.OrganizationId, x.Status, x.Id });
        // ADR-018, décision 11 : un seul dossier ouvert par personne.
        e.HasIndex(x => x.HolderId).IsUnique().HasFilter($"\"Status\" IN ({AccountConfiguration.SqlList(ApplicationStatuses.Open)})").HasDatabaseName("IX_SubscriptionApplications_OneOpen");
        e.HasIndex(x => new { x.HolderId, x.Id });
        e.Property(x => x.Status).HasMaxLength(JanusSchemaLimits.SaleCodeMaxLength).IsRequired();
        e.Property(x => x.GuardianName).HasMaxLength(JanusSchemaLimits.HolderNameMaxLength * 2);
        e.Property(x => x.DecidedBy).HasMaxLength(JanusSchemaLimits.LedgerActorMaxLength);
        e.Property(x => x.DecisionReason).HasMaxLength(JanusSchemaLimits.SaleCodeMaxLength);
        e.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<Holder>().WithMany().HasForeignKey(x => new { x.HolderId, x.OrganizationId }).HasPrincipalKey(h => new { h.Id, h.OrganizationId }).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<Profile>().WithMany().HasForeignKey(x => x.ProfileId).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<HolderProof>().WithMany().HasForeignKey(x => x.ProofId).IsRequired(false).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ApplicationFileConfiguration : IEntityTypeConfiguration<ApplicationFile>
{
    public void Configure(EntityTypeBuilder<ApplicationFile> e)
    {
        e.ToTable("ApplicationFiles", t =>
        {
            t.HasCheckConstraint("CK_ApplicationFiles_Kind", $"\"Kind\" IN ({AccountConfiguration.SqlList(ApplicationFileKinds.All)})");
            t.HasCheckConstraint("CK_ApplicationFiles_Verdict", $"\"Verdict\" IS NULL OR \"Verdict\" IN ({AccountConfiguration.SqlList(PhotoVerdicts.All)})");
            t.HasCheckConstraint("CK_ApplicationFiles_DocumentType", $"(\"Kind\" = 'PROOF') = (\"DocumentType\" IS NOT NULL) AND (\"DocumentType\" IS NULL OR \"DocumentType\" IN ({AccountConfiguration.SqlList(ProofDocumentTypes.All)}))");
            // Effacée si et seulement si l'image est vide.
            t.HasCheckConstraint("CK_ApplicationFiles_Erasure", "(\"Content\" IS NULL) = (\"ErasedAt\" IS NOT NULL)");
        });
        e.HasKey(x => x.Id);
        e.HasIndex(x => new { x.ApplicationId, x.Id });
        e.Property(x => x.Kind).HasMaxLength(JanusSchemaLimits.SaleCodeMaxLength).IsRequired();
        e.Property(x => x.DocumentType).HasMaxLength(JanusSchemaLimits.SaleCodeMaxLength);
        e.Property(x => x.Verdict).HasMaxLength(JanusSchemaLimits.SaleCodeMaxLength);
        e.Property(x => x.Issues).HasMaxLength(JanusSchemaLimits.EdgeAnomalyDetailMaxLength);
        e.HasOne<SubscriptionApplication>().WithMany().HasForeignKey(x => new { x.ApplicationId, x.OrganizationId })
            .HasPrincipalKey(a => new { a.Id, a.OrganizationId }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ApplicationEventConfiguration : IEntityTypeConfiguration<ApplicationEvent>
{
    public void Configure(EntityTypeBuilder<ApplicationEvent> e)
    {
        e.ToTable("ApplicationEvents", t => t.HasCheckConstraint("CK_ApplicationEvents_Type", $"\"Type\" IN ({AccountConfiguration.SqlList(ApplicationEventTypes.All)})"));
        e.HasKey(x => x.Id);
        e.HasIndex(x => new { x.ApplicationId, x.Id });
        e.Property(x => x.Type).HasMaxLength(JanusSchemaLimits.SaleCodeMaxLength).IsRequired();
        e.Property(x => x.Detail).HasMaxLength(JanusSchemaLimits.EdgeAnomalyDetailMaxLength);
        e.Property(x => x.Actor).HasMaxLength(JanusSchemaLimits.LedgerActorMaxLength).IsRequired();
        e.HasOne<SubscriptionApplication>().WithMany().HasForeignKey(x => new { x.ApplicationId, x.OrganizationId })
            .HasPrincipalKey(a => new { a.Id, a.OrganizationId }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class OnlinePaymentConfiguration : IEntityTypeConfiguration<OnlinePayment>
{
    public void Configure(EntityTypeBuilder<OnlinePayment> e)
    {
        e.ToTable("OnlinePayments", t =>
        {
            t.HasCheckConstraint("CK_OnlinePayments_Provider", $"\"Provider\" IN ({AccountConfiguration.SqlList(PaymentProviders.All)})");
            t.HasCheckConstraint("CK_OnlinePayments_Status", $"\"Status\" IN ({AccountConfiguration.SqlList(PaymentStatuses.All)})");
            t.HasCheckConstraint("CK_OnlinePayments_Refund", "(\"Status\" = 'REFUNDED') = (\"RefundedAt\" IS NOT NULL) AND (\"RefundedAt\" IS NULL) = (\"RefundedBy\" IS NULL)");
            t.HasCheckConstraint("CK_OnlinePayments_Method", $"\"Method\" IS NULL OR \"Method\" IN ({AccountConfiguration.SqlList(OnlinePaymentMethods.All)})");
            t.HasCheckConstraint("CK_OnlinePayments_Amount", "\"AmountMillimes\" > 0");
        });
        e.HasKey(x => x.Id);
        e.HasIndex(x => x.Reference).IsUnique();
        e.HasIndex(x => new { x.Provider, x.ProviderPaymentId }).IsUnique();
        // Un dossier ne se paie qu'une fois : un second paiement reçu est à rembourser.
        e.HasIndex(x => x.ApplicationId).IsUnique().HasFilter("\"Status\" = 'PAID'").HasDatabaseName("IX_OnlinePayments_OnePaid");
        e.HasIndex(x => new { x.Status, x.CreatedAt });
        e.Property(x => x.Provider).HasMaxLength(JanusSchemaLimits.SaleCodeMaxLength).IsRequired();
        e.Property(x => x.ProviderPaymentId).HasMaxLength(JanusSchemaLimits.EdgeCodeMaxLength).IsRequired();
        e.Property(x => x.PaymentUrl).HasMaxLength(1024).IsRequired();
        e.Property(x => x.RefundedBy).HasMaxLength(JanusSchemaLimits.LedgerActorMaxLength);
        e.Property(x => x.Status).HasMaxLength(JanusSchemaLimits.SaleCodeMaxLength).IsRequired();
        e.Property(x => x.Method).HasMaxLength(JanusSchemaLimits.SaleCodeMaxLength);
        e.HasOne<SubscriptionApplication>().WithMany().HasForeignKey(x => new { x.ApplicationId, x.OrganizationId })
            .HasPrincipalKey(a => new { a.Id, a.OrganizationId }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class DigitalPassConfiguration : IEntityTypeConfiguration<DigitalPass>
{
    public void Configure(EntityTypeBuilder<DigitalPass> e)
    {
        e.ToTable("DigitalPasses", t =>
        {
            t.HasCheckConstraint("CK_DigitalPasses_Days", "\"FirstServiceDay\" <= \"LastServiceDay\"");
            t.HasCheckConstraint("CK_DigitalPasses_Amount", "\"AmountMillimes\" >= 0");
            t.HasCheckConstraint("CK_DigitalPasses_Block", "(\"BlockedAt\" IS NULL) = (\"BlockedBy\" IS NULL) AND (\"BlockedAt\" IS NULL) = (\"BlockReason\" IS NULL)");
        });
        e.HasKey(x => x.Id);
        e.HasAlternateKey(x => new { x.Id, x.OrganizationId }).HasName("AK_DigitalPasses_Id_OrganizationId");
        e.HasIndex(x => x.ApplicationId).IsUnique();
        e.HasIndex(x => new { x.HolderId, x.LastServiceDay });
        e.HasIndex(x => new { x.OrganizationId, x.SoldOn });
        e.Property(x => x.ProductCode).HasMaxLength(JanusSchemaLimits.NetworkCodeMaxLength).IsRequired();
        e.Property(x => x.ProfileCode).HasMaxLength(JanusSchemaLimits.NetworkCodeMaxLength).IsRequired();
        e.Property(x => x.ProfileNature).HasMaxLength(JanusSchemaLimits.SaleCodeMaxLength).IsRequired();
        e.Property(x => x.Variant).HasMaxLength(JanusSchemaLimits.SaleCodeMaxLength).IsRequired();
        e.Property(x => x.Perimeter).HasMaxLength(PassPerimeter.MaxLength).IsRequired();
        e.Property(x => x.BlockedBy).HasMaxLength(JanusSchemaLimits.LedgerActorMaxLength);
        e.Property(x => x.BlockReason).HasMaxLength(JanusSchemaLimits.AuditReasonMaxLength);
        e.HasOne<Holder>().WithMany().HasForeignKey(x => new { x.HolderId, x.OrganizationId }).HasPrincipalKey(h => new { h.Id, h.OrganizationId }).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<SubscriptionApplication>().WithMany().HasForeignKey(x => new { x.ApplicationId, x.OrganizationId })
            .HasPrincipalKey(a => new { a.Id, a.OrganizationId }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class PassCredentialConfiguration : IEntityTypeConfiguration<PassCredential>
{
    public void Configure(EntityTypeBuilder<PassCredential> e)
    {
        e.ToTable("PassCredentials", t =>
        {
            t.HasCheckConstraint("CK_PassCredentials_Kind", $"\"Kind\" IN ({AccountConfiguration.SqlList(PassKinds.All)})");
            t.HasCheckConstraint("CK_PassCredentials_DeviceKey", "(\"Kind\" = 'MOBILE') = (\"DeviceKey\" IS NOT NULL)");
        });
        e.HasKey(x => x.Id);
        e.HasIndex(x => x.Code).IsUnique();
        // ADR-017, décision 5 : un seul téléphone et une seule feuille en service.
        e.HasIndex(x => new { x.PassId, x.Kind }).IsUnique().HasFilter("\"RevokedAt\" IS NULL").HasDatabaseName("IX_PassCredentials_OneInUse");
        e.HasIndex(x => new { x.OrganizationId, x.ExpiresAt }).HasFilter("\"RevokedAt\" IS NOT NULL");
        e.Property(x => x.Code).HasMaxLength(PassTicketFormat.CredentialCodeLength).IsRequired();
        e.Property(x => x.Kind).HasMaxLength(JanusSchemaLimits.SaleCodeMaxLength).IsRequired();
        e.Property(x => x.DeviceKey).HasMaxLength(PassKeys.PointLength);
        e.Property(x => x.IssuedBy).HasMaxLength(JanusSchemaLimits.LedgerActorMaxLength).IsRequired();
        e.HasOne<DigitalPass>().WithMany().HasForeignKey(x => new { x.PassId, x.OrganizationId }).HasPrincipalKey(p => new { p.Id, p.OrganizationId }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class VehicleConfiguration : IEntityTypeConfiguration<Vehicle>
{
    public void Configure(EntityTypeBuilder<Vehicle> e)
    {
        e.ToTable("Vehicles");
        e.HasKey(x => x.Id);
        e.HasIndex(x => new { x.OrganizationId, x.Code }).IsUnique();
        e.Property(x => x.Code).HasMaxLength(JanusSchemaLimits.NetworkCodeMaxLength).IsRequired();
        e.Property(x => x.LineCode).HasMaxLength(JanusSchemaLimits.NetworkCodeMaxLength);
        e.Property(x => x.CreatedBy).HasMaxLength(JanusSchemaLimits.LedgerActorMaxLength).IsRequired();
        e.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class BoardingConfiguration : IEntityTypeConfiguration<Boarding>
{
    public void Configure(EntityTypeBuilder<Boarding> e)
    {
        e.ToTable("Boardings");
        e.HasKey(x => x.Id);
        e.HasIndex(x => new { x.PassId, x.RequestId }).IsUnique();
        e.HasIndex(x => new { x.OrganizationId, x.ServiceDay, x.VehicleId });
        e.Property(x => x.LineCode).HasMaxLength(JanusSchemaLimits.NetworkCodeMaxLength);
        e.HasOne<DigitalPass>().WithMany().HasForeignKey(x => new { x.PassId, x.OrganizationId }).HasPrincipalKey(p => new { p.Id, p.OrganizationId }).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<Vehicle>().WithMany().HasForeignKey(x => x.VehicleId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class PassPassageConfiguration : IEntityTypeConfiguration<PassPassage>
{
    public void Configure(EntityTypeBuilder<PassPassage> e)
    {
        e.ToTable("PassPassages", t =>
        {
            t.HasCheckConstraint("CK_PassPassages_Reason", $"\"Reason\" IN ({AccountConfiguration.SqlList(PassPassageReasons.All)})");
            t.HasCheckConstraint("CK_PassPassages_Accepted", $"\"Accepted\" = (\"Reason\" = '{PassReasons.Valid}')");
            t.HasCheckConstraint("CK_PassPassages_Flag", $"\"Flag\" IS NULL OR \"Flag\" IN ({AccountConfiguration.SqlList(PassPassageFlags.All)})");
        });
        e.HasKey(x => x.Id);
        e.HasIndex(x => new { x.TerminalId, x.EventId }).IsUnique();
        e.HasIndex(x => new { x.PassId, x.OccurredAt });
        e.HasIndex(x => new { x.OrganizationId, x.ServiceDay });
        e.Property(x => x.TerminalId).HasMaxLength(JanusSchemaLimits.TerminalCodeMaxLength).IsRequired();
        e.Property(x => x.CredentialCode).HasMaxLength(PassTicketFormat.CredentialCodeLength);
        e.Property(x => x.Reason).HasMaxLength(JanusSchemaLimits.SaleCodeMaxLength).IsRequired();
        e.Property(x => x.LineCode).HasMaxLength(JanusSchemaLimits.NetworkCodeMaxLength).IsRequired();
        e.Property(x => x.SectionCode).HasMaxLength(JanusSchemaLimits.NetworkCodeMaxLength).IsRequired();
        e.Property(x => x.SectionSource).HasMaxLength(JanusSchemaLimits.SaleCodeMaxLength).IsRequired();
        e.Property(x => x.Flag).HasMaxLength(JanusSchemaLimits.SaleCodeMaxLength);
        e.HasOne<DigitalPass>().WithMany().HasForeignKey(x => new { x.PassId, x.OrganizationId }).HasPrincipalKey(p => new { p.Id, p.OrganizationId })
            .IsRequired(false).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class PassCheckConfiguration : IEntityTypeConfiguration<PassCheck>
{
    public void Configure(EntityTypeBuilder<PassCheck> e)
    {
        e.ToTable("PassChecks", t => t.HasCheckConstraint("CK_PassChecks_Reason", $"\"Reason\" IN ({AccountConfiguration.SqlList(PassReasons.All)})"));
        e.HasKey(x => x.Id);
        e.HasIndex(x => new { x.AccountId, x.RequestId }).IsUnique();
        e.HasIndex(x => new { x.PassId, x.CheckedAt });
        e.HasIndex(x => new { x.OrganizationId, x.ServiceDay });
        e.Property(x => x.CredentialCode).HasMaxLength(PassTicketFormat.CredentialCodeLength);
        e.Property(x => x.LineCode).HasMaxLength(JanusSchemaLimits.NetworkCodeMaxLength).IsRequired();
        e.Property(x => x.SectionCode).HasMaxLength(JanusSchemaLimits.NetworkCodeMaxLength).IsRequired();
        e.Property(x => x.Reason).HasMaxLength(JanusSchemaLimits.SaleCodeMaxLength).IsRequired();
        e.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<DigitalPass>().WithMany().HasForeignKey(x => new { x.PassId, x.OrganizationId }).HasPrincipalKey(p => new { p.Id, p.OrganizationId })
            .IsRequired(false).OnDelete(DeleteBehavior.Restrict);
    }
}
