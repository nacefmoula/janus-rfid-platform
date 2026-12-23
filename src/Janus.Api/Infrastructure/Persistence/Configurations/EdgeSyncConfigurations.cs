using Janus.Domain;
using Janus.Domain.Cards;
using Janus.Domain.EdgeSync;
using Janus.Domain.Organizations;
using Janus.Domain.Sales;
using Janus.Domain.Validations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Janus.Api.Infrastructure.Persistence.Configurations;

internal sealed class EdgePassageConfiguration : IEntityTypeConfiguration<EdgePassage>
{
    public void Configure(EntityTypeBuilder<EdgePassage> e)
    {
        e.ToTable("EdgePassages", t =>
        {
            t.HasCheckConstraint("CK_EdgePassages_Kind", "\"Kind\" IN ('VALIDATION', 'ACTION_APPLIED', 'CARD_WRITE_ABORTED')");
            t.HasCheckConstraint("CK_EdgePassages_Status", "\"Status\" IN ('FINAL', 'CONFIRMED', 'ABORTED')");
            t.HasCheckConstraint("CK_EdgePassages_MacStatus", "\"MacStatus\" IN ('ABSENT', 'VALID', 'INVALID')");
            t.HasCheckConstraint("CK_EdgePassages_Result", "\"Result\" IN ('RECORDED', 'ANOMALY')");
            // Une écriture carte confirmée porte toujours sa preuve ; aucune autre n'en porte.
            t.HasCheckConstraint("CK_EdgePassages_Proof",
                "(\"Status\" = 'CONFIRMED') = (\"CardTransactionCounter\" IS NOT NULL AND \"TransactionMac\" IS NOT NULL AND \"KeyVersion\" IS NOT NULL)");
            t.HasCheckConstraint("CK_EdgePassages_Amounts",
                "\"DebitMillimes\" >= 0 AND (\"WalletBeforeMillimes\" IS NULL OR \"WalletBeforeMillimes\" >= 0) AND (\"WalletAfterMillimes\" IS NULL OR \"WalletAfterMillimes\" >= 0)");
            // Lot 7.0b : une ligne suit exactement le contrat de sa version. v1 (historique, porte-monnaie) : zone,
            // aucune colonne v2. v2 (abonnements) : section et journées de service, aucun montant ni action ; un
            // passage accepté désigne son abonnement et sa vente, un refus aucun.
            t.HasCheckConstraint("CK_EdgePassages_FormatVersion", "\"FormatVersion\" IN (1, 2)");
            t.HasCheckConstraint("CK_EdgePassages_V1", "\"FormatVersion\" <> 1 OR ("
                + "\"ZoneId\" IS NOT NULL AND \"ZoneSource\" IS NOT NULL AND \"SectionId\" IS NULL AND \"SectionSource\" IS NULL "
                + "AND \"ServiceDay\" IS NULL AND \"ReportedServiceDay\" IS NULL AND \"ContractSaleEquipmentId\" IS NULL AND \"ContractSaleNumber\" IS NULL)");
            t.HasCheckConstraint("CK_EdgePassages_V2", "\"FormatVersion\" <> 2 OR ("
                + "\"ZoneId\" IS NULL AND \"ZoneSource\" IS NULL AND \"SectionId\" IS NOT NULL AND \"SectionSource\" IN ('GPS', 'DRIVER', 'LINE_DEFAULT') "
                + "AND \"ServiceDay\" IS NOT NULL AND \"ReportedServiceDay\" IS NOT NULL "
                + "AND \"FareMillimes\" IS NULL AND \"FareGridVersion\" IS NULL AND \"DebitMillimes\" = 0 "
                + "AND \"WalletBeforeMillimes\" IS NULL AND \"WalletAfterMillimes\" IS NULL AND \"AppliedActionNumber\" IS NULL "
                + "AND cardinality(\"AppliedActionNumbers\") = 0 AND \"Kind\" IN ('VALIDATION', 'CARD_WRITE_ABORTED') "
                + "AND CASE WHEN \"EdgeDecision\" = 'ACCEPTED' "
                + "THEN \"Usage\" = 'CONTRACT' AND \"ContractIndex\" IS NOT NULL AND \"ContractSaleEquipmentId\" IS NOT NULL AND \"ContractSaleNumber\" >= 1 "
                + "ELSE \"Usage\" = 'NONE' AND \"ContractIndex\" IS NULL AND \"ContractSaleEquipmentId\" IS NULL AND \"ContractSaleNumber\" IS NULL END)");
        });
        e.HasKey(x => x.Id);
        e.HasIndex(x => x.ValidationId).IsUnique();
        e.HasIndex(x => new { x.TerminalId, x.Sequence });
        // Fréquentation d'une société sur une période (réseau en direct et statistiques).
        e.HasIndex(x => new { x.OrganizationId, x.ServiceDay, x.LineId });
        // Règlement dans l'ordre du compteur de la carte et détection de deux écritures au même compteur (lot 6A.2).
        e.HasIndex(x => new { x.OrganizationId, x.CardUid, x.CardTransactionCounter });
        e.Property(x => x.TerminalId).HasMaxLength(JanusSchemaLimits.TerminalCodeMaxLength).IsRequired();
        e.Property(x => x.Kind).HasMaxLength(32).IsRequired();
        e.Property(x => x.Status).HasMaxLength(16).IsRequired();
        e.Property(x => x.CardUid).HasMaxLength(JanusSchemaLimits.CardUidMaxLength).IsRequired();
        e.Property(x => x.DecisionHash).HasMaxLength(JanusSchemaLimits.Sha256HexLength).IsFixedLength().IsRequired();
        e.Property(x => x.EdgeDecision).HasMaxLength(16).IsRequired();
        e.Property(x => x.EdgeReason).HasMaxLength(JanusSchemaLimits.EdgeCodeMaxLength).IsRequired();
        e.Property(x => x.Usage).HasMaxLength(16).IsRequired();
        e.Property(x => x.FareGridVersion).HasMaxLength(JanusSchemaLimits.EdgeCodeMaxLength);
        e.Property(x => x.TransactionMac).HasMaxLength(16).IsFixedLength();
        e.Property(x => x.LineId).HasMaxLength(JanusSchemaLimits.EdgeCodeMaxLength).IsRequired();
        e.Property(x => x.ZoneId).HasMaxLength(JanusSchemaLimits.EdgeCodeMaxLength);
        e.Property(x => x.ZoneSource).HasMaxLength(16);
        e.Property(x => x.SectionId).HasMaxLength(JanusSchemaLimits.EdgeCodeMaxLength);
        e.Property(x => x.SectionSource).HasMaxLength(16);
        e.Property(x => x.ContractSaleEquipmentId).HasMaxLength(JanusSchemaLimits.EdgeCodeMaxLength);
        e.Property(x => x.AbortReason).HasMaxLength(JanusSchemaLimits.EdgeCodeMaxLength);
        e.Property(x => x.MacStatus).HasMaxLength(16).IsRequired();
        e.Property(x => x.Result).HasMaxLength(16).IsRequired();
        e.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<ValidationEvent>().WithMany().HasForeignKey(x => x.ValidationId).OnDelete(DeleteBehavior.Restrict);
        // Une carte connue appartient toujours à l'organisation de la borne (garanti par la base).
        e.HasOne<TransitCard>().WithMany().HasForeignKey(x => new { x.CardId, x.OrganizationId })
            .HasPrincipalKey(c => new { c.Id, c.OrganizationId }).OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_EdgePassages_Cards_CardId_OrganizationId");
    }
}

