using Janus.Domain;
using Janus.Domain.Catalog;
using Janus.Domain.Holders;
using Janus.Domain.Organizations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Janus.Api.Infrastructure.Persistence.Configurations;

// Lot 7.1c : porteurs et justificatifs. Clés étrangères composites (Id, OrganizationId) : un justificatif, un retrait ou un
// audit reste dans l'organisation de son porteur. Les seules modifications permises (rectification, effacement) sont
// encadrées par des triggers et par les droits de colonne de janus_runtime.

internal sealed class HolderConfiguration : IEntityTypeConfiguration<Holder>
{
    public void Configure(EntityTypeBuilder<Holder> e)
    {
        e.ToTable("Holders", t =>
        {
            // Effacé si et seulement si l'identité est vide (D5).
            t.HasCheckConstraint("CK_Holders_Erasure",
                "(\"ErasedAt\" IS NULL AND \"ErasedBy\" IS NULL AND \"LastName\" IS NOT NULL AND \"FirstName\" IS NOT NULL AND \"BirthDate\" IS NOT NULL)"
                + " OR (\"ErasedAt\" IS NOT NULL AND \"ErasedBy\" IS NOT NULL AND \"LastName\" IS NULL AND \"FirstName\" IS NULL AND \"BirthDate\" IS NULL)");
            t.HasCheckConstraint("CK_Holders_Names",
                $"(\"LastName\" IS NULL OR char_length(\"LastName\") BETWEEN 1 AND {JanusSchemaLimits.HolderNameMaxLength})"
                + $" AND (\"FirstName\" IS NULL OR char_length(\"FirstName\") BETWEEN 1 AND {JanusSchemaLimits.HolderNameMaxLength})");
            t.HasCheckConstraint("CK_Holders_BirthDate", "\"BirthDate\" IS NULL OR \"BirthDate\" >= DATE '1900-01-01'");
            t.HasCheckConstraint("CK_Holders_IdentityRevision", "\"IdentityRevision\" >= 1");
        });
        e.HasKey(x => x.Id);
        e.HasAlternateKey(x => new { x.Id, x.OrganizationId }).HasName("AK_Holders_Id_OrganizationId");
        e.HasIndex(x => new { x.OrganizationId, x.RequestId }).IsUnique();
        e.Property(x => x.LastName).HasMaxLength(JanusSchemaLimits.HolderNameMaxLength);
        e.Property(x => x.FirstName).HasMaxLength(JanusSchemaLimits.HolderNameMaxLength);
        e.Property(x => x.IdentityRevision).IsRequired();
        e.Property(x => x.CreatedBy).HasMaxLength(JanusSchemaLimits.LedgerActorMaxLength).IsRequired();
        e.Property(x => x.CreatedAt).IsRequired();
        e.Property(x => x.ErasedBy).HasMaxLength(JanusSchemaLimits.LedgerActorMaxLength);
        e.Ignore(x => x.IsErased);
        e.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class HolderProofConfiguration : IEntityTypeConfiguration<HolderProof>
{
    public void Configure(EntityTypeBuilder<HolderProof> e)
    {
        e.ToTable("HolderProofs", t =>
        {
            t.HasCheckConstraint("CK_HolderProofs_DocumentReference",
                $"\"DocumentReference\" IS NULL OR \"DocumentReference\" ~ '{HolderProofRules.ReferenceSqlPattern}'");
            // L'émetteur ne survit pas à la référence : les deux sont effacés ensemble.
            t.HasCheckConstraint("CK_HolderProofs_Issuer",
                $"(\"Issuer\" IS NULL OR (\"DocumentReference\" IS NOT NULL AND char_length(\"Issuer\") BETWEEN 1 AND {JanusSchemaLimits.HolderIssuerMaxLength}))");
            t.HasCheckConstraint("CK_HolderProofs_Days", "\"LastValidDay\" >= \"VerifiedOn\"");
        });
        e.HasKey(x => x.Id);
        e.HasAlternateKey(x => new { x.Id, x.OrganizationId }).HasName("AK_HolderProofs_Id_OrganizationId");
        e.HasIndex(x => new { x.OrganizationId, x.RequestId }).IsUnique();
        e.HasIndex(x => new { x.HolderId, x.OrganizationId });
        e.HasIndex(x => new { x.ProfileId, x.OrganizationId });
        e.Property(x => x.DocumentReference).HasMaxLength(JanusSchemaLimits.HolderDocumentReferenceMaxLength);
        e.Property(x => x.Issuer).HasMaxLength(JanusSchemaLimits.HolderIssuerMaxLength);
        e.Property(x => x.VerifiedOn).IsRequired();
        e.Property(x => x.LastValidDay).IsRequired();
        e.Property(x => x.CreatedBy).HasMaxLength(JanusSchemaLimits.LedgerActorMaxLength).IsRequired();
        e.Property(x => x.CreatedAt).IsRequired();
        e.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<Holder>().WithMany().HasForeignKey(x => new { x.HolderId, x.OrganizationId })
            .HasPrincipalKey(h => new { h.Id, h.OrganizationId }).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<Profile>().WithMany().HasForeignKey(x => new { x.ProfileId, x.OrganizationId })
            .HasPrincipalKey(p => new { p.Id, p.OrganizationId }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class HolderProofWithdrawalConfiguration : IEntityTypeConfiguration<HolderProofWithdrawal>
{
    public void Configure(EntityTypeBuilder<HolderProofWithdrawal> e)
    {
        e.ToTable("HolderProofWithdrawals", t =>
            t.HasCheckConstraint("CK_HolderProofWithdrawals_ReasonCode",
                "\"ReasonCode\" IN (" + string.Join(", ", HolderReasonCodes.All.Select(c => "'" + c + "'")) + ")"));
        e.HasKey(x => x.Id);
        e.HasIndex(x => x.ProofId).IsUnique();
        e.HasIndex(x => new { x.ProofId, x.OrganizationId });
        e.Property(x => x.WithdrawnOn).IsRequired();
        e.Property(x => x.ReasonCode).HasMaxLength(JanusSchemaLimits.AuditActionMaxLength).IsRequired();
        e.Property(x => x.CreatedBy).HasMaxLength(JanusSchemaLimits.LedgerActorMaxLength).IsRequired();
        e.Property(x => x.CreatedAt).IsRequired();
        e.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<HolderProof>().WithMany().HasForeignKey(x => new { x.ProofId, x.OrganizationId })
            .HasPrincipalKey(p => new { p.Id, p.OrganizationId }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class HolderAuditLogConfiguration : IEntityTypeConfiguration<HolderAuditLog>
{
    public void Configure(EntityTypeBuilder<HolderAuditLog> e)
    {
        e.ToTable("HolderAuditLogs", t =>
        {
            t.HasCheckConstraint("CK_HolderAuditLogs_Action",
                "\"Action\" IN (" + string.Join(", ", HolderAuditActions.All.Select(a => "'" + a + "'")) + ")");
            // Motif fermé (D4), obligatoire exactement pour une rectification, un retrait ou un effacement.
            t.HasCheckConstraint("CK_HolderAuditLogs_ReasonCode",
                "(\"ReasonCode\" IS NULL OR \"ReasonCode\" IN (" + string.Join(", ", HolderReasonCodes.All.Select(c => "'" + c + "'")) + "))"
                + " AND ((\"Action\" IN ('RECTIFIED', 'PROOF_WITHDRAWN', 'ERASED')) = (\"ReasonCode\" IS NOT NULL))");
            // Des noms de champs, jamais des valeurs.
            t.HasCheckConstraint("CK_HolderAuditLogs_ChangedFields",
                "\"ChangedFields\" IS NULL OR \"ChangedFields\" ~ '^(lastName|firstName|birthDate|documentReference|issuer)(,(lastName|firstName|birthDate|documentReference|issuer))*$'");
        });
        e.HasKey(x => x.Id);
        e.HasIndex(x => new { x.HolderId, x.OrganizationId, x.Id });
        e.Property(x => x.Action).HasMaxLength(JanusSchemaLimits.AuditActionMaxLength).IsRequired();
        e.Property(x => x.ReasonCode).HasMaxLength(JanusSchemaLimits.AuditActionMaxLength);
        e.Property(x => x.ChangedFields).HasMaxLength(JanusSchemaLimits.HolderChangedFieldsMaxLength);
        e.Property(x => x.CreatedBy).HasMaxLength(JanusSchemaLimits.LedgerActorMaxLength).IsRequired();
        e.Property(x => x.CreatedAt).IsRequired();
        e.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<Holder>().WithMany().HasForeignKey(x => new { x.HolderId, x.OrganizationId })
            .HasPrincipalKey(h => new { h.Id, h.OrganizationId }).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<HolderProof>().WithMany().HasForeignKey(x => new { x.ProofId, x.OrganizationId })
            .HasPrincipalKey(p => new { p.Id, p.OrganizationId }).IsRequired(false).OnDelete(DeleteBehavior.Restrict);
    }
}
