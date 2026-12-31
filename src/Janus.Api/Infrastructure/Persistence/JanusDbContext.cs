using Janus.Domain.Accounting;
using Janus.Domain.Accounts;
using Janus.Domain.Cards;
using Janus.Domain.Catalog;
using Janus.Domain.EdgeSync;
using Janus.Domain.Field;
using Janus.Domain.Holders;
using Janus.Domain.Network;
using Janus.Domain.OnlineSales;
using Janus.Domain.Organizations;
using Janus.Domain.Passes;
using Janus.Domain.Sales;
using Janus.Domain.Terminals;
using Janus.Domain.Tills;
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
    /// <summary>Suspensions et reprises des organisations (append-only).</summary>
    public DbSet<OrganizationStatusChange> OrganizationStatusChanges => Set<OrganizationStatusChange>();
    /// <summary>Bornes enrôlées (empreinte du jeton uniquement).</summary>
    public DbSet<Terminal> Terminals => Set<Terminal>();
    /// <summary>Jetons et certificats remis aux équipements après leur enrôlement (append-only).</summary>
    public DbSet<EquipmentCredential> EquipmentCredentials => Set<EquipmentCredential>();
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
    /// <summary>Noms arabes du référentiel, en ajout seul.</summary>
    public DbSet<ArabicName> ArabicNames => Set<ArabicName>();
    /// <summary>Profils (lot 7.1b, ajout seul).</summary>
    public DbSet<Profile> Profiles => Set<Profile>();
    /// <summary>Versions datées des profils (lot 7.1b, ajout seul).</summary>
    public DbSet<ProfileVersion> ProfileVersions => Set<ProfileVersion>();
    /// <summary>Produits vendus (lot 7.1b, ajout seul).</summary>
    public DbSet<Product> Products => Set<Product>();
    /// <summary>Sections couvertes par les produits (lot 7.1b, ajout seul).</summary>
    public DbSet<ProductSection> ProductSections => Set<ProductSection>();
    /// <summary>Grilles de prix versionnées (lot 7.1b, ajout seul).</summary>
    public DbSet<PriceGrid> PriceGrids => Set<PriceGrid>();
    /// <summary>Prix des grilles (lot 7.1b, ajout seul).</summary>
    public DbSet<PriceGridEntry> PriceGridEntries => Set<PriceGridEntry>();
    /// <summary>Porteurs (lot 7.1c) : seules la rectification et l'effacement modifient leur identité.</summary>
    public DbSet<Holder> Holders => Set<Holder>();
    /// <summary>Justificatifs des porteurs (lot 7.1c) : des références, jamais des copies.</summary>
    public DbSet<HolderProof> HolderProofs => Set<HolderProof>();
    /// <summary>Retraits de justificatifs (lot 7.1c, ajout seul).</summary>
    public DbSet<HolderProofWithdrawal> HolderProofWithdrawals => Set<HolderProofWithdrawal>();
    /// <summary>Audit des porteurs, sans aucune valeur personnelle (lot 7.1c, ajout seul).</summary>
    public DbSet<HolderAuditLog> HolderAuditLogs => Set<HolderAuditLog>();
    /// <summary>Ventes au guichet (lot 7.2a, en ajout seul).</summary>
    public DbSet<Sale> Sales => Set<Sale>();
    /// <summary>Lots de ventes reçus (lot 7.2a, en ajout seul).</summary>
    public DbSet<SaleBatch> SaleBatches => Set<SaleBatch>();
    /// <summary>Anomalies des ventes (lot 7.2a, en ajout seul).</summary>
    public DbSet<SaleAnomaly> SaleAnomalies => Set<SaleAnomaly>();
    /// <summary>Liens carte-porteur (lot 7.2a, en ajout seul).</summary>
    public DbSet<CardHolder> CardHolders => Set<CardHolder>();
    /// <summary>Déclarations de perte ou de vol (lot 7.2b-2, en ajout seul, une par carte).</summary>
    public DbSet<CardLossDeclaration> CardLossDeclarations => Set<CardLossDeclaration>();
    /// <summary>Comptes nominatifs (ADR-011) : jamais supprimés ni réattribués.</summary>
    public DbSet<Account> Accounts => Set<Account>();
    /// <summary>Sessions des comptes (ADR-011) : empreinte du jeton uniquement.</summary>
    public DbSet<AccountSession> AccountSessions => Set<AccountSession>();
    /// <summary>Appareils qui se sont déjà connectés, avec leur propre compteur d'échecs (ADR-011).</summary>
    public DbSet<AccountDevice> AccountDevices => Set<AccountDevice>();
    /// <summary>Journal des comptes (ADR-011, ajout seul).</summary>
    public DbSet<AccountAuditLog> AccountAuditLogs => Set<AccountAuditLog>();
    /// <summary>Contrôles à bord, en ajout seul.</summary>
    public DbSet<InspectionCheck> InspectionChecks => Set<InspectionCheck>();
    /// <summary>Constats et incidents du terrain, en ajout seul.</summary>
    public DbSet<FieldReport> FieldReports => Set<FieldReport>();
    /// <summary>Messages aux contrôleurs, en ajout seul.</summary>
    public DbSet<FieldMessage> FieldMessages => Set<FieldMessage>();
    /// <summary>Moyens d'encaissement des ventes, en ajout seul.</summary>
    public DbSet<SalePayment> SalePayments => Set<SalePayment>();
    /// <summary>Titres numériques vendus au guichet.</summary>
    public DbSet<CounterPassSale> CounterPassSales => Set<CounterPassSale>();
    /// <summary>Ouvertures de caisse, en ajout seul.</summary>
    public DbSet<TillOpening> TillOpenings => Set<TillOpening>();
    /// <summary>Fermetures de caisse, en ajout seul.</summary>
    public DbSet<TillClosing> TillClosings => Set<TillClosing>();
    /// <summary>Réglages comptables, une version par changement.</summary>
    public DbSet<AccountingSettings> AccountingSettings => Set<AccountingSettings>();
    /// <summary>Validations de caisse, en ajout seul.</summary>
    public DbSet<TillReview> TillReviews => Set<TillReview>();
    /// <summary>Remises en banque, en ajout seul.</summary>
    public DbSet<BankDeposit> BankDeposits => Set<BankDeposit>();
    /// <summary>Caisses comprises dans les remises, en ajout seul.</summary>
    public DbSet<BankDepositTill> BankDepositTills => Set<BankDepositTill>();
    /// <summary>Lignes de relevé de banque, en ajout seul.</summary>
    public DbSet<BankLine> BankLines => Set<BankLine>();
    /// <summary>Rapprochements bancaires, annulables une fois.</summary>
    public DbSet<BankMatch> BankMatches => Set<BankMatch>();
    /// <summary>Mois comptables fermés, en ajout seul.</summary>
    public DbSet<AccountingMonth> AccountingMonths => Set<AccountingMonth>();
    /// <summary>Écritures des mois fermés, en ajout seul.</summary>
    public DbSet<AccountingEntry> AccountingEntries => Set<AccountingEntry>();

    /// <summary>Dossiers d'abonnement en ligne (ADR-018).</summary>
    public DbSet<SubscriptionApplication> SubscriptionApplications => Set<SubscriptionApplication>();
    /// <summary>Images des dossiers, chiffrées et effacées dès qu'elles ne servent plus (ADR-019).</summary>
    public DbSet<ApplicationFile> ApplicationFiles => Set<ApplicationFile>();
    /// <summary>Journal des dossiers, en ajout seul.</summary>
    public DbSet<ApplicationEvent> ApplicationEvents => Set<ApplicationEvent>();
    /// <summary>Paiements en ligne.</summary>
    public DbSet<OnlinePayment> OnlinePayments => Set<OnlinePayment>();
    /// <summary>Titres numériques (ADR-017).</summary>
    public DbSet<DigitalPass> DigitalPasses => Set<DigitalPass>();
    /// <summary>Supports remis pour les titres : téléphones et feuilles.</summary>
    public DbSet<PassCredential> PassCredentials => Set<PassCredential>();
    /// <summary>Bus qui portent un autocollant.</summary>
    public DbSet<Vehicle> Vehicles => Set<Vehicle>();
    /// <summary>Montées notées par les téléphones, en ajout seul.</summary>
    public DbSet<Boarding> Boardings => Set<Boarding>();
    /// <summary>Contrôles de titres numériques, en ajout seul.</summary>
    public DbSet<PassCheck> PassChecks => Set<PassCheck>();
    /// <summary>Titres numériques présentés aux bornes, en ajout seul.</summary>
    public DbSet<PassPassage> PassPassages => Set<PassPassage>();

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(JanusDbContext).Assembly);
    }
}
