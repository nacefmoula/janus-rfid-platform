namespace Janus.Api.Features.Accounts;

/// <summary>Connexion depuis une application mobile.</summary>
/// <param name="Login">Identifiant.</param>
/// <param name="Password">Mot de passe.</param>
/// <param name="Code">Code à six chiffres, si le second facteur est activé.</param>
/// <param name="Client"><c>CONTROLE</c> ou <c>VOYAGEUR</c>.</param>
/// <param name="DeviceName">Nom du téléphone, montré à la personne dans la liste de ses appareils.</param>
public sealed record MobileLoginRequest(string? Login, string? Password, string? Code, string? Client, string? DeviceName);

/// <summary>Session d'une application mobile.</summary>
/// <param name="Login">Identifiant.</param>
/// <param name="DisplayName">Nom affiché.</param>
/// <param name="Client">Application.</param>
/// <param name="OrganizationName">Nom de la société.</param>
/// <param name="PendingStep">Étape à terminer (<c>password_change_required</c>) ou null.</param>
/// <param name="ExpiresAt">Fin de la session au plus tard.</param>
public sealed record MobileSessionView(string Login, string DisplayName, string Client, string? OrganizationName, string? PendingStep, DateTimeOffset ExpiresAt);

/// <summary>Session ouverte : le jeton est rendu une seule fois, et ne vaut qu'avec la clé du téléphone.</summary>
public sealed record MobileSessionOpened(string Token, MobileSessionView Session);

/// <summary>Téléphone qui ouvre une session.</summary>
/// <param name="Client">Application.</param>
/// <param name="Name">Nom de l'appareil.</param>
/// <param name="KeyThumbprint">Empreinte de sa clé.</param>
internal sealed record MobileDevice(string Client, string Name, string KeyThumbprint);

/// <summary>Session ouverte de la personne : le site ou un téléphone.</summary>
/// <param name="Id">Session.</param>
/// <param name="Client"><c>WEB</c>, <c>CONTROLE</c> ou <c>VOYAGEUR</c>.</param>
/// <param name="DeviceName">Nom du téléphone ; null pour le site.</param>
/// <param name="CreatedAt">Connexion.</param>
/// <param name="LastSeenAt">Dernière activité.</param>
/// <param name="Current">C'est la session qui pose la question.</param>
public sealed record DeviceView(long Id, string Client, string? DeviceName, DateTimeOffset CreatedAt, DateTimeOffset LastSeenAt, bool Current);
