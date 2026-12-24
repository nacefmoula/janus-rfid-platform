using Janus.Domain;
using Janus.Domain.Accounts;
using Janus.Domain.Holders;
using Janus.Domain.Organizations;
using Janus.Domain.Terminals;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Janus.Api.Infrastructure.Persistence.Configurations;

// ADR-011 : comptes nominatifs, sessions et journal des comptes. Un compte n'est jamais supprimé ni réattribué ; une session
// fermée ne se rouvre pas ; le journal est en ajout seul (triggers de la migration AddAccounts).

internal sealed class AccountConfiguration : IEntityTypeConfiguration<Account>
{
    /// <summary>Longueur maximale du secret chiffré du second facteur (version, nonce, texte chiffré et étiquette en base64).</summary>
    private const int SecretMaxLength = 128;

    public void Configure(EntityTypeBuilder<Account> e)
    {
        e.ToTable("Accounts", t =>
        {
            t.HasCheckConstraint("CK_Accounts_Login", "\"Login\" ~ '^[a-z0-9][a-z0-9._-]{1,62}[a-z0-9]$'");
            t.HasCheckConstraint("CK_Accounts_Role", $"\"Role\" IN ({SqlList(AccountRoles.All)})");
            t.HasCheckConstraint("CK_Accounts_Status", "\"Status\" IN (0, 1)");
            // La plateforme n'appartient à aucune société, tous les autres comptes à une seule.
            t.HasCheckConstraint("CK_Accounts_Organization", $"(\"Role\" = '{AccountRoles.Platform}') = (\"OrganizationId\" IS NULL)");
            // Le nom d'un voyageur reste dans sa fiche client : l'effacement de la fiche l'efface partout.
            t.HasCheckConstraint("CK_Accounts_Holder", $"(\"Role\" = '{AccountRoles.Traveller}') = (\"HolderId\" IS NOT NULL)");
            t.HasCheckConstraint("CK_Accounts_DisplayName", $"(\"Role\" = '{AccountRoles.Traveller}') = (\"DisplayName\" IS NULL)");
            t.HasCheckConstraint("CK_Accounts_Counter", $"\"CounterId\" IS NULL OR \"Role\" = '{AccountRoles.CounterClerk}'");
            t.HasCheckConstraint("CK_Accounts_SecondFactor", "\"SecondFactorSecret\" IS NOT NULL OR (\"SecondFactorEnabledAt\" IS NULL AND \"SecondFactorLastStep\" IS NULL)");
            t.HasCheckConstraint("CK_Accounts_FailedAttempts", "\"FailedAttempts\" >= 0");
        });
        e.HasKey(x => x.Id);
        e.HasIndex(x => x.Login).IsUnique();
        e.HasIndex(x => new { x.OrganizationId, x.Id });
        e.HasIndex(x => x.HolderId).IsUnique();
        e.Property(x => x.Login).HasMaxLength(AccountLogins.MaxLength).IsRequired();
        e.Property(x => x.DisplayName).HasMaxLength(AccountLogins.DisplayNameMaxLength);
        e.Property(x => x.Role).HasMaxLength(JanusSchemaLimits.EquipmentTypeMaxLength).IsRequired();
        e.Property(x => x.PasswordHash).HasMaxLength(PasswordHash.MaxLength).IsRequired();
        e.Property(x => x.SecondFactorSecret).HasMaxLength(SecretMaxLength);
        e.Property(x => x.CreatedBy).HasMaxLength(JanusSchemaLimits.LedgerActorMaxLength).IsRequired();
        e.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<Terminal>().WithMany().HasForeignKey(x => new { x.CounterId, x.OrganizationId }).HasPrincipalKey(x => new { x.Id, x.OrganizationId }).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<Holder>().WithMany().HasForeignKey(x => new { x.HolderId, x.OrganizationId }).HasPrincipalKey(x => new { x.Id, x.OrganizationId }).OnDelete(DeleteBehavior.Restrict);
    }

