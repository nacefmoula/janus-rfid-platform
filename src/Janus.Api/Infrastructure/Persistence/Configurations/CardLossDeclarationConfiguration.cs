using Janus.Domain;
using Janus.Domain.Cards;
using Janus.Domain.Organizations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Janus.Api.Infrastructure.Persistence.Configurations;

// Lot 7.2b-2 (H8, H14) : déclarations de perte ou de vol. Table en ajout seul (trigger). Clé étrangère composite
// (CardId, OrganizationId) : la déclaration reste dans l'organisation de sa carte. L'index unique sur CardId est le dernier
// rempart contre deux déclarations concurrentes (la route verrouille d'abord la ligne de la carte).
internal sealed class CardLossDeclarationConfiguration : IEntityTypeConfiguration<CardLossDeclaration>
{
    public void Configure(EntityTypeBuilder<CardLossDeclaration> e)
    {
        e.ToTable("CardLossDeclarations", t => t.HasCheckConstraint("CK_CardLossDeclarations_Reason",
            $"\"Reason\" IN ({string.Join(", ", CardLossReasons.All.Select(v => $"'{v}'"))})"));
        e.HasKey(x => x.Id);
        e.HasIndex(x => x.CardId).IsUnique();
        e.HasIndex(x => new { x.OrganizationId, x.RequestId }).IsUnique();
        e.Property(x => x.Reason).HasMaxLength(JanusSchemaLimits.SaleCodeMaxLength).IsRequired();
        e.Property(x => x.Actor).HasMaxLength(64).IsRequired(); // même borne que CardAuditLogs.Actor (même acteur)
        e.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<TransitCard>().WithMany().HasForeignKey(x => new { x.CardId, x.OrganizationId })
            .HasPrincipalKey(c => new { c.Id, c.OrganizationId }).OnDelete(DeleteBehavior.Restrict);
    }
}
