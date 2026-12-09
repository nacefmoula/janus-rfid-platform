using Janus.Domain;
using Janus.Domain.Catalog;
using Janus.Domain.Network;
using Janus.Domain.Organizations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Janus.Api.Infrastructure.Persistence.Configurations;

// Lot 7.1b : profils, produits et grilles de prix. Tables en ajout seul (triggers) ; clés étrangères composites
// (Id, OrganizationId) : une version, une section de produit ou un prix reste dans l'organisation de son parent.

internal sealed class ProfileConfiguration : IEntityTypeConfiguration<Profile>
{
    public void Configure(EntityTypeBuilder<Profile> e)
    {
        e.ToTable("Profiles", t =>
        {
            t.HasCheckConstraint("CK_Profiles_Code", $"\"Code\" ~ '{NetworkCodes.SqlPattern}'");
            t.HasCheckConstraint("CK_Profiles_Nature", "\"Nature\" IN ('CIVIL', 'SCHOOL', 'UNIVERSITY', 'FREE')");
        });
        e.HasKey(x => x.Id);
        e.HasAlternateKey(x => new { x.Id, x.OrganizationId }).HasName("AK_Profiles_Id_OrganizationId");
        e.HasIndex(x => new { x.OrganizationId, x.Code }).IsUnique();
        e.Property(x => x.Code).HasMaxLength(JanusSchemaLimits.NetworkCodeMaxLength).IsRequired();
        e.Property(x => x.Nature).HasMaxLength(JanusSchemaLimits.NetworkStatusMaxLength).IsRequired();
        e.Property(x => x.CreatedBy).HasMaxLength(JanusSchemaLimits.LedgerActorMaxLength).IsRequired();
        e.Property(x => x.CreatedAt).IsRequired();
        e.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ProfileVersionConfiguration : IEntityTypeConfiguration<ProfileVersion>
{
    public void Configure(EntityTypeBuilder<ProfileVersion> e)
    {
        e.ToTable("ProfileVersions", t =>
        {
            t.HasCheckConstraint("CK_ProfileVersions_Status", "\"Status\" IN ('ACTIVE', 'INACTIVE')");
            t.HasCheckConstraint("CK_ProfileVersions_Version", "\"Version\" >= 1");
            // Fin d'année : les deux champs ou aucun, un jour qui existe chaque année (pas de 29 février).
            t.HasCheckConstraint("CK_ProfileVersions_EndOfYear",
                "(\"EndOfYearMonth\" IS NULL AND \"EndOfYearDay\" IS NULL) OR (\"EndOfYearMonth\" BETWEEN 1 AND 12 AND \"EndOfYearDay\" BETWEEN 1 AND 31"
                + " AND NOT (\"EndOfYearMonth\" = 2 AND \"EndOfYearDay\" > 28) AND NOT (\"EndOfYearMonth\" IN (4, 6, 9, 11) AND \"EndOfYearDay\" = 31))");
        });
        e.HasKey(x => x.Id);
        e.HasIndex(x => new { x.ProfileId, x.Version }).IsUnique();
        e.HasIndex(x => new { x.ProfileId, x.OrganizationId });
        e.Property(x => x.EffectiveFrom).IsRequired();
        e.Property(x => x.Status).HasMaxLength(JanusSchemaLimits.NetworkStatusMaxLength).IsRequired();
        e.Property(x => x.Name).HasMaxLength(JanusSchemaLimits.NetworkNameMaxLength).IsRequired();
        e.Property(x => x.Reason).HasMaxLength(JanusSchemaLimits.AuditReasonMaxLength).IsRequired();
        e.Property(x => x.CreatedBy).HasMaxLength(JanusSchemaLimits.LedgerActorMaxLength).IsRequired();
        e.Property(x => x.CreatedAt).IsRequired();
        e.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<Profile>().WithMany().HasForeignKey(x => new { x.ProfileId, x.OrganizationId })
            .HasPrincipalKey(p => new { p.Id, p.OrganizationId }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ProductConfiguration : IEntityTypeConfiguration<Product>
{
    public void Configure(EntityTypeBuilder<Product> e)
    {
        e.ToTable("Products", t =>
        {
            t.HasCheckConstraint("CK_Products_Code", $"\"Code\" ~ '{NetworkCodes.SqlPattern}'");
            t.HasCheckConstraint("CK_Products_Duration", "\"DurationDays\" IN (7, 30, 182, 365)");
            t.HasCheckConstraint("CK_Products_Variant", "\"Variant\" IN ('ALL_DAYS', 'SUNDAYS_AND_HOLIDAYS')");
        });
        e.HasKey(x => x.Id);
        e.HasAlternateKey(x => new { x.Id, x.OrganizationId }).HasName("AK_Products_Id_OrganizationId");
        e.HasIndex(x => new { x.OrganizationId, x.Code }).IsUnique();
        e.Property(x => x.Code).HasMaxLength(JanusSchemaLimits.NetworkCodeMaxLength).IsRequired();
        e.Property(x => x.Name).HasMaxLength(JanusSchemaLimits.NetworkNameMaxLength).IsRequired();
        e.Property(x => x.Variant).HasMaxLength(JanusSchemaLimits.AuditActionMaxLength).IsRequired();
        e.Property(x => x.Reason).HasMaxLength(JanusSchemaLimits.AuditReasonMaxLength).IsRequired();
        e.Property(x => x.CreatedBy).HasMaxLength(JanusSchemaLimits.LedgerActorMaxLength).IsRequired();
        e.Property(x => x.CreatedAt).IsRequired();
        e.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        e.HasMany(x => x.Sections).WithOne().HasForeignKey(s => new { s.ProductId, s.OrganizationId })
            .HasPrincipalKey(p => new { p.Id, p.OrganizationId }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ProductSectionConfiguration : IEntityTypeConfiguration<ProductSection>
{
    public void Configure(EntityTypeBuilder<ProductSection> e)
    {
        e.ToTable("ProductSections", t =>
        {
            t.HasCheckConstraint("CK_ProductSections_LineCode", $"\"LineCode\" ~ '{NetworkCodes.SqlPattern}'");
            t.HasCheckConstraint("CK_ProductSections_SectionCode", $"\"SectionCode\" ~ '{NetworkCodes.SqlPattern}'");
        });
        e.HasKey(x => x.Id);
        e.HasIndex(x => new { x.ProductId, x.LineCode, x.SectionCode }).IsUnique();
        e.HasIndex(x => new { x.ProductId, x.OrganizationId });
        e.Property(x => x.LineCode).HasMaxLength(JanusSchemaLimits.NetworkCodeMaxLength).IsRequired();
        e.Property(x => x.SectionCode).HasMaxLength(JanusSchemaLimits.NetworkCodeMaxLength).IsRequired();
        e.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class PriceGridConfiguration : IEntityTypeConfiguration<PriceGrid>
{
    public void Configure(EntityTypeBuilder<PriceGrid> e)
    {
        e.ToTable("PriceGrids", t =>
        {
            t.HasCheckConstraint("CK_PriceGrids_Version", "\"Version\" >= 1");
            t.HasCheckConstraint("CK_PriceGrids_NewCardFee", $"\"NewCardFeeMillimes\" BETWEEN 0 AND {PriceGridRules.MaxAmountMillimes}");
        });
        e.HasKey(x => x.Id);
        e.HasAlternateKey(x => new { x.Id, x.OrganizationId }).HasName("AK_PriceGrids_Id_OrganizationId");
        // Numéro continu par organisation : deux publications sur la même version de base ne passent pas toutes les deux.
        e.HasIndex(x => new { x.OrganizationId, x.Version }).IsUnique();
        e.Property(x => x.EffectiveFrom).IsRequired();
        e.Property(x => x.Reason).HasMaxLength(JanusSchemaLimits.AuditReasonMaxLength).IsRequired();
        e.Property(x => x.CreatedBy).HasMaxLength(JanusSchemaLimits.LedgerActorMaxLength).IsRequired();
        e.Property(x => x.CreatedAt).IsRequired();
        e.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        e.HasMany(x => x.Entries).WithOne().HasForeignKey(p => new { p.PriceGridId, p.OrganizationId })
            .HasPrincipalKey(g => new { g.Id, g.OrganizationId }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class PriceGridEntryConfiguration : IEntityTypeConfiguration<PriceGridEntry>
{
    public void Configure(EntityTypeBuilder<PriceGridEntry> e)
    {
        e.ToTable("PriceGridEntries", t =>
            t.HasCheckConstraint("CK_PriceGridEntries_Price", $"\"PriceMillimes\" BETWEEN 0 AND {PriceGridRules.MaxAmountMillimes}"));
        e.HasKey(x => x.Id);
        e.HasIndex(x => new { x.PriceGridId, x.ProductId, x.ProfileId }).IsUnique();
        e.HasIndex(x => new { x.PriceGridId, x.OrganizationId });
        e.HasIndex(x => new { x.ProductId, x.OrganizationId });
        e.HasIndex(x => new { x.ProfileId, x.OrganizationId });
        e.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<Product>().WithMany().HasForeignKey(x => new { x.ProductId, x.OrganizationId })
            .HasPrincipalKey(p => new { p.Id, p.OrganizationId }).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<Profile>().WithMany().HasForeignKey(x => new { x.ProfileId, x.OrganizationId })
            .HasPrincipalKey(p => new { p.Id, p.OrganizationId }).OnDelete(DeleteBehavior.Restrict);
    }
}