internal sealed class EdgeAnomalyConfiguration : IEntityTypeConfiguration<EdgeAnomaly>
{
    public void Configure(EntityTypeBuilder<EdgeAnomaly> e)
    {
        e.ToTable("EdgeAnomalies", t => t.HasCheckConstraint("CK_EdgeAnomalies_Type",
            $"\"Type\" IN ({string.Join(", ", EdgeAnomalyTypes.All.Select(type => $"'{type}'"))})"));
        e.HasKey(x => x.Id);
        e.HasIndex(x => new { x.OrganizationId, x.Id });
        e.HasIndex(x => x.EdgePassageId);
        // Filtres de GET /api/edge-anomalies (lot 6A.2), du plus récent au plus ancien.
        e.HasIndex(x => new { x.Type, x.Id });
        e.HasIndex(x => new { x.CardUid, x.Id });
        // Lot 7.2a (G12) : un contrat sans vente n'est signalé qu'une fois par vente citée (détail « sale=GUICHET/NUMÉRO »).
        e.HasIndex(x => new { x.OrganizationId, x.Detail }, "IX_EdgeAnomalies_ContractWithoutSale").IsUnique()
            .HasFilter("\"Type\" = 'CONTRACT_WITHOUT_SALE'");
        e.Property(x => x.Type).HasMaxLength(JanusSchemaLimits.EdgeCodeMaxLength).IsRequired();
        e.Property(x => x.TerminalId).HasMaxLength(JanusSchemaLimits.TerminalCodeMaxLength).IsRequired();
        e.Property(x => x.CardUid).HasMaxLength(JanusSchemaLimits.CardUidMaxLength);
        e.Property(x => x.Detail).HasMaxLength(JanusSchemaLimits.EdgeAnomalyDetailMaxLength);
        e.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<EdgePassage>().WithMany().HasForeignKey(x => x.EdgePassageId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class EdgeBatchConfiguration : IEntityTypeConfiguration<EdgeBatch>
{
    public void Configure(EntityTypeBuilder<EdgeBatch> e)
    {
        e.ToTable("EdgeBatches");
        e.HasKey(x => x.Id);
        e.HasIndex(x => new { x.TerminalId, x.BatchId }).IsUnique();
        e.HasIndex(x => new { x.TerminalId, x.Id });
        e.HasIndex(x => x.OrganizationId);
        e.Property(x => x.SoftwareVersion).HasMaxLength(JanusSchemaLimits.SoftwareVersionMaxLength);
        e.Property(x => x.TerminalId).HasMaxLength(JanusSchemaLimits.TerminalCodeMaxLength).IsRequired();
        e.Property(x => x.ContentHash).HasMaxLength(JanusSchemaLimits.Sha256HexLength).IsFixedLength().IsRequired();
        e.Property(x => x.ResultsJson).HasColumnType("jsonb").IsRequired();
        e.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class EdgeSettlementConfiguration : IEntityTypeConfiguration<EdgeSettlement>
{
    public void Configure(EntityTypeBuilder<EdgeSettlement> e)
    {
        e.ToTable("EdgeSettlements", t =>
        {
            t.HasCheckConstraint("CK_EdgeSettlements_Outcome",
                $"\"Outcome\" IN ({string.Join(", ", EdgeSettlementOutcomes.All.Select(o => $"'{o}'"))})");
            t.HasCheckConstraint("CK_EdgeSettlements_AdjustmentReason",
                $"\"AdjustmentReason\" IS NULL OR \"AdjustmentReason\" IN ({string.Join(", ", EdgeAdjustmentReasons.All.Select(r => $"'{r}'"))})");
            // Un trou comblé porte sa plage et aucun passage ; tout autre résultat porte son passage.
            t.HasCheckConstraint("CK_EdgeSettlements_Shape",
                "(\"Outcome\" = 'GAP_CLOSED') = (\"EdgePassageId\" IS NULL AND \"SaleId\" IS NULL AND \"GapFromCounter\" IS NOT NULL AND \"GapFromCounter\" <= \"Counter\")");
            // Lot 7.2a (G13) : une écriture réglée est un passage ou une vente, jamais les deux.
            t.HasCheckConstraint("CK_EdgeSettlements_Source",
                "\"Outcome\" = 'GAP_CLOSED' OR ((\"EdgePassageId\" IS NULL) <> (\"SaleId\" IS NULL))");
            t.HasCheckConstraint("CK_EdgeSettlements_Amounts",
                "\"Counter\" >= 0 AND \"DebitMillimes\" >= 0 AND \"CreditMillimes\" >= 0 AND \"MirrorBeforeMillimes\" >= 0 AND \"MirrorAfterMillimes\" >= 0");
        });
        e.HasKey(x => x.Id);
        // Un passage, ou une vente, n'est réglé qu'une fois.
        e.HasIndex(x => x.EdgePassageId).IsUnique();
        e.HasIndex(x => x.SaleId).IsUnique();
        // Un compteur n'est porté que par un passage (réglé ou arrivé après le comblement) : filet contre deux règlements concurrents.
        e.HasIndex(x => new { x.CardId, x.Counter }, "IX_EdgeSettlements_CardId_Counter_Passage").IsUnique()
            .HasFilter("\"Outcome\" IN ('POSTED', 'LATE_AFTER_GAP')");
        // Un trou n'est comblé qu'une fois.
        e.HasIndex(x => new { x.CardId, x.Counter }, "IX_EdgeSettlements_CardId_Counter_Gap").IsUnique()
            .HasFilter("\"Outcome\" = 'GAP_CLOSED'");
        e.HasIndex(x => x.OrganizationId);
        e.Property(x => x.CardUid).HasMaxLength(JanusSchemaLimits.CardUidMaxLength).IsRequired();
        e.Property(x => x.Outcome).HasMaxLength(JanusSchemaLimits.EdgeCodeMaxLength).IsRequired();
        e.Property(x => x.AdjustmentReason).HasMaxLength(JanusSchemaLimits.EdgeCodeMaxLength);
        e.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<EdgePassage>().WithMany().HasForeignKey(x => x.EdgePassageId).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<Sale>().WithMany().HasForeignKey(x => new { x.SaleId, x.OrganizationId })
            .HasPrincipalKey(s => new { s.Id, s.OrganizationId }).IsRequired(false).OnDelete(DeleteBehavior.Restrict);
        // Un règlement appartient toujours à l'organisation de sa carte.
        e.HasOne<TransitCard>().WithMany().HasForeignKey(x => new { x.CardId, x.OrganizationId })
            .HasPrincipalKey(c => new { c.Id, c.OrganizationId }).OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_EdgeSettlements_Cards_CardId_OrganizationId");
    }
}
