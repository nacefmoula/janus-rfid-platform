namespace Janus.Domain.Accounts;

/// <summary>Statut d'un compte (persisté en entier).</summary>
public enum AccountStatus
{
    /// <summary>Compte utilisable.</summary>
    Active = 0,
    /// <summary>Compte désactivé : aucune connexion, sessions fermées.</summary>
    Disabled = 1
}

/// <summary>Compte nominatif (ADR-011). Un compte n'est jamais supprimé : son identifiant reste lisible dans les journaux.</summary>
public sealed class Account
{
    /// <summary>Identifiant technique.</summary>
    public long Id { get; set; }
    /// <summary>Société du compte ; null pour la plateforme seulement.</summary>
    public int? OrganizationId { get; set; }
    /// <summary>Identifiant de connexion, unique sur la plateforme et jamais réutilisé.</summary>
    public required string Login { get; set; }
    /// <summary>Nom affiché ; null pour un voyageur (son nom reste dans sa fiche client).</summary>
    public string? DisplayName { get; set; }
    /// <summary>Rôle (<see cref="AccountRoles"/>), fixé à la création.</summary>
    public required string Role { get; set; }
    /// <summary>Guichet confié à un agent de guichet.</summary>
    public int? CounterId { get; set; }
    /// <summary>Fiche client d'un voyageur.</summary>
    public long? HolderId { get; set; }
    /// <summary>Statut.</summary>
    public AccountStatus Status { get; set; }
    /// <summary>Empreinte du mot de passe (<see cref="Accounts.PasswordHash"/>).</summary>
    public required string PasswordHash { get; set; }
    /// <summary>Dernier changement du mot de passe.</summary>
    public DateTimeOffset PasswordChangedAt { get; set; }
    /// <summary>Mot de passe provisoire : la personne doit en choisir un avant tout autre usage.</summary>
    public bool MustChangePassword { get; set; }
    /// <summary>Secret du second facteur, chiffré ; null tant qu'il n'est pas demandé.</summary>
    public string? SecondFactorSecret { get; set; }
    /// <summary>Activation du second facteur ; null tant qu'un premier code n'a pas été vérifié.</summary>
    public DateTimeOffset? SecondFactorEnabledAt { get; set; }
    /// <summary>Dernier pas de temps accepté (rejeu interdit).</summary>
    public long? SecondFactorLastStep { get; set; }
    /// <summary>Échecs d'affilée depuis des appareils inconnus (<see cref="LoginThrottle.StrangerFailureLimit"/>).</summary>
    public int FailedAttempts { get; set; }
    /// <summary>Fin de l'attente imposée aux appareils inconnus ; un appareil connu a la sienne (<see cref="AccountDevice"/>).</summary>
    public DateTimeOffset? LockedUntil { get; set; }
    /// <summary>
    /// Dernière remise d'accès d'un voyageur par un guichet. Ses trajets d'avant ne sont plus montrés : un mot de passe remis à la
    /// mauvaise personne n'ouvre pas le passé de la vraie.
    /// </summary>
    public DateTimeOffset? AccessGivenAt { get; set; }
    /// <summary>Création.</summary>
    public DateTimeOffset CreatedAt { get; set; }
    /// <summary>Acteur de la création.</summary>
    public required string CreatedBy { get; set; }
}

/// <summary>Session d'un compte. Elle est fermée, jamais supprimée.</summary>
public sealed class AccountSession
{
    /// <summary>Identifiant technique.</summary>
    public long Id { get; set; }
    /// <summary>Compte.</summary>
    public long AccountId { get; set; }
    /// <summary>Empreinte SHA-256 du jeton.</summary>
    public required string TokenHash { get; set; }
    /// <summary>Ouverture.</summary>
    public DateTimeOffset CreatedAt { get; set; }
    /// <summary>Fin au plus tard.</summary>
    public DateTimeOffset ExpiresAt { get; set; }
    /// <summary>Dernière activité (arrondie : une écriture par minute au plus).</summary>
    public DateTimeOffset LastSeenAt { get; set; }
    /// <summary>Fermeture.</summary>
    public DateTimeOffset? RevokedAt { get; set; }
    /// <summary>Raison de la fermeture (<see cref="SessionEndReasons"/>).</summary>
    public string? EndReason { get; set; }

    /// <summary>Application qui l'a ouverte (<see cref="SessionClients"/>).</summary>
    public string Client { get; set; } = SessionClients.Web;
    /// <summary>Nom du téléphone, donné par l'application ; null pour le site.</summary>
    public string? DeviceName { get; set; }
    /// <summary>Empreinte de la clé du téléphone (<see cref="DeviceProof"/>) ; null pour le site.</summary>
    public string? DeviceKeyThumbprint { get; set; }

