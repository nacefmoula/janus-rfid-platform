using Janus.Domain;
using Janus.Domain.Accounts;
using Janus.Domain.Field;
using Janus.Domain.Organizations;
using Janus.Domain.Passes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Janus.Api.Infrastructure.Persistence.Configurations;

// Terrain : contrôles, signalements et messages. Tables en ajout seul (triggers de la migration AddFieldTillsAndAccounting).

internal sealed class InspectionCheckConfiguration : IEntityTypeConfiguration<InspectionCheck>
{
    public void Configure(EntityTypeBuilder<InspectionCheck> e)
    {
        e.ToTable("InspectionChecks", t =>
            t.HasCheckConstraint("CK_InspectionChecks_Source", $"\"Source\" IS NULL OR \"Source\" IN ({AccountConfiguration.SqlList(InspectionSources.All)})"));
        e.HasKey(x => x.Id);
        e.HasAlternateKey(x => new { x.Id, x.OrganizationId }).HasName("AK_InspectionChecks_Id_OrganizationId");
        e.HasIndex(x => new { x.AccountId, x.RequestId }).IsUnique();
        e.HasIndex(x => new { x.AccountId, x.ServiceDay, x.Id });
        e.HasIndex(x => new { x.OrganizationId, x.ServiceDay });
        // Autres contrôles de la même carte dans la journée : contradiction, et contrôles répétés.
        e.HasIndex(x => new { x.CardUid, x.ServiceDay });
        e.Property(x => x.Source).HasMaxLength(JanusSchemaLimits.SaleCodeMaxLength);
        e.Property(x => x.LineCode).HasMaxLength(JanusSchemaLimits.NetworkCodeMaxLength).IsRequired();
        e.Property(x => x.SectionCode).HasMaxLength(JanusSchemaLimits.NetworkCodeMaxLength).IsRequired();
        e.Property(x => x.CardUid).HasMaxLength(JanusSchemaLimits.CardUidMaxLength).IsRequired();
        e.Property(x => x.Reason).HasMaxLength(JanusSchemaLimits.EdgeCodeMaxLength).IsRequired();
        e.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class FieldReportConfiguration : IEntityTypeConfiguration<FieldReport>
{
    public void Configure(EntityTypeBuilder<FieldReport> e)
    {
        e.ToTable("FieldReports", t =>
        {
            t.HasCheckConstraint("CK_FieldReports_Category", $"\"Category\" IN ({AccountConfiguration.SqlList(FieldReportCategories.All)})");
            t.HasCheckConstraint("CK_FieldReports_Kind", $"\"Kind\" IN ({AccountConfiguration.SqlList(FieldReportKinds.All)})");
            // Un constat vient toujours d'un seul contrôle : celui d'une carte, ou celui d'un titre numérique.
            t.HasCheckConstraint("CK_FieldReports_Check", "num_nonnulls(\"CheckId\", \"PassCheckId\") = CASE WHEN \"Category\" = 'OFFENCE' THEN 1 ELSE 0 END");
        });
        e.HasKey(x => x.Id);
        e.HasIndex(x => new { x.AccountId, x.RequestId }).IsUnique();
        e.HasIndex(x => x.CheckId).IsUnique();
        e.HasIndex(x => x.PassCheckId).IsUnique();
        e.HasIndex(x => new { x.OrganizationId, x.Id });
        e.Property(x => x.Category).HasMaxLength(JanusSchemaLimits.SaleCodeMaxLength).IsRequired();
        e.Property(x => x.Kind).HasMaxLength(JanusSchemaLimits.SaleCodeMaxLength).IsRequired();
        e.Property(x => x.LineCode).HasMaxLength(JanusSchemaLimits.NetworkCodeMaxLength).IsRequired();
        e.Property(x => x.SectionCode).HasMaxLength(JanusSchemaLimits.NetworkCodeMaxLength);
        e.Property(x => x.Note).HasMaxLength(FieldReport.NoteMaxLength);
        e.Property(x => x.CreatedBy).HasMaxLength(JanusSchemaLimits.LedgerActorMaxLength).IsRequired();
        e.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<InspectionCheck>().WithMany().HasForeignKey(x => new { x.CheckId, x.OrganizationId })
            .HasPrincipalKey(c => new { c.Id, c.OrganizationId }).IsRequired(false).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<PassCheck>().WithMany().HasForeignKey(x => new { x.PassCheckId, x.OrganizationId })
            .HasPrincipalKey(c => new { c.Id, c.OrganizationId }).IsRequired(false).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class FieldMessageConfiguration : IEntityTypeConfiguration<FieldMessage>
{
    public void Configure(EntityTypeBuilder<FieldMessage> e)
    {
        e.ToTable("FieldMessages");
        e.HasKey(x => x.Id);
        e.HasIndex(x => new { x.OrganizationId, x.Id });
        e.Property(x => x.Text).HasMaxLength(FieldMessage.TextMaxLength).IsRequired();
        e.Property(x => x.CreatedBy).HasMaxLength(JanusSchemaLimits.LedgerActorMaxLength).IsRequired();
        e.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
    }
}
