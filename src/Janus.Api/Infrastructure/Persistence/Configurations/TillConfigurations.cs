using Janus.Domain;
using Janus.Domain.Organizations;
using Janus.Domain.Passes;
using Janus.Domain.Terminals;
using Janus.Domain.Tills;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Janus.Api.Infrastructure.Persistence.Configurations;

// Caisses des guichets : moyens d'encaissement, ouvertures et fermetures. Tables en ajout seul (triggers de la migration
// AddFieldTillsAndAccounting) : une caisse fermée ne se modifie plus.

internal sealed class SalePaymentConfiguration : IEntityTypeConfiguration<SalePayment>
{
    public void Configure(EntityTypeBuilder<SalePayment> e)
    {
        e.ToTable("SalePayments", t =>
        {
            t.HasCheckConstraint("CK_SalePayments_Method", $"\"Method\" IN ({AccountConfiguration.SqlList(PaymentMethods.All)})");
            t.HasCheckConstraint("CK_SalePayments_SaleNumber", "\"SaleNumber\" >= 1");
        });
        e.HasKey(x => x.Id);
        // Le moyen d'une vente ne se déclare qu'une fois : le changer après coup masquerait un écart.
        e.HasIndex(x => new { x.CounterId, x.SaleNumber }).IsUnique();
        e.Property(x => x.Method).HasMaxLength(JanusSchemaLimits.SaleCodeMaxLength).IsRequired();
        e.Property(x => x.RecordedBy).HasMaxLength(JanusSchemaLimits.LedgerActorMaxLength).IsRequired();
        e.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<Terminal>().WithMany().HasForeignKey(x => new { x.CounterId, x.OrganizationId })
            .HasPrincipalKey(t => new { t.Id, t.OrganizationId }).OnDelete(DeleteBehavior.Restrict);
    }
}

// ADR-020 : en ajout seul (triggers de la migration AddCounterPassSales).
internal sealed class CounterPassSaleConfiguration : IEntityTypeConfiguration<CounterPassSale>
{
    public void Configure(EntityTypeBuilder<CounterPassSale> e)
    {
        e.ToTable("CounterPassSales", t =>
        {
            t.HasCheckConstraint("CK_CounterPassSales_Method", $"\"Method\" IS NULL OR \"Method\" IN ({AccountConfiguration.SqlList(PaymentMethods.All)})");
            // Un titre gratuit n'a pas de moyen de paiement ; tout autre en a un.
            t.HasCheckConstraint("CK_CounterPassSales_Amount", "\"AmountMillimes\" >= 0 AND (\"AmountMillimes\" = 0) = (\"Method\" IS NULL)");
        });
        e.HasKey(x => x.Id);
        e.HasIndex(x => x.PassId).IsUnique();
        e.Property(x => x.CounterCode).HasMaxLength(JanusSchemaLimits.TerminalCodeMaxLength).IsRequired();
        e.Property(x => x.Method).HasMaxLength(JanusSchemaLimits.SaleCodeMaxLength);
        e.Property(x => x.SoldBy).HasMaxLength(JanusSchemaLimits.LedgerActorMaxLength).IsRequired();
        e.HasOne<DigitalPass>().WithMany().HasForeignKey(x => new { x.PassId, x.OrganizationId }).HasPrincipalKey(p => new { p.Id, p.OrganizationId }).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<TillOpening>().WithMany().HasForeignKey(x => new { x.OpeningId, x.OrganizationId }).HasPrincipalKey(o => new { o.Id, o.OrganizationId }).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<Terminal>().WithMany().HasForeignKey(x => new { x.CounterId, x.OrganizationId })
            .HasPrincipalKey(t => new { t.Id, t.OrganizationId }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class TillOpeningConfiguration : IEntityTypeConfiguration<TillOpening>
{
    public void Configure(EntityTypeBuilder<TillOpening> e)
    {
        e.ToTable("TillOpenings", t => t.HasCheckConstraint("CK_TillOpenings_Float", "\"FloatMillimes\" >= 0"));
        e.HasKey(x => x.Id);
        e.HasAlternateKey(x => new { x.Id, x.OrganizationId }).HasName("AK_TillOpenings_Id_OrganizationId");
        e.HasIndex(x => new { x.CounterId, x.RequestId }).IsUnique();
        e.HasIndex(x => new { x.CounterId, x.Id });
        e.Property(x => x.OpenedBy).HasMaxLength(JanusSchemaLimits.LedgerActorMaxLength).IsRequired();
        e.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<Terminal>().WithMany().HasForeignKey(x => new { x.CounterId, x.OrganizationId })
            .HasPrincipalKey(t => new { t.Id, t.OrganizationId }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class TillClosingConfiguration : IEntityTypeConfiguration<TillClosing>
{
    /// <summary>Longueur maximale d'un comptage écrit : treize coupures de cinq chiffres et leur nombre.</summary>
    private const int DenominationsMaxLength = 200;

    public void Configure(EntityTypeBuilder<TillClosing> e)
    {
        e.ToTable("TillClosings", t =>
        {
            t.HasCheckConstraint("CK_TillClosings_Range", "\"FirstSaleNumber\" >= 1 AND \"LastSaleNumber\" >= \"FirstSaleNumber\" - 1 AND \"SaleCount\" >= 0");
            t.HasCheckConstraint("CK_TillClosings_Amounts",
                "\"FloatMillimes\" >= 0 AND \"ExpectedCashMillimes\" >= \"FloatMillimes\" AND \"ExpectedCardMillimes\" >= 0 AND \"CountedCashMillimes\" >= 0 AND \"CountedCardMillimes\" >= 0");
        });
        e.HasKey(x => x.Id);
        e.HasAlternateKey(x => new { x.Id, x.OrganizationId }).HasName("AK_TillClosings_Id_OrganizationId");
        e.HasIndex(x => x.OpeningId).IsUnique();
        e.HasIndex(x => new { x.CounterId, x.FirstSaleNumber });
        e.HasIndex(x => new { x.OrganizationId, x.ServiceDay });
        e.Property(x => x.CounterCode).HasMaxLength(JanusSchemaLimits.TerminalCodeMaxLength).IsRequired();
        e.Property(x => x.Denominations).HasMaxLength(DenominationsMaxLength).IsRequired();
        e.Property(x => x.Note).HasMaxLength(TillClosing.NoteMaxLength);
        e.Property(x => x.ClosedBy).HasMaxLength(JanusSchemaLimits.LedgerActorMaxLength).IsRequired();
        e.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<TillOpening>().WithMany().HasForeignKey(x => new { x.OpeningId, x.OrganizationId })
            .HasPrincipalKey(o => new { o.Id, o.OrganizationId }).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<Terminal>().WithMany().HasForeignKey(x => new { x.CounterId, x.OrganizationId })
            .HasPrincipalKey(t => new { t.Id, t.OrganizationId }).OnDelete(DeleteBehavior.Restrict);
    }
}
