using Janus.Domain;
using Janus.Domain.Network;
using Janus.Domain.Organizations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Janus.Api.Infrastructure.Persistence.Configurations;

// Lot 7.1a : référentiel du réseau (lignes, versions, sections) et journal des jours fériés. Tables en ajout seul (triggers) ;
// les clés étrangères composites (Id, OrganizationId) empêchent une version ou une section de changer d'organisation.

internal sealed class NetworkLineConfiguration : IEntityTypeConfiguration<NetworkLine>
{
    public void Configure(EntityTypeBuilder<NetworkLine> e)
    {
        e.ToTable("NetworkLines", t => t.HasCheckConstraint("CK_NetworkLines_Code", $"\"Code\" ~ '{NetworkCodes.SqlPattern}'"));
        e.HasKey(x => x.Id);
        e.HasAlternateKey(x => new { x.Id, x.OrganizationId }).HasName("AK_NetworkLines_Id_OrganizationId");
        e.HasIndex(x => new { x.OrganizationId, x.Code }).IsUnique();
        e.Property(x => x.Code).HasMaxLength(JanusSchemaLimits.NetworkCodeMaxLength).IsRequired();
        e.Property(x => x.CreatedBy).HasMaxLength(JanusSchemaLimits.LedgerActorMaxLength).IsRequired();
        e.Property(x => x.CreatedAt).IsRequired();
        e.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class NetworkLineVersionConfiguration : IEntityTypeConfiguration<NetworkLineVersion>
{
    public void Configure(EntityTypeBuilder<NetworkLineVersion> e)
    {
        e.ToTable("NetworkLineVersions", t =>
        {
            t.HasCheckConstraint("CK_NetworkLineVersions_Status", "\"Status\" IN ('ACTIVE', 'INACTIVE')");
            t.HasCheckConstraint("CK_NetworkLineVersions_Version", "\"Version\" >= 1");
            t.HasCheckConstraint("CK_NetworkLineVersions_Mode", "\"Mode\" IN ('BUS', 'METRO', 'TRAIN')");
            t.HasCheckConstraint("CK_NetworkLineVersions_Color", $"\"Color\" ~ '{LineColors.SqlPattern}'");
        });
        e.HasKey(x => x.Id);
        e.HasAlternateKey(x => new { x.Id, x.OrganizationId }).HasName("AK_NetworkLineVersions_Id_OrganizationId");
        // Numéro continu par ligne : deux publications concurrentes sur la même version de base ne passent pas toutes les deux.
        e.HasIndex(x => new { x.LineId, x.Version }).IsUnique();
        e.HasIndex(x => new { x.OrganizationId, x.EffectiveFrom });
        e.Property(x => x.EffectiveFrom).IsRequired();
        e.Property(x => x.Status).HasMaxLength(JanusSchemaLimits.NetworkStatusMaxLength).IsRequired();
        e.Property(x => x.Name).HasMaxLength(JanusSchemaLimits.NetworkNameMaxLength).IsRequired();
        e.Property(x => x.Mode).HasMaxLength(JanusSchemaLimits.NetworkModeMaxLength).HasDefaultValue(TransportModes.Bus).IsRequired();
        e.Property(x => x.Color).HasMaxLength(JanusSchemaLimits.NetworkColorLength).HasDefaultValue(LineColors.Default).IsRequired();
        e.Property(x => x.Reason).HasMaxLength(JanusSchemaLimits.AuditReasonMaxLength).IsRequired();
        e.Property(x => x.CreatedBy).HasMaxLength(JanusSchemaLimits.LedgerActorMaxLength).IsRequired();
        e.Property(x => x.CreatedAt).IsRequired();
        e.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<NetworkLine>().WithMany().HasForeignKey(x => new { x.LineId, x.OrganizationId })
            .HasPrincipalKey(l => new { l.Id, l.OrganizationId }).OnDelete(DeleteBehavior.Restrict);
        e.HasMany(x => x.Sections).WithOne().HasForeignKey(s => new { s.LineVersionId, s.OrganizationId })
            .HasPrincipalKey(v => new { v.Id, v.OrganizationId }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class NetworkSectionConfiguration : IEntityTypeConfiguration<NetworkSection>
{
    public void Configure(EntityTypeBuilder<NetworkSection> e)
    {
        e.ToTable("NetworkSections", t =>
        {
            t.HasCheckConstraint("CK_NetworkSections_Code", $"\"Code\" ~ '{NetworkCodes.SqlPattern}'");
            t.HasCheckConstraint("CK_NetworkSections_Position", "\"Position\" >= 1");
        });
        e.HasKey(x => x.Id);
        e.HasIndex(x => new { x.LineVersionId, x.Position }).IsUnique();
        e.HasIndex(x => new { x.LineVersionId, x.Code }).IsUnique();
        e.HasIndex(x => new { x.LineVersionId, x.OrganizationId });
        e.Property(x => x.Code).HasMaxLength(JanusSchemaLimits.NetworkCodeMaxLength).IsRequired();
        e.Property(x => x.Name).HasMaxLength(JanusSchemaLimits.NetworkNameMaxLength).IsRequired();
        e.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class PublicHolidayEventConfiguration : IEntityTypeConfiguration<PublicHolidayEvent>
{
    public void Configure(EntityTypeBuilder<PublicHolidayEvent> e)
    {
        e.ToTable("PublicHolidayEvents", t =>
        {
            t.HasCheckConstraint("CK_PublicHolidayEvents_Action", "\"Action\" IN ('ADDED', 'REMOVED')");
            t.HasCheckConstraint("CK_PublicHolidayEvents_MovedFrom", "\"MovedFrom\" IS NULL OR (\"Action\" = 'ADDED' AND \"MovedFrom\" <> \"Day\")");
        });
        e.HasKey(x => x.Id);
        e.HasIndex(x => new { x.OrganizationId, x.Day, x.Id });
        e.Property(x => x.Day).IsRequired();
        e.Property(x => x.Action).HasMaxLength(JanusSchemaLimits.AuditActionMaxLength).IsRequired();
        e.Property(x => x.Name).HasMaxLength(JanusSchemaLimits.NetworkNameMaxLength).IsRequired();
        e.Property(x => x.Reason).HasMaxLength(JanusSchemaLimits.AuditReasonMaxLength).IsRequired();
        e.Property(x => x.CreatedBy).HasMaxLength(JanusSchemaLimits.LedgerActorMaxLength).IsRequired();
        e.Property(x => x.CreatedAt).IsRequired();
        e.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ArabicNameConfiguration : IEntityTypeConfiguration<ArabicName>
{
    public void Configure(EntityTypeBuilder<ArabicName> e)
    {
        e.ToTable("ArabicNames");
        e.HasKey(x => x.Id);
        e.HasIndex(x => new { x.OrganizationId, x.Name, x.Id });
        e.Property(x => x.Name).HasMaxLength(JanusSchemaLimits.NetworkNameMaxLength).IsRequired();
        e.Property(x => x.Arabic).HasMaxLength(JanusSchemaLimits.NetworkNameMaxLength);
        e.Property(x => x.CreatedBy).HasMaxLength(JanusSchemaLimits.LedgerActorMaxLength).IsRequired();
        e.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
    }
}
