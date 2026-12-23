namespace Janus.Api.Features.Accounts;

/// <summary>Connexion.</summary>
/// <param name="Login">Identifiant.</param>
/// <param name="Password">Mot de passe.</param>
/// <param name="Code">Code à six chiffres, si le second facteur est activé.</param>
public sealed record LoginRequest(string? Login, string? Password, string? Code = null);

/// <summary>Changement de son propre mot de passe.</summary>
public sealed record PasswordChangeRequest(string? CurrentPassword, string? NewPassword);

/// <summary>Demande d'un secret de second facteur.</summary>
public sealed record SecondFactorEnrollmentRequest(string? CurrentPassword);

/// <summary>Activation du second facteur par un premier code.</summary>
public sealed record SecondFactorActivationRequest(string? Code);

/// <summary>Secret du second facteur, rendu une seule fois.</summary>
/// <param name="Secret">Secret en base32, à taper à la main.</param>
/// <param name="Uri">Adresse <c>otpauth://</c> à afficher en code imagé.</param>
public sealed record SecondFactorEnrollment(string Secret, string Uri);

/// <summary>Session en cours, telle que la page l'utilise.</summary>
/// <param name="Login">Identifiant.</param>
/// <param name="DisplayName">Nom affiché.</param>
/// <param name="Role">Rôle.</param>
/// <param name="Permissions">Droits en vigueur (réduits tant qu'une étape est en attente).</param>
/// <param name="OrganizationCode">Société ; null pour la plateforme.</param>
/// <param name="OrganizationName">Nom de la société.</param>
/// <param name="CounterCode">Guichet confié à l'agent.</param>
/// <param name="PendingStep">Étape à terminer : <c>password_change_required</c>, <c>second_factor_required</c> ou null.</param>
/// <param name="SecondFactorEnabled">Second facteur activé.</param>
/// <param name="CsrfToken">Jeton à renvoyer dans l'en-tête <c>X-Janus-Csrf</c> de chaque écriture.</param>
/// <param name="ExpiresAt">Fin de la session au plus tard.</param>
public sealed record SessionView(
    string Login,
    string DisplayName,
    string Role,
    IReadOnlyList<string> Permissions,
    string? OrganizationCode,
    string? OrganizationName,
    string? CounterCode,
    string? PendingStep,
    bool SecondFactorEnabled,
    string CsrfToken,
    DateTimeOffset ExpiresAt);

/// <summary>Compte de démonstration proposé par la page de connexion (Development seulement).</summary>
public sealed record DemoAccountView(string Login, string DisplayName, string Role, string Password);

/// <summary>Création d'un compte d'agent.</summary>
/// <param name="Login">Identifiant.</param>
/// <param name="DisplayName">Nom affiché.</param>
/// <param name="Role">Rôle.</param>
/// <param name="CounterCode">Guichet confié (agent de guichet seulement).</param>
public sealed record AccountCreateRequest(string? Login, string? DisplayName, string? Role, string? CounterCode = null);

/// <summary>Action sur un compte, avec son motif.</summary>
public sealed record AccountActionRequest(string? Reason);

/// <summary>Guichet confié à un agent ; null pour le retirer.</summary>
public sealed record AccountCounterRequest(string? CounterCode);

/// <summary>Compte, tel que le responsable le consulte (jamais d'empreinte ni de secret).</summary>
public sealed record AccountView(
    long Id,
    string Login,
    string? DisplayName,
    string Role,
    string Status,
    string? CounterCode,
    bool MustChangePassword,
    bool SecondFactorEnabled,
    DateTimeOffset? LockedUntil,
    DateTimeOffset? LastSeenAt,
    DateTimeOffset CreatedAt,
    string CreatedBy);

/// <summary>Compte créé ou remis à zéro : le mot de passe provisoire n'est rendu qu'ici, une seule fois.</summary>
public sealed record AccountAccessResult(AccountView Account, string TemporaryPassword);
