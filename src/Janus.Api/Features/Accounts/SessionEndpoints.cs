using System.Security.Claims;
using Janus.Api.Configuration;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Observability;
using Janus.Api.Security;
using Janus.Domain.Accounts;
using Janus.Domain.Organizations;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.Accounts;

/// <summary>
/// Connexion, déconnexion, session en cours, mot de passe et second facteur de la personne connectée (ADR-011).
/// <para>
/// Un refus de connexion ne dit jamais pourquoi : identifiant inconnu, mot de passe faux, compte désactivé ou attente imposée
/// donnent la même réponse, après le même calcul. Seule une personne qui a donné le bon mot de passe apprend qu'un code est attendu.
/// </para>
/// </summary>
public static class SessionEndpoints
{
    /// <summary>Émetteur affiché par l'application d'authentification.</summary>
    private const string Issuer = "JANUS";

    /// <summary>Enregistre les routes.</summary>
    public static IEndpointRouteBuilder MapSessionEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/session", LoginAsync).AllowAnonymous().RequireRateLimiting(JanusRateLimitPolicies.Login);
        endpoints.MapGet("/api/session", CurrentAsync).AllowAnonymous().RequireRateLimiting(JanusRateLimitPolicies.CardsRead);
        var own = endpoints.MapGroup("/api/session").RequireAuthorization(AccountPermissions.Self).RequireRateLimiting(JanusRateLimitPolicies.Admin).RequireWebSession();
        own.MapPost("/end", LogoutAsync);
        own.MapPost("/password", ChangePasswordAsync).RequireRateLimiting(JanusRateLimitPolicies.Password);
        own.MapPost("/second-factor", EnrollSecondFactorAsync).RequireRateLimiting(JanusRateLimitPolicies.Password);
        own.MapPost("/second-factor/activation", ActivateSecondFactorAsync).RequireRateLimiting(JanusRateLimitPolicies.Password);
        return endpoints;
    }

    private static Task<IResult> LoginAsync(LoginRequest? request, HttpContext http, [AsParameters] AccountServices services, CancellationToken cancellationToken) =>
        SignInAsync(request, http, services, SignInOrigin.OfBrowser(http), admit: null, async (transaction, account, gate, now) =>
        {
            gate.Succeed(DeviceCookie.Keep(http.Request, http.Response), now);
            // Toujours un nouveau jeton : un cookie posé avant la connexion ne sert jamais (fixation de session). La session
            // qu'il désignait, s'il y en avait une, est fermée : une personne en remplace une autre sur le même poste.
            if (SessionCookie.Read(http.Request) is { } previous)
            {
                var previousHash = SessionToken.ComputeHash(previous);
                await services.Db.AccountSessions.Where(s => s.TokenHash == previousHash && s.RevokedAt == null)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, now).SetProperty(x => x.EndReason, SessionEndReasons.LoggedOut), cancellationToken);
            }
            var token = transaction.OpenSession(account.Id, now);
            await services.Db.SaveChangesAsync(cancellationToken);
            SessionCookie.Write(http.Response, token);
            return Results.Ok(await DescribeAsync(services.Db, http, account, token, now + SessionToken.AbsoluteTimeout, cancellationToken));
        }, cancellationToken);

    /// <summary>
    /// Connexion, commune au site et aux applications mobiles : mot de passe, attente imposée, compte, société et code à usage unique.
    /// </summary>
    /// <param name="request">Identifiants.</param>
    /// <param name="http">Demande en cours.</param>
    /// <param name="services">Services des comptes.</param>
    /// <param name="origin">D'où vient l'essai : il décide du compteur d'échecs.</param>
    /// <param name="admit">Dernier contrôle, une fois la personne reconnue ; rend un refus ou null.</param>
    /// <param name="open">Ouvre la session, dans la transaction qui verrouille le compte, et rend la réponse.</param>
    /// <param name="cancellationToken">Arrêt demandé.</param>
    internal static async Task<IResult> SignInAsync(
        LoginRequest? request, HttpContext http, AccountServices services, SignInOrigin origin, Func<Account, IResult?>? admit,
        Func<AccountTransaction, Account, SignInGate, DateTimeOffset, Task<IResult>> open, CancellationToken cancellationToken)
    {
        var (db, configuration, passwords, protector, strangers, timeProvider) = services;
        http.Response.Headers.CacheControl = "no-store";
        var login = AccountLogins.Normalize(request?.Login);
        var password = request?.Password is { Length: > 0 and <= PasswordRules.MaxLength } supplied ? supplied : null;
        var known = AccountLogins.IsValid(login)
            ? await db.Accounts.AsNoTracking().SingleOrDefaultAsync(a => a.Login == login, cancellationToken)
            : null;

        // Même calcul pour un compte inconnu : le temps de réponse ne révèle pas quels identifiants existent.
        var verified = await passwords.VerifyAsync(password ?? "-", known?.PasswordHash ?? PasswordHash.Decoy, cancellationToken);
        if (verified is null)
            return AccountTransaction.Busy();
        if (known is null)
            return Refused(http, "unknown_account");
        var passwordIsRight = verified.Value && password is not null;
        var rehashed = passwordIsRight && PasswordHash.NeedsRehash(known.PasswordHash) ? await passwords.CreateAsync(password!, cancellationToken) : null;

        var transaction = new AccountTransaction(db, configuration);
        return await transaction.RunAsync(async () =>
        {
            var now = timeProvider.GetUtcNow();
            var account = (await transaction.LockAsync(known.Id, cancellationToken))!;
            var gate = await SignInGate.OpenAsync(transaction, strangers, db, account, origin, cancellationToken);
            if (gate.IsClosed(now))
                return (Refused(http, "account_locked"), false);
            // Le mot de passe a changé entre la vérification et le verrou : l'essai portait sur l'ancien.
            if (!passwordIsRight || account.PasswordHash != known.PasswordHash)
            {
                await gate.FailAsync(now, cancellationToken);
                return (Refused(http, "invalid_password"), true);
            }
            if (account.Status != AccountStatus.Active)
                return (Refused(http, "account_disabled"), false);
            if (account.OrganizationId is { } organizationId
                && await db.Organizations.AsNoTracking().AnyAsync(o => o.Id == organizationId && o.Status == OrganizationStatus.Suspended, cancellationToken))
                return (Results.Json(new { error = "organization_suspended", message = "This organization is suspended." }, statusCode: StatusCodes.Status401Unauthorized), false);
            if (account.MustChangePassword && account.PasswordChangedAt + PasswordRules.TemporaryLifetime < now)
                return (Results.Json(new { error = "temporary_password_expired", message = "This temporary password is too old. Ask for a new one." }, statusCode: StatusCodes.Status401Unauthorized), false);
            if (account.SecondFactorEnabledAt is not null)
            {
                if (string.IsNullOrWhiteSpace(request!.Code))
                    return (Results.Json(new { error = "second_factor_code_required", message = "Enter the code from your authenticator application." }, statusCode: StatusCodes.Status401Unauthorized), false);
                if (AcceptCode(protector, account, request.Code, now) is not { } step)
                {
                    await gate.FailAsync(now, cancellationToken);
                    Record(http, "invalid_second_factor");
                    return (Results.Json(new { error = "invalid_second_factor_code", message = "This code is not valid. Wait for the next one." }, statusCode: StatusCodes.Status401Unauthorized), true);
                }
                account.SecondFactorLastStep = step;
            }
            if (admit?.Invoke(account) is { } refusal)
            {
                // Engagé quand même : le code à usage unique a servi, et le journal garde la trace d'un mot de passe juste.
                transaction.Audit(account, AccountAuditActions.Refused, account.Login, now);
                await db.SaveChangesAsync(cancellationToken);
                return (refusal, true);
            }

            if (rehashed is not null)
                account.PasswordHash = rehashed;
            transaction.Audit(account, AccountAuditActions.LoggedIn, account.Login, now);
            return (await open(transaction, account, gate, now), true);
        }, cancellationToken);
    }

    /// <summary>Session en cours, ou 204 sans session : la page de connexion n'a pas d'erreur à afficher.</summary>
    private static async Task<IResult> CurrentAsync(HttpContext http, ClaimsPrincipal user, JanusDbContext db, CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (JanusClaims.GetSessionId(user) is not { } sessionId || SessionCookie.Read(http.Request) is not { } token)
            return Results.NoContent();
        var found = await db.AccountSessions.AsNoTracking().Where(s => s.Id == sessionId)
            .Join(db.Accounts.AsNoTracking(), s => s.AccountId, a => a.Id, (s, a) => new { s.ExpiresAt, Account = a })
            .SingleAsync(cancellationToken);
        return Results.Ok(await DescribeAsync(db, http, found.Account, token, found.ExpiresAt, cancellationToken));
    }

    private static async Task<IResult> LogoutAsync(HttpContext http, ClaimsPrincipal user, JanusDbContext db, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        var sessionId = JanusClaims.GetSessionId(user);
        var now = timeProvider.GetUtcNow();
        await db.AccountSessions.Where(s => s.Id == sessionId && s.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, now).SetProperty(x => x.EndReason, SessionEndReasons.LoggedOut), cancellationToken);
        SessionCookie.Clear(http.Response);
        return Results.NoContent();
    }

    private static Task<IResult> ChangePasswordAsync(PasswordChangeRequest? request, HttpContext http, ClaimsPrincipal user, [AsParameters] AccountServices services, CancellationToken cancellationToken) =>
        ReplacePasswordAsync(request, http, user, services, SignInOrigin.OfBrowser(http), async (transaction, account, now) =>
        {
            var token = transaction.OpenSession(account.Id, now);
            await services.Db.SaveChangesAsync(cancellationToken);
            SessionCookie.Write(http.Response, token);
            return Results.Ok(await DescribeAsync(services.Db, http, account, token, now + SessionToken.AbsoluteTimeout, cancellationToken));
        }, cancellationToken);

    /// <summary>
    /// Changement de son propre mot de passe, commun au site et aux applications mobiles. Toutes les sessions sont fermées, puis
    /// <paramref name="open"/> en ouvre une neuve pour l'appareil en cours.
    /// </summary>
    internal static async Task<IResult> ReplacePasswordAsync(
        PasswordChangeRequest? request, HttpContext http, ClaimsPrincipal user, AccountServices services, SignInOrigin origin,
        Func<AccountTransaction, Account, DateTimeOffset, Task<IResult>> open, CancellationToken cancellationToken)
    {
        var (db, configuration, passwords, _, _, timeProvider) = services;
        http.Response.Headers.CacheControl = "no-store";
        var login = user.Identity!.Name!;
        if (PasswordRules.Validate(request?.NewPassword, login) is { } refusal)
            return Results.BadRequest(new { error = refusal, message = $"The password must be {PasswordRules.MinLength} to {PasswordRules.MaxLength} characters, not common, not repetitive, and different from the login." });
        var newPassword = request!.NewPassword!;
        var (known, error) = await VerifyCurrentPasswordAsync(request.CurrentPassword, user, services, origin, cancellationToken);
        if (known is null)
            return error!;
        if (await passwords.VerifyAsync(newPassword, known.PasswordHash, cancellationToken) is not false)
            return Results.BadRequest(new { error = "password_unchanged", message = "Choose a password different from the current one." });
        if (await passwords.CreateAsync(newPassword, cancellationToken) is not { } hash)
            return AccountTransaction.Busy();

        var transaction = new AccountTransaction(db, configuration);
        return await transaction.RunAsync(async () =>
        {
            var now = timeProvider.GetUtcNow();
            var account = (await transaction.LockAsync(known.Id, cancellationToken))!;
            if (account.PasswordHash != known.PasswordHash)
                return (Results.Conflict(new { error = "password_already_changed", message = "The password has just been changed elsewhere. Sign in again." }), false);
            account.PasswordHash = hash;
            account.PasswordChangedAt = now;
            account.MustChangePassword = false;
            // Toutes les sessions sont fermées, celle-ci comprise : si une autre personne était connectée, elle ne l'est plus.
            await transaction.CloseSessionsAsync(account.Id, SessionEndReasons.PasswordChanged, now, cancellationToken);
            transaction.Audit(account, AccountAuditActions.PasswordChanged, account.Login, now);
            return (await open(transaction, account, now), true);
        }, cancellationToken);
    }

    private static async Task<IResult> EnrollSecondFactorAsync(
        SecondFactorEnrollmentRequest? request,
        HttpContext http,
        ClaimsPrincipal user,
        [AsParameters] AccountServices services,
        CancellationToken cancellationToken)
    {
        var (db, configuration, _, protector, _, _) = services;
        http.Response.Headers.CacheControl = "no-store";
        var (known, error) = await VerifyCurrentPasswordAsync(request?.CurrentPassword, user, services, SignInOrigin.OfBrowser(http), cancellationToken);
        if (known is null)
            return error!;
        var transaction = new AccountTransaction(db, configuration);
        return await transaction.RunAsync(async () =>
        {
            var account = (await transaction.LockAsync(known.Id, cancellationToken))!;
            if (account.SecondFactorEnabledAt is not null)
                return (Results.Conflict(new { error = "second_factor_already_enabled", message = "The second factor is already enabled. A manager can reset the access." }), false);
            var secret = TimeBasedCode.GenerateSecret();
            account.SecondFactorSecret = protector.Protect(secret, account.Login);
            await db.SaveChangesAsync(cancellationToken);
            return (Results.Ok(new SecondFactorEnrollment(TimeBasedCode.ToBase32(secret), TimeBasedCode.ToUri(secret, Issuer, account.Login))), true);
        }, cancellationToken);
    }

    private static async Task<IResult> ActivateSecondFactorAsync(
        SecondFactorActivationRequest? request,
        HttpContext http,
        ClaimsPrincipal user,
        JanusDbContext db,
        IConfiguration configuration,
        SecondFactorProtector protector,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        var accountId = JanusClaims.GetAccountId(user)!.Value;
        var transaction = new AccountTransaction(db, configuration);
        return await transaction.RunAsync(async () =>
        {
            var now = timeProvider.GetUtcNow();
            var account = (await transaction.LockAsync(accountId, cancellationToken))!;
            if (account.SecondFactorEnabledAt is not null)
                return (Results.Conflict(new { error = "second_factor_already_enabled", message = "The second factor is already enabled." }), false);
            if (account.SecondFactorSecret is null)
                return (Results.Conflict(new { error = "second_factor_not_requested", message = "Ask for a secret first." }), false);
            if (AcceptCode(protector, account, request?.Code, now) is not { } step)
                return (Results.BadRequest(new { error = "invalid_second_factor_code", message = "This code is not valid. Check the clock of the phone, then wait for the next code." }), false);
            account.SecondFactorEnabledAt = now;
            account.SecondFactorLastStep = step;
            transaction.Audit(account, AccountAuditActions.SecondFactorEnabled, account.Login, now);
            // Les autres sessions, ouvertes sans second facteur, sont fermées.
            await transaction.CloseSessionsAsync(account.Id, SessionEndReasons.AccessReset, now, cancellationToken, JanusClaims.GetSessionId(user));
            await db.SaveChangesAsync(cancellationToken);
            var token = SessionCookie.Read(http.Request)!;
            var expiresAt = await db.AccountSessions.Where(s => s.Id == JanusClaims.GetSessionId(user)).Select(s => s.ExpiresAt).SingleAsync(cancellationToken);
            return (Results.Ok(await DescribeAsync(db, http, account, token, expiresAt, cancellationToken)), true);
        }, cancellationToken);
    }

    /// <summary>
    /// Redemande le mot de passe avant un changement sensible. Les échecs sont comptés comme ceux d'une connexion : une session
    /// laissée ouverte ne permet pas de chercher le mot de passe.
    /// </summary>
    private static async Task<(Account? Account, IResult? Error)> VerifyCurrentPasswordAsync(
        string? password, ClaimsPrincipal user, AccountServices services, SignInOrigin origin, CancellationToken cancellationToken)
    {
        var (db, configuration, passwords, _, strangers, timeProvider) = services;
        var accountId = JanusClaims.GetAccountId(user)!.Value;
        var known = await db.Accounts.AsNoTracking().SingleAsync(a => a.Id == accountId, cancellationToken);
        var transaction = new AccountTransaction(db, configuration);
        // Pendant l'attente, le calcul, volontairement lent, n'est pas lancé : une session ne peut pas occuper le serveur à refuser.
        if ((await SignInGate.OpenAsync(transaction, strangers, db, known, origin, cancellationToken)).IsClosed(timeProvider.GetUtcNow()))
            return (null, WrongCurrentPassword());
        db.ChangeTracker.Clear();
        var usable = password is { Length: > 0 and <= PasswordRules.MaxLength };
        if (await passwords.VerifyAsync(usable ? password! : "-", known.PasswordHash, cancellationToken) is not { } verified)
            return (null, AccountTransaction.Busy());
        var accepted = false;
        var refusal = await transaction.RunAsync(async () =>
        {
            var now = timeProvider.GetUtcNow();
            var account = (await transaction.LockAsync(accountId, cancellationToken))!;
            var gate = await SignInGate.OpenAsync(transaction, strangers, db, account, origin, cancellationToken);
            if (gate.IsClosed(now))
                return (WrongCurrentPassword(), false);
            if (verified && usable && account.PasswordHash == known.PasswordHash)
            {
                accepted = true;
                return (Results.Empty, false);
            }
            await gate.FailAsync(now, cancellationToken);
            return (WrongCurrentPassword(), true);
        }, cancellationToken);
        db.ChangeTracker.Clear();
        return accepted ? (known, null) : (null, refusal);
    }

    private static IResult WrongCurrentPassword() =>
        Results.Json(new { error = "invalid_current_password", message = "The current password is wrong, or too many attempts were made. Wait a few minutes and try again." }, statusCode: StatusCodes.Status403Forbidden);

    private static long? AcceptCode(SecondFactorProtector protector, Account account, string? code, DateTimeOffset now) =>
        protector.Unprotect(account.SecondFactorSecret, account.Login) is { } secret ? TimeBasedCode.Match(secret, code, now, account.SecondFactorLastStep) : null;

    private static IResult Refused(HttpContext http, string reason)
    {
        Record(http, reason);
        return Results.Json(new { error = "invalid_credentials", message = "The login or the password is wrong, or too many attempts were made. Wait a few minutes and try again." },
            statusCode: StatusCodes.Status401Unauthorized);
    }

    /// <summary>Compte le refus sans jamais écrire l'identifiant : une personne tape parfois son mot de passe dans ce champ.</summary>
    private static void Record(HttpContext http, string reason)
    {
        JanusMetrics.SecurityAuthFailuresTotal.Add(1,
            new KeyValuePair<string, object?>("endpoint", SecurityPathHelper.NormalizeEndpoint(http.Request.Path)),
            new KeyValuePair<string, object?>("reason", reason));
        var logger = http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(SessionEndpoints));
        logger.LogWarning("Login refused ({Reason})", reason);
    }

    internal static async Task<SessionView> DescribeAsync(JanusDbContext db, HttpContext http, Account account, string token, DateTimeOffset expiresAt, CancellationToken cancellationToken)
    {
        var settings = http.RequestServices.GetRequiredService<AccountsSettings>();
        var organization = account.OrganizationId is { } organizationId
            ? await db.Organizations.AsNoTracking().SingleAsync(o => o.Id == organizationId, cancellationToken)
            : null;
        var counterCode = account.CounterId is { } counterId
            ? await db.Terminals.AsNoTracking().Where(t => t.Id == counterId).Select(t => t.Code).SingleAsync(cancellationToken)
            : null;
        var displayName = account.DisplayName ?? await db.Holders.AsNoTracking().Where(h => h.Id == account.HolderId)
            .Select(h => h.FirstName + " " + h.LastName).SingleOrDefaultAsync(cancellationToken);
        var pending = AccountAccessPolicy.PendingStep(account.Role, account.MustChangePassword, account.SecondFactorEnabledAt is not null, settings.SecondFactorRequired);
        return new SessionView(account.Login, displayName ?? account.Login, account.Role,
            pending is null ? AccountPermissions.Of(account.Role) : [AccountPermissions.Self],
            organization?.Code, organization?.Name, counterCode, pending, account.SecondFactorEnabledAt is not null, SessionToken.CsrfToken(token), expiresAt);
    }
}
