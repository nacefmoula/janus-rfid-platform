using Janus.Domain;
using Janus.Domain.Cards;
using Janus.Domain.Holders;
using Janus.Domain.Organizations;
using Janus.Domain.Sales;
using Janus.Domain.Terminals;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Janus.Api.Infrastructure.Persistence.Configurations;

// Lot 7.2a : ventes au guichet, lots, anomalies et lien carte-porteur. Tables en ajout seul (triggers). Clés étrangères
// composites (Id, OrganizationId) : une vente, une anomalie ou un lien reste dans l'organisation de son guichet, de sa
// carte et de son porteur.

internal sealed class SaleConfiguration : IEntityTypeConfiguration<Sale>
{
    private const string WritingTypes = "'SUBSCRIPTION', 'PROFILE_RENEWAL', 'RECONSTITUTION'";
    private const string ContractTypes = "'SUBSCRIPTION', 'RECONSTITUTION'";

    public void Configure(EntityTypeBuilder<Sale> e)
    {
        e.ToTable("Sales", t =>
        {
            t.HasCheckConstraint("CK_Sales_Type", $"\"Type\" IN ({string.Join(", ", SaleTypes.All.Select(v => $"'{v}'"))})");
            t.HasCheckConstraint("CK_Sales_Result", "\"Result\" IN ('RECORDED', 'ANOMALY')");
            t.HasCheckConstraint("CK_Sales_SaleNumber", "\"SaleNumber\" >= 1");
            t.HasCheckConstraint("CK_Sales_Amount", $"\"AmountMillimes\" BETWEEN 0 AND {SaleRules.MaxAmountMillimes}");
            t.HasCheckConstraint("CK_Sales_Hashes", "\"PreviousHash\" ~ '^[0-9A-F]{64}$' AND \"LineHash\" ~ '^[0-9A-F]{64}$'");
            t.HasCheckConstraint("CK_Sales_Signature", "\"Signature\" ~ '^[0-9A-F]{128}$'");
            // Une vente qui écrit la carte porte compteur, sceau et version de clé, et son sceau a été contrôlé.
            t.HasCheckConstraint("CK_Sales_CardWrite",
                $"(\"Type\" IN ({WritingTypes})) = (\"CardCounter\" >= 1 AND \"CardSeal\" ~ '^[0-9A-F]{{16}}$' AND \"KeyVersion\" BETWEEN 0 AND 255 " +
                "AND \"CardSealStatus\" IN ('VALID', 'INVALID'))");
            t.HasCheckConstraint("CK_Sales_CardSealStatus", "\"CardSealStatus\" IN ('ABSENT', 'VALID', 'INVALID')");
            t.HasCheckConstraint("CK_Sales_Contract",
                $"(\"Type\" IN ({ContractTypes})) = (\"ProductCode\" IS NOT NULL AND \"ContractIndex\" BETWEEN 0 AND 3 " +
                "AND \"FirstServiceDay\" IS NOT NULL AND \"LastServiceDay\" >= \"FirstServiceDay\")");
            t.HasCheckConstraint("CK_Sales_Original",
                "(\"Type\" = 'RECONSTITUTION') = (\"OriginalSaleCounterCode\" IS NOT NULL AND \"OriginalSaleNumber\" >= 1)");
        });
        e.HasKey(x => x.Id);
        e.HasAlternateKey(x => new { x.Id, x.OrganizationId }).HasName("AK_Sales_Id_OrganizationId");
        // Un numéro de vente n'est enregistré qu'une fois par guichet (idempotence et continuité du journal).
        e.HasIndex(x => new { x.CounterId, x.SaleNumber }).IsUnique();
        // Recherche d'une vente citée par un passage (guichet et numéro inscrits sur la carte).
        e.HasIndex(x => new { x.OrganizationId, x.CounterCode, x.SaleNumber });
        e.HasIndex(x => new { x.OrganizationId, x.ServiceDay });
        e.HasIndex(x => new { x.OrganizationId, x.Id });
        e.HasIndex(x => new { x.CardId, x.Id });
        // Guichet guidé 1b : carte de remplacement et frais d'une carte perdue, cherchés par la carte qu'ils remplacent.
        e.HasIndex(x => new { x.OrganizationId, x.ReplacedCardUid }).HasFilter("\"ReplacedCardUid\" IS NOT NULL");
        e.Property(x => x.CounterCode).HasMaxLength(JanusSchemaLimits.TerminalCodeMaxLength).IsRequired();
        e.Property(x => x.Type).HasMaxLength(JanusSchemaLimits.SaleCodeMaxLength).IsRequired();
        e.Property(x => x.CardUid).HasMaxLength(JanusSchemaLimits.CardUidMaxLength).IsRequired();
        e.Property(x => x.ProfileCode).HasMaxLength(JanusSchemaLimits.NetworkCodeMaxLength);
        e.Property(x => x.ProductCode).HasMaxLength(JanusSchemaLimits.NetworkCodeMaxLength);
        e.Property(x => x.OriginalSaleCounterCode).HasMaxLength(JanusSchemaLimits.TerminalCodeMaxLength);
        e.Property(x => x.ReplacedCardUid).HasMaxLength(JanusSchemaLimits.CardUidMaxLength);
        e.Property(x => x.CardSeal).HasMaxLength(SaleJournalFormat.CardSealHexLength).IsFixedLength();
        e.Property(x => x.CardSealStatus).HasMaxLength(JanusSchemaLimits.SaleCodeMaxLength).IsRequired();
        e.Property(x => x.PreviousHash).HasMaxLength(JanusSchemaLimits.Sha256HexLength).IsFixedLength().IsRequired();
        e.Property(x => x.LineHash).HasMaxLength(JanusSchemaLimits.Sha256HexLength).IsFixedLength().IsRequired();
        e.Property(x => x.Line).HasMaxLength(SaleJournalFormat.MaxLineLength).IsRequired();
        e.Property(x => x.Signature).HasMaxLength(SaleJournalFormat.SignatureHexLength).IsFixedLength().IsRequired();
        e.Property(x => x.Result).HasMaxLength(JanusSchemaLimits.SaleCodeMaxLength).IsRequired();
        e.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<Terminal>().WithMany().HasForeignKey(x => new { x.CounterId, x.OrganizationId })
            .HasPrincipalKey(t => new { t.Id, t.OrganizationId }).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<TransitCard>().WithMany().HasForeignKey(x => new { x.CardId, x.OrganizationId })
            .HasPrincipalKey(c => new { c.Id, c.OrganizationId }).IsRequired(false).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<Holder>().WithMany().HasForeignKey(x => new { x.HolderId, x.OrganizationId })
            .HasPrincipalKey(h => new { h.Id, h.OrganizationId }).IsRequired(false).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<HolderProof>().WithMany().HasForeignKey(x => new { x.ProofId, x.OrganizationId })
            .HasPrincipalKey(p => new { p.Id, p.OrganizationId }).IsRequired(false).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<Sale>().WithMany().HasForeignKey(x => new { x.OriginalSaleId, x.OrganizationId })
            .HasPrincipalKey(s => new { s.Id, s.OrganizationId }).IsRequired(false).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class SaleBatchConfiguration : IEntityTypeConfiguration<SaleBatch>
{
    public void Configure(EntityTypeBuilder<SaleBatch> e)
    {
        e.ToTable("SaleBatches", t => t.HasCheckConstraint("CK_SaleBatches_SaleCount", "\"SaleCount\" >= 1"));
        e.HasKey(x => x.Id);
        e.HasIndex(x => new { x.CounterId, x.BatchId }).IsUnique();
        e.HasIndex(x => new { x.CounterId, x.Id });
        e.HasIndex(x => x.OrganizationId);
        e.Property(x => x.SoftwareVersion).HasMaxLength(JanusSchemaLimits.SoftwareVersionMaxLength);
        e.Property(x => x.ContentHash).HasMaxLength(JanusSchemaLimits.Sha256HexLength).IsFixedLength().IsRequired();
        e.Property(x => x.ResultsJson).HasColumnType("jsonb").IsRequired();
        e.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<Terminal>().WithMany().HasForeignKey(x => new { x.CounterId, x.OrganizationId })
            .HasPrincipalKey(t => new { t.Id, t.OrganizationId }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class SaleAnomalyConfiguration : IEntityTypeConfiguration<SaleAnomaly>
{
    public void Configure(EntityTypeBuilder<SaleAnomaly> e)
    {
        e.ToTable("SaleAnomalies", t => t.HasCheckConstraint("CK_SaleAnomalies_Type",
            $"\"Type\" IN ({string.Join(", ", SaleAnomalyTypes.All.Select(v => $"'{v}'"))})"));
        e.HasKey(x => x.Id);
        e.HasIndex(x => new { x.OrganizationId, x.Id });
        e.HasIndex(x => new { x.OrganizationId, x.Type, x.Id });
        e.HasIndex(x => x.SaleId);
        e.Property(x => x.Type).HasMaxLength(JanusSchemaLimits.SaleCodeMaxLength).IsRequired();
        e.Property(x => x.CardUid).HasMaxLength(JanusSchemaLimits.CardUidMaxLength);
        e.Property(x => x.Detail).HasMaxLength(JanusSchemaLimits.EdgeAnomalyDetailMaxLength);
        e.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<Terminal>().WithMany().HasForeignKey(x => new { x.CounterId, x.OrganizationId })
            .HasPrincipalKey(t => new { t.Id, t.OrganizationId }).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<Sale>().WithMany().HasForeignKey(x => new { x.SaleId, x.OrganizationId })
            .HasPrincipalKey(s => new { s.Id, s.OrganizationId }).IsRequired(false).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class CardHolderConfiguration : IEntityTypeConfiguration<CardHolder>
{
    public void Configure(EntityTypeBuilder<CardHolder> e)
    {
        e.ToTable("CardHolders");
        e.HasKey(x => x.Id);
        // Un seul porteur par carte, jamais changé (G8).
        e.HasIndex(x => x.CardId).IsUnique();
        e.HasIndex(x => new { x.OrganizationId, x.HolderId });
        e.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<TransitCard>().WithMany().HasForeignKey(x => new { x.CardId, x.OrganizationId })
            .HasPrincipalKey(c => new { c.Id, c.OrganizationId }).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<Holder>().WithMany().HasForeignKey(x => new { x.HolderId, x.OrganizationId })
            .HasPrincipalKey(h => new { h.Id, h.OrganizationId }).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<Sale>().WithMany().HasForeignKey(x => new { x.SaleId, x.OrganizationId })
            .HasPrincipalKey(s => new { s.Id, s.OrganizationId }).OnDelete(DeleteBehavior.Restrict);
    }
}
