using Janus.Domain.Cards;
using Janus.Domain.EdgeSync;
using Janus.Domain.Network;
using Janus.Domain.Organizations;
using Janus.Domain.Terminals;
using Janus.Domain.Validations;
using Janus.Domain.Wallet;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Infrastructure.Persistence;

/// <summary>Contexte EF Core de la plateforme (PostgreSQL).</summary>
public sealed class JanusDbContext(DbContextOptions<JanusDbContext> options) : DbContext(options)
{
    /// <summary>Cartes émises et leur solde courant.</summary>
    public DbSet<TransitCard> Cards => Set<TransitCard>();
    /// <summary>Événements de passage reçus des terminaux.</summary>
    public DbSet<ValidationEvent> Validations => Set<ValidationEvent>();
    /// <summary>Historique des débits de validation.</summary>
    public DbSet<FareTransaction> FareTransactions => Set<FareTransaction>();
    /// <summary>Audit administratif append-only.</summary>
    public DbSet<CardAuditLog> CardAuditLogs => Set<CardAuditLog>();
    /// <summary>Journal comptable append-only.</summary>
    public DbSet<WalletLedgerEntry> WalletLedgerEntries => Set<WalletLedgerEntry>();
    /// <summary>Organisations clientes.</summary>
    public DbSet<Organization> Organizations => Set<Organization>();
    /// <summary>Bornes enrôlées (empreinte du jeton uniquement).</summary>
    public DbSet<Terminal> Terminals => Set<Terminal>();
    /// <summary>Audit append-only des bornes.</summary>
    public DbSet<TerminalAuditLog> TerminalAuditLogs => Set<TerminalAuditLog>();
    /// <summary>Passages remontés par les bornes (lot 6A.1), à côté de leur ligne Validations.</summary>
    public DbSet<EdgePassage> EdgePassages => Set<EdgePassage>();
    /// <summary>Anomalies détectées sur les passages remontés (append-only).</summary>
    public DbSet<EdgeAnomaly> EdgeAnomalies => Set<EdgeAnomaly>();
    /// <summary>Lots remontés et leurs résultats (append-only).</summary>
    public DbSet<EdgeBatch> EdgeBatches => Set<EdgeBatch>();
    /// <summary>Règlements des écritures carte sur le compte miroir (lot 6A.2, append-only).</summary>
    public DbSet<EdgeSettlement> EdgeSettlements => Set<EdgeSettlement>();
    /// <summary>Lignes du réseau (lot 7.1a, ajout seul).</summary>
    public DbSet<NetworkLine> NetworkLines => Set<NetworkLine>();
    /// <summary>Versions datées des lignes (lot 7.1a, ajout seul).</summary>
    public DbSet<NetworkLineVersion> NetworkLineVersions => Set<NetworkLineVersion>();
    /// <summary>Sections des versions de ligne (lot 7.1a, ajout seul).</summary>
    public DbSet<NetworkSection> NetworkSections => Set<NetworkSection>();
    /// <summary>Journal des jours fériés (lot 7.1a, ajout seul).</summary>
    public DbSet<PublicHolidayEvent> PublicHolidayEvents => Set<PublicHolidayEvent>();

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(JanusDbContext).Assembly);
    }
}
