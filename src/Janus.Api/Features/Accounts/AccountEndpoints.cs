using System.Security.Claims;
using Janus.Api.Features.Network;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Security;
using Janus.Domain.Accounts;
using Janus.Domain.Organizations;
using Janus.Domain.Terminals;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.Accounts;

/// <summary>
/// Comptes d'une société (ADR-011) : création, remise à zéro de l'accès, désactivation, guichet confié. Un responsable gère les
/// agents de sa société ; la plateforme ne voit et ne crée que des responsables. Personne n'agit sur son propre compte ici :
/// un responsable ne peut ni se remettre un mot de passe sans l'ancien, ni se désactiver par erreur.
/// </summary>
public static class AccountEndpoints
{
    private const string Base = "/api/organizations/{organizationCode}/accounts";

    /// <summary>Taille de page maximale.</summary>
    public const int MaxLimit = 200;

    /// <summary>Enregistre les routes.</summary>
    public static IEndpointRouteBuilder MapAccountEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(Base).RequireAuthorization(AccountPermissions.AccountsManage).RequireRateLimiting(JanusRateLimitPolicies.Admin);
        group.MapGet("", ListAsync);
        group.MapPost("", CreateAsync);
        group.MapPost("/{accountId:long}/access-reset", ResetAccessAsync);
        group.MapPost("/{accountId:long}/disablement", DisableAsync);
        group.MapPost("/{accountId:long}/enablement", EnableAsync);
        group.MapPut("/{accountId:long}/counter", AssignCounterAsync);
        // Comptes de la plateforme : jeton d'administration seulement (premier compte, secours).
        endpoints.MapPost("/api/platform/accounts", CreatePlatformAccountAsync)
            .RequireAuthorization(policy => policy.RequireRole(JanusRoles.Admin))
            .RequireRateLimiting(JanusRateLimitPolicies.Admin);
        return endpoints;
    }

    private static async Task<IResult> ListAsync(string organizationCode, int? limit, long? afterId, ClaimsPrincipal user, JanusDbContext db, CancellationToken cancellationToken)
    {
        var size = limit ?? MaxLimit;
        if (size is < 1 or > MaxLimit)
            return Results.BadRequest(new { error = "invalid_limit", message = $"limit must be between 1 and {MaxLimit}." });
        var (organization, error) = await ReferentialTransaction.FindOrganizationAsync(db, organizationCode, cancellationToken);
        if (organization is null)
            return error!;
        var roles = ManageableRoles(user);
        var items = await db.Accounts.AsNoTracking()
            .Where(a => a.OrganizationId == organization.Id && roles.Contains(a.Role) && a.Id > (afterId ?? 0))
            .OrderBy(a => a.Id).Take(size + 1)
            .Select(a => new AccountView(a.Id, a.Login, a.DisplayName, a.Role, a.Status.ToString(),
                db.Terminals.Where(t => t.Id == a.CounterId).Select(t => t.Code).SingleOrDefault(),
                a.MustChangePassword, a.SecondFactorEnabledAt != null, a.LockedUntil,
                db.AccountSessions.Where(s => s.AccountId == a.Id).Max(s => (DateTimeOffset?)s.LastSeenAt), a.CreatedAt, a.CreatedBy))
            .ToListAsync(cancellationToken);
        var hasMore = items.Count > size;
        if (hasMore)
            items.RemoveAt(items.Count - 1);
        return Results.Ok(new { items, limit = size, nextAfterId = hasMore ? items[^1].Id : (long?)null });
    }

    private static async Task<IResult> CreateAsync(
        string organizationCode, AccountCreateRequest? request, HttpContext http, ClaimsPrincipal user, JanusDbContext db, IConfiguration configuration,
        PasswordVerifier passwords, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        var (organization, error) = await ReferentialTransaction.FindOrganizationAsync(db, organizationCode, cancellationToken);
        if (organization is null)
            return error!;
        if (organization.Status == OrganizationStatus.Suspended)
            return Results.Conflict(new { error = "organization_suspended", message = "Accounts cannot be created in a suspended organization." });
        var role = AccountRoles.Normalize(request?.Role);
        if (role is null || !ManageableRoles(user).Contains(role))
            return Results.BadRequest(new { error = "invalid_role", message = $"role must be one of: {string.Join(", ", ManageableRoles(user))}." });
        return await CreateAccountAsync(request!, role, organization.Id, http, user, db, configuration, passwords, timeProvider, cancellationToken);
    }

    private static Task<IResult> CreatePlatformAccountAsync(
        AccountCreateRequest? request, HttpContext http, ClaimsPrincipal user, JanusDbContext db, IConfiguration configuration,
        PasswordVerifier passwords, TimeProvider timeProvider, CancellationToken cancellationToken) =>
        CreateAccountAsync(request ?? new AccountCreateRequest(null, null, null), AccountRoles.Platform, null, http, user, db, configuration, passwords, timeProvider, cancellationToken);

    private static async Task<IResult> CreateAccountAsync(
        AccountCreateRequest request, string role, int? organizationId, HttpContext http, ClaimsPrincipal user, JanusDbContext db, IConfiguration configuration,
        PasswordVerifier passwords, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        var login = AccountLogins.Normalize(request.Login);
        if (!AccountLogins.IsValid(login))
            return Results.BadRequest(new { error = "invalid_login", message = $"login must be {AccountLogins.MinLength} to {AccountLogins.MaxLength} characters: a-z, 0-9, '.', '-' and '_', starting and ending with a letter or a digit." });
        if (AccountLogins.IsReserved(login!))
            return Results.BadRequest(new { error = "reserved_login", message = "This login is reserved by the platform. Choose another one." });
        if (AccountLogins.NormalizeDisplayName(request.DisplayName) is not { } displayName)
            return Results.BadRequest(new { error = "invalid_display_name", message = $"displayName must be 1 to {AccountLogins.DisplayNameMaxLength} characters." });
        var (counterId, counterError) = await FindCounterAsync(db, organizationId, role, request.CounterCode, cancellationToken);
        if (counterError is not null)
            return counterError;
        var temporary = PasswordRules.GenerateTemporary();
        if (await passwords.CreateAsync(temporary, cancellationToken) is not { } hash)
            return AccountTransaction.Busy();

        var actor = ReferentialTransaction.ActorOf(user);
        var transaction = new AccountTransaction(db, configuration);
        return await transaction.RunAsync(async () =>
        {
            var now = timeProvider.GetUtcNow();
            var account = new Account
            {
                OrganizationId = organizationId,
                Login = login!,
                DisplayName = displayName,
                Role = role,
                CounterId = counterId,
                Status = AccountStatus.Active,
                PasswordHash = hash,
                PasswordChangedAt = now,
                MustChangePassword = true,
                CreatedAt = now,
                CreatedBy = actor
            };
            db.Accounts.Add(account);
            await db.SaveChangesAsync(cancellationToken);
            transaction.Audit(account, AccountAuditActions.Created, actor, now);
            await db.SaveChangesAsync(cancellationToken);
            http.Response.Headers.CacheControl = "no-store";
            return (Results.Json(new AccountAccessResult(ViewOf(account, request.CounterCode), temporary), statusCode: StatusCodes.Status201Created), true);
        }, cancellationToken);
    }

    private static async Task<IResult> ResetAccessAsync(
        string organizationCode, long accountId, AccountActionRequest? request, HttpContext http, ClaimsPrincipal user, [AsParameters] AccountServices services, CancellationToken cancellationToken)
    {
        var (db, configuration, passwords, _, strangers, timeProvider) = services;
        var temporary = PasswordRules.GenerateTemporary();
        if (await passwords.CreateAsync(temporary, cancellationToken) is not { } hash)
            return AccountTransaction.Busy();
        return await ActAsync(organizationCode, accountId, request, user, db, configuration, timeProvider, async (transaction, account, reason, now) =>
        {
            account.PasswordHash = hash;
            account.PasswordChangedAt = now;
            account.MustChangePassword = true;
            account.SecondFactorSecret = null;
            account.SecondFactorEnabledAt = null;
            account.SecondFactorLastStep = null;
            account.FailedAttempts = 0;
            account.LockedUntil = null;
            strangers.Forget(account.Id);
            await transaction.CloseSessionsAsync(account.Id, SessionEndReasons.AccessReset, now, cancellationToken);
            transaction.Audit(account, AccountAuditActions.AccessReset, ReferentialTransaction.ActorOf(user), now, reason);
            http.Response.Headers.CacheControl = "no-store";
            return Results.Ok(new AccountAccessResult(ViewOf(account, null), temporary));
        }, cancellationToken);
    }

    private static Task<IResult> DisableAsync(
        string organizationCode, long accountId, AccountActionRequest? request, ClaimsPrincipal user, JanusDbContext db, IConfiguration configuration, TimeProvider timeProvider, CancellationToken cancellationToken) =>
        ActAsync(organizationCode, accountId, request, user, db, configuration, timeProvider, async (transaction, account, reason, now) =>
        {
            if (account.Status == AccountStatus.Disabled)
                return Results.Conflict(new { error = "account_already_disabled", message = "This account is already disabled." });
            account.Status = AccountStatus.Disabled;
            await transaction.CloseSessionsAsync(account.Id, SessionEndReasons.AccountDisabled, now, cancellationToken);
            transaction.Audit(account, AccountAuditActions.Disabled, ReferentialTransaction.ActorOf(user), now, reason);
            return Results.Ok(ViewOf(account, null));
        }, cancellationToken);

    private static Task<IResult> EnableAsync(
        string organizationCode, long accountId, AccountActionRequest? request, ClaimsPrincipal user, JanusDbContext db, IConfiguration configuration, TimeProvider timeProvider, CancellationToken cancellationToken) =>
        ActAsync(organizationCode, accountId, request, user, db, configuration, timeProvider, (transaction, account, reason, now) =>
        {
            if (account.Status == AccountStatus.Active)
                return Task.FromResult(Results.Conflict(new { error = "account_already_active", message = "This account is already active." }));
            account.Status = AccountStatus.Active;
            transaction.Audit(account, AccountAuditActions.Enabled, ReferentialTransaction.ActorOf(user), now, reason);
            return Task.FromResult(Results.Ok(ViewOf(account, null)));
        }, cancellationToken);

    private static async Task<IResult> AssignCounterAsync(
        string organizationCode, long accountId, AccountCounterRequest? request, ClaimsPrincipal user, JanusDbContext db, IConfiguration configuration, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        // Le motif du journal est le guichet lui-même.
        var code = OrganizationCodes.Normalize(request?.CounterCode);
        return await ActAsync(organizationCode, accountId, new AccountActionRequest(code ?? "NONE"), user, db, configuration, timeProvider, async (transaction, account, reason, now) =>
        {
            var (counterId, error) = await FindCounterAsync(db, account.OrganizationId, account.Role, code, cancellationToken);
            if (error is not null)
                return error;
            account.CounterId = counterId;
            transaction.Audit(account, AccountAuditActions.CounterAssigned, ReferentialTransaction.ActorOf(user), now, reason);
            return Results.Ok(ViewOf(account, code));
        }, cancellationToken);
    }

    /// <summary>Action sur un compte de la société, verrouillé : 404 hors de portée, 409 sur son propre compte, motif obligatoire.</summary>
    private static async Task<IResult> ActAsync(
        string organizationCode, long accountId, AccountActionRequest? request, ClaimsPrincipal user, JanusDbContext db, IConfiguration configuration, TimeProvider timeProvider,
        Func<AccountTransaction, Account, string, DateTimeOffset, Task<IResult>> action, CancellationToken cancellationToken)
    {
        if (ReferentialTransaction.NormalizeReason(request?.Reason) is not { } reason)
            return ReferentialTransaction.InvalidReason();
        var (organization, error) = await ReferentialTransaction.FindOrganizationAsync(db, organizationCode, cancellationToken);
        if (organization is null)
            return error!;
        var transaction = new AccountTransaction(db, configuration);
        return await transaction.RunAsync(async () =>
        {
            var account = await transaction.LockAsync(accountId, cancellationToken);
            if (account is null || account.OrganizationId != organization.Id || !ManageableRoles(user).Contains(account.Role))
                return (Results.NotFound(new { error = "account_not_found" }), false);
            if (account.Id == JanusClaims.GetAccountId(user))
                return (Results.Conflict(new { error = "own_account", message = "Use your profile to change your own account. Another manager can do the rest." }), false);
            var result = await action(transaction, account, reason, timeProvider.GetUtcNow());
            var succeeded = result is IStatusCodeHttpResult { StatusCode: >= 200 and < 300 };
            if (succeeded)
                await db.SaveChangesAsync(cancellationToken);
            return (result, succeeded);
        }, cancellationToken);
    }

    private static async Task<(int? CounterId, IResult? Error)> FindCounterAsync(JanusDbContext db, int? organizationId, string role, string? counterCode, CancellationToken cancellationToken)
    {
        if (OrganizationCodes.Normalize(counterCode) is not { } code)
            return (null, null);
        if (role != AccountRoles.CounterClerk)
            return (null, Results.BadRequest(new { error = "counter_not_allowed", message = "Only a counter clerk has a counter." }));
        var counter = await db.Terminals.AsNoTracking()
            .Where(t => t.Code == code && t.OrganizationId == organizationId && t.EquipmentType == EquipmentTypes.Counter && t.Status == TerminalStatus.Active)
            .Select(t => (int?)t.Id).SingleOrDefaultAsync(cancellationToken);
        return counter is null
            ? (null, Results.BadRequest(new { error = "counter_not_found", message = "counterCode must be an active counter of this organization." }))
            : (counter, null);
    }

    /// <summary>Rôles visibles et gérables : ceux que l'appelant peut créer ; le jeton d'administration gère tous les agents.</summary>
    private static IReadOnlyList<string> ManageableRoles(ClaimsPrincipal user) =>
        user.IsInRole(JanusRoles.Admin) ? AccountRoles.Staff : AccountRoles.CreatableBy(user.FindFirstValue(ClaimTypes.Role) ?? "");

    private static AccountView ViewOf(Account account, string? counterCode) =>
        new(account.Id, account.Login, account.DisplayName, account.Role, account.Status.ToString(), OrganizationCodes.Normalize(counterCode), account.MustChangePassword,
            account.SecondFactorEnabledAt is not null, account.LockedUntil, null, account.CreatedAt, account.CreatedBy);
}
