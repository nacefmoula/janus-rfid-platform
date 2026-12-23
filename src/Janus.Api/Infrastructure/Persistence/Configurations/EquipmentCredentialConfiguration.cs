using Janus.Domain;
using Janus.Domain.Terminals;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Janus.Api.Infrastructure.Persistence.Configurations;

internal sealed class EquipmentCredentialConfiguration : IEntityTypeConfiguration<EquipmentCredential>
{
    public void Configure(EntityTypeBuilder<EquipmentCredential> e)
    {
        e.ToTable("EquipmentCredentials", t =>
        {
            t.HasCheckConstraint("CK_EquipmentCredentials_Kind", "\"Kind\" IN ('RENEWED', 'RESET')");
            t.HasCheckConstraint("CK_EquipmentCredentials_TokenHash", "\"TokenHash\" ~ '^[0-9A-F]{64}$'");
            t.HasCheckConstraint("CK_EquipmentCredentials_Thumbprint", "\"CertificateThumbprint\" ~ '^[0-9A-F]{64}$'");
            t.HasCheckConstraint("CK_EquipmentCredentials_ExpiresAfterIssue", "\"ExpiresAt\" > \"IssuedAt\"");
            // Un renouvellement remet toujours un certificat ; une remise à zéro n'en remet jamais.
            t.HasCheckConstraint("CK_EquipmentCredentials_Certificate",
                "(\"Kind\" = 'RENEWED') = (\"CertificateThumbprint\" IS NOT NULL) AND (\"CertificateThumbprint\" IS NULL) = (\"CertificateSerial\" IS NULL) " +
                "AND (\"CertificateThumbprint\" IS NULL) = (\"CertificateExpiresAt\" IS NULL)");
        });
        e.HasKey(x => x.Id);
        e.HasIndex(x => x.TokenHash).IsUnique();
        e.HasIndex(x => x.CertificateThumbprint).IsUnique();
        e.HasIndex(x => new { x.TerminalId, x.Id });
        e.Property(x => x.Kind).HasMaxLength(JanusSchemaLimits.EquipmentTypeMaxLength).IsRequired();
        e.Property(x => x.TokenHash).HasMaxLength(JanusSchemaLimits.Sha256HexLength).IsRequired();
        e.Property(x => x.CertificateThumbprint).HasMaxLength(JanusSchemaLimits.Sha256HexLength);
        e.Property(x => x.CertificateSerial).HasMaxLength(JanusSchemaLimits.CertificateSerialMaxLength);
        e.Property(x => x.IssuedBy).HasMaxLength(JanusSchemaLimits.LedgerActorMaxLength).IsRequired();
        e.HasOne<Terminal>().WithMany().HasForeignKey(x => new { x.TerminalId, x.OrganizationId })
            .HasPrincipalKey(x => new { x.Id, x.OrganizationId }).OnDelete(DeleteBehavior.Restrict);
    }
}