    internal static string SqlList(IEnumerable<string> values) => string.Join(", ", values.Select(v => $"'{v}'"));
}

internal sealed class AccountSessionConfiguration : IEntityTypeConfiguration<AccountSession>
{
    public void Configure(EntityTypeBuilder<AccountSession> e)
    {
        e.ToTable("AccountSessions", t =>
        {
            t.HasCheckConstraint("CK_AccountSessions_TokenHash", "\"TokenHash\" ~ '^[0-9A-F]{64}$'");
            t.HasCheckConstraint("CK_AccountSessions_End",
                $"(\"RevokedAt\" IS NULL) = (\"EndReason\" IS NULL) AND (\"EndReason\" IS NULL OR \"EndReason\" IN ({AccountConfiguration.SqlList(SessionEndReasons.All)}))");
            t.HasCheckConstraint("CK_AccountSessions_ExpiresAfterCreation", "\"ExpiresAt\" > \"CreatedAt\"");
            // ADR-014 : une session mobile a toujours sa clé et son nom d'appareil, une session du site jamais.
            t.HasCheckConstraint("CK_AccountSessions_Client",
                $"\"Client\" IN ({AccountConfiguration.SqlList(SessionClients.All)}) AND (\"Client\" = 'WEB') = (\"DeviceKeyThumbprint\" IS NULL) AND (\"Client\" = 'WEB') = (\"DeviceName\" IS NULL)");
        });
        e.HasKey(x => x.Id);
        e.HasIndex(x => x.TokenHash).IsUnique();
        e.HasIndex(x => x.AccountId).HasFilter("\"RevokedAt\" IS NULL");
        e.Property(x => x.TokenHash).HasMaxLength(JanusSchemaLimits.Sha256HexLength).IsRequired();
        e.Property(x => x.EndReason).HasMaxLength(JanusSchemaLimits.AuditActionMaxLength);
        e.Property(x => x.Client).HasMaxLength(JanusSchemaLimits.AuditActionMaxLength).HasDefaultValue(SessionClients.Web).IsRequired();
        e.Property(x => x.DeviceName).HasMaxLength(SessionClients.DeviceNameMaxLength);
        e.Property(x => x.DeviceKeyThumbprint).HasMaxLength(DeviceProof.ThumbprintLength);
        e.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class AccountDeviceConfiguration : IEntityTypeConfiguration<AccountDevice>
{
    public void Configure(EntityTypeBuilder<AccountDevice> e)
    {
        e.ToTable("AccountDevices", t =>
        {
            t.HasCheckConstraint("CK_AccountDevices_DeviceHash", "\"DeviceHash\" ~ '^[0-9A-F]{64}$'");
            t.HasCheckConstraint("CK_AccountDevices_FailedAttempts", "\"FailedAttempts\" >= 0");
        });
        e.HasKey(x => new { x.AccountId, x.DeviceHash });
        e.Property(x => x.DeviceHash).HasMaxLength(JanusSchemaLimits.Sha256HexLength).IsRequired();
        e.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class AccountAuditLogConfiguration : IEntityTypeConfiguration<AccountAuditLog>
{
    public void Configure(EntityTypeBuilder<AccountAuditLog> e)
    {
        e.ToTable("AccountAuditLogs", t =>
            t.HasCheckConstraint("CK_AccountAuditLogs_Action", $"\"Action\" IN ({AccountConfiguration.SqlList(AccountAuditActions.All)})"));
        e.HasKey(x => x.Id);
        e.HasIndex(x => new { x.OrganizationId, x.Id });
        e.HasIndex(x => new { x.AccountId, x.Id });
        e.Property(x => x.Action).HasMaxLength(JanusSchemaLimits.AuditActionMaxLength).IsRequired();
        e.Property(x => x.Reason).HasMaxLength(JanusSchemaLimits.AuditReasonMaxLength);
        e.Property(x => x.Actor).HasMaxLength(JanusSchemaLimits.LedgerActorMaxLength).IsRequired();
        e.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
    }
}
