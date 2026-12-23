namespace Janus.Domain.Accounts;

/// <summary>
/// Droits portés par le principal authentifié. Une route exige un droit, jamais un rôle : la table des droits par rôle est
/// ici, à un seul endroit, et un test la compare à toutes les routes.
/// </summary>
public static class AccountPermissions
{
    /// <summary>Son propre compte : session, mot de passe, second facteur.</summary>
    public const string Self = "account:self";
    /// <summary>Comptes de la société.</summary>
    public const string AccountsManage = "accounts:manage";
    /// <summary>Servir une carte : sa fiche, son client, une déclaration de perte et son plan de remplacement.</summary>
    public const string CardsServe = "cards:serve";
    /// <summary>Inventaire des cartes, statut et libellé.</summary>
    public const string CardsManage = "cards:manage";
    /// <summary>Journal des cartes et de la société.</summary>
    public const string AuditRead = "audit:read";
    /// <summary>Chercher, créer et rectifier un client, gérer ses justificatifs.</summary>
    public const string HoldersManage = "holders:manage";
    /// <summary>Effacer un client et lire son journal.</summary>
    public const string HoldersErase = "holders:erase";
    /// <summary>Lire les lignes, le calendrier, les profils, les produits et les prix.</summary>
    public const string ReferentialRead = "referential:read";
    /// <summary>Publier les lignes, le calendrier, les profils, les produits et les prix.</summary>
    public const string ReferentialManage = "referential:manage";
    /// <summary>Lire les ventes et leurs totaux.</summary>
    public const string SalesRead = "sales:read";
    /// <summary>Lire les anomalies des bornes et des guichets.</summary>
    public const string AnomaliesRead = "anomalies:read";
    /// <summary>Enrôler, lire et révoquer les équipements.</summary>
    public const string EquipmentManage = "equipment:manage";
    /// <summary>Créer, suspendre et réactiver une société.</summary>
    public const string OrganizationsManage = "organizations:manage";
    /// <summary>Synthèse d'exploitation.</summary>
    public const string DashboardRead = "dashboard:read";
    /// <summary>Poste de guichet (vente guidée).</summary>
    public const string CounterOperate = "counter:operate";
    /// <summary>Borne d'essai de l'atelier (Development, cartes de simulation).</summary>
    public const string TerminalWorkshop = "terminal:workshop";
    /// <summary>Contrôler une carte à bord, dresser un constat, lire les messages du responsable.</summary>
    public const string FieldOperate = "field:operate";
    /// <summary>Lire les signalements du terrain et écrire aux contrôleurs.</summary>
    public const string FieldManage = "field:manage";
    /// <summary>Lire les caisses, la banque, les partages et les écritures.</summary>
    public const string AccountingRead = "accounting:read";
    /// <summary>Valider une caisse, rapprocher la banque, régler les comptes et fermer un mois.</summary>
    public const string AccountingManage = "accounting:manage";
    /// <summary>Voir ses propres cartes et trajets, déclarer sa carte perdue.</summary>
    public const string TravellerSelf = "traveller:self";

    private static readonly Dictionary<string, string[]> ByRole = new(StringComparer.Ordinal)
    {
        [AccountRoles.Manager] =
        [
            Self, AccountsManage, CardsServe, CardsManage, AuditRead, HoldersManage, HoldersErase, ReferentialRead, ReferentialManage,
            SalesRead, AnomaliesRead, EquipmentManage, DashboardRead, CounterOperate, TerminalWorkshop, FieldManage,
            AccountingRead
        ],
        [AccountRoles.CounterClerk] = [Self, CardsServe, HoldersManage, ReferentialRead, CounterOperate],
        [AccountRoles.Inspector] = [Self, ReferentialRead, FieldOperate],
        [AccountRoles.Accountant] = [Self, ReferentialRead, SalesRead, AccountingRead, AccountingManage],
        [AccountRoles.Traveller] = [Self, TravellerSelf],
        [AccountRoles.Platform] = [Self, OrganizationsManage, AccountsManage]
    };

    /// <summary>Tous les droits qu'un compte peut porter.</summary>
    public static IReadOnlyList<string> All { get; } = ByRole.Values.SelectMany(p => p).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();

    /// <summary>Droits d'un rôle ; aucun pour un rôle inconnu.</summary>
    public static IReadOnlyList<string> Of(string role) => ByRole.TryGetValue(role, out var permissions) ? permissions : [];
}