    /// <summary>Indique que la session est utilisable à l'instant <paramref name="now"/>.</summary>
    public bool IsOpen(DateTimeOffset now) => RevokedAt is null && now < ExpiresAt && now < LastSeenAt + SessionClients.IdleTimeout(Client);
}

/// <summary>Appareil qui s'est déjà connecté à ce compte : navigateur ou téléphone. Il a son propre compteur d'échecs.</summary>
public sealed class AccountDevice
{
    /// <summary>Compte.</summary>
    public long AccountId { get; set; }
    /// <summary>Empreinte SHA-256 de ce qui désigne l'appareil : son cookie, ou la clé du téléphone.</summary>
    public required string DeviceHash { get; set; }
    /// <summary>Première connexion réussie.</summary>
    public DateTimeOffset CreatedAt { get; set; }
    /// <summary>Échecs d'affilée depuis cet appareil.</summary>
    public int FailedAttempts { get; set; }
    /// <summary>Fin de l'attente imposée à cet appareil.</summary>
    public DateTimeOffset? LockedUntil { get; set; }
}

/// <summary>Raisons de fermeture d'une session (liste fermée, contrainte en base).</summary>
public static class SessionEndReasons
{
    /// <summary>Déconnexion demandée par la personne.</summary>
    public const string LoggedOut = "LOGGED_OUT";
    /// <summary>Changement de mot de passe : toutes les autres sessions sont fermées.</summary>
    public const string PasswordChanged = "PASSWORD_CHANGED";
    /// <summary>Remise à zéro de l'accès par un responsable.</summary>
    public const string AccessReset = "ACCESS_RESET";
    /// <summary>Compte désactivé.</summary>
    public const string AccountDisabled = "ACCOUNT_DISABLED";
    /// <summary>Appareil retiré par la personne, ou remplacé par un plus récent (ADR-014).</summary>
    public const string DeviceRemoved = "DEVICE_REMOVED";

    /// <summary>Toutes les valeurs.</summary>
    public static IReadOnlyList<string> All { get; } = [LoggedOut, PasswordChanged, AccessReset, AccountDisabled, DeviceRemoved];
}

/// <summary>Trace en ajout seul de la vie d'un compte. Jamais de mot de passe, de code ni de jeton.</summary>
public sealed class AccountAuditLog
{
    /// <summary>Identifiant technique (ordre d'engagement).</summary>
    public long Id { get; set; }
    /// <summary>Société du compte ; null pour la plateforme.</summary>
    public int? OrganizationId { get; set; }
    /// <summary>Compte concerné.</summary>
    public long AccountId { get; set; }
    /// <summary>Action (<see cref="AccountAuditActions"/>).</summary>
    public required string Action { get; set; }
    /// <summary>Motif donné par l'acteur.</summary>
    public string? Reason { get; set; }
    /// <summary>Acteur authentifié (l'identifiant du compte lui-même pour une connexion).</summary>
    public required string Actor { get; set; }
    /// <summary>Horodatage serveur.</summary>
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Actions du journal des comptes (liste fermée, contrainte en base).</summary>
public static class AccountAuditActions
{
    /// <summary>Compte créé.</summary>
    public const string Created = "ACCOUNT_CREATED";
    /// <summary>Connexion réussie.</summary>
    public const string LoggedIn = "LOGIN_SUCCEEDED";
    /// <summary>Attente imposée après des échecs répétés.</summary>
    public const string Locked = "LOGIN_LOCKED";
    /// <summary>Bonne personne, mauvaise application : le mot de passe était juste.</summary>
    public const string Refused = "LOGIN_REFUSED";
    /// <summary>Mot de passe changé par la personne.</summary>
    public const string PasswordChanged = "PASSWORD_CHANGED";
    /// <summary>Accès remis à zéro : mot de passe provisoire et second facteur retiré.</summary>
    public const string AccessReset = "ACCESS_RESET";
    /// <summary>Second facteur activé.</summary>
    public const string SecondFactorEnabled = "SECOND_FACTOR_ENABLED";
    /// <summary>Compte désactivé.</summary>
    public const string Disabled = "ACCOUNT_DISABLED";
    /// <summary>Compte réactivé.</summary>
    public const string Enabled = "ACCOUNT_ENABLED";
    /// <summary>Guichet confié ou retiré.</summary>
    public const string CounterAssigned = "COUNTER_ASSIGNED";

    /// <summary>Toutes les valeurs.</summary>
    public static IReadOnlyList<string> All { get; } =
        [Created, LoggedIn, Locked, Refused, PasswordChanged, AccessReset, SecondFactorEnabled, Disabled, Enabled, CounterAssigned];
}
