using Janus.Domain.Accounts;

namespace Janus.Api.Security;

/// <summary>
/// Noms des politiques d'autorisation. Une route de compte exige un droit de <see cref="AccountPermissions"/> (la politique porte
/// le nom du droit) ; les politiques ci-dessous sont celles des équipements et du collecteur de métriques.
/// </summary>
public static class JanusPolicies
{
    /// <summary>Rôle Terminal + permission validations:create (envoi des lots de passages de la borne).</summary>
    public const string TerminalOnly = "TerminalOnly";
    /// <summary>Guichet de vente authentifié (lot 7.2a) : envoi des ventes et catalogue en vigueur.</summary>
    public const string CounterOnly = "CounterOnly";
    /// <summary>Permission cards:read (borne, ou agent autorisé), sans accès aux soldes.</summary>
    public const string CardsRead = "CardsRead";
    /// <summary>Listes signées des bornes (ADR-012).</summary>
    public const string ListsRead = "ListsRead";
    /// <summary>Un équipement renouvelle ses propres jeton et certificat (ADR-012) ; le droit porte le même nom.</summary>
    public const string EquipmentSelf = "equipment:self";
    /// <summary>Permission metrics:scrape.</summary>
    public const string MetricsScrape = "MetricsScrape";
}

/// <summary>Noms des politiques de limitation de débit.</summary>
public static class JanusRateLimitPolicies
{
    /// <summary>Fenêtre glissante par administrateur.</summary>
    public const string Admin = "AdminPolicy";
    /// <summary>Fenêtre glissante par identité en lecture.</summary>
    public const string CardsRead = "CardsReadPolicy";
    /// <summary>Connexion : fenêtre d'une minute par adresse d'origine.</summary>
    public const string Login = "LoginPolicy";
    /// <summary>Connexion d'un téléphone : même fenêtre, plus large, car un opérateur mobile met beaucoup d'abonnés derrière une adresse.</summary>
    public const string MobileLogin = "MobileLoginPolicy";
    /// <summary>Inscription en ligne : fenêtre d'une heure par adresse d'origine.</summary>
    public const string SignUp = "SignUpPolicy";
    /// <summary>Mot de passe redemandé à une personne connectée : quelques essais par minute, car chacun coûte un calcul lent.</summary>
    public const string Password = "PasswordPolicy";
}

/// <summary>Rôles des principaux authentifiés par jeton (les rôles des comptes sont dans <see cref="AccountRoles"/>).</summary>
public static class JanusRoles
{
    /// <summary>Jeton d'administration de configuration (automatisation, premiers comptes).</summary>
    public const string Admin = "Admin";
    /// <summary>Borne de validation.</summary>
    public const string Terminal = "Terminal";
    /// <summary>Guichet de vente (lot 7.2a).</summary>
    public const string Counter = "Counter";
}
