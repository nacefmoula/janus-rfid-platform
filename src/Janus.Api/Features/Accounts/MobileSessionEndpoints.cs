using System.Security.Claims;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Observability;
using Janus.Api.Security;
using Janus.Domain;
using Janus.Domain.Accounts;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.Accounts;

/// <summary>
/// Sessions des applications mobiles (ADR-014) et liste des appareils connectés. Chaque demande porte une preuve signée par la clé du
/// téléphone : un jeton volé ne suffit pas. Une application n'ouvre qu'à son rôle.
/// </summary>
public static class MobileSessionEndpoints
{
    private const string UnnamedDevice = "Téléphone";

    /// <summary>Enregistre les routes.</summary>
    public static IEndpointRouteBuilder MapMobileSessionEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/mobile/session", OpenAsync).AllowAnonymous().RequireRateLimiting(JanusRateLimitPolicies.MobileLogin);
        var own = endpoints.MapGroup("/api/mobile/session").RequireAuthorization(AccountPermissions.Self).RequireRateLimiting(JanusRateLimitPolicies.Admin).RequireMobileSession();
        own.MapGet("/", CurrentAsync);
        own.MapPost("/end", EndAsync);
        own.MapPost("/password", ChangePasswordAsync).RequireRateLimiting(JanusRateLimitPolicies.Password);
        var devices = endpoints.MapGroup("/api/account/devices").RequireAuthorization(AccountPermissions.Self).RequireRateLimiting(JanusRateLimitPolicies.Admin);
        devices.MapGet("/", DevicesAsync);
        devices.MapPost("/{deviceId:long}/end", RemoveDeviceAsync);
        return endpoints;
    }

    private static async Task<IResult> OpenAsync(
        MobileLoginRequest? request, HttpContext http, DeviceProofGuard guard, [AsParameters] AccountServices services, CancellationToken cancellationToken)
    {
        if (SessionClients.NormalizeMobile(request?.Client) is not { } client)
            return Results.BadRequest(new { error = "invalid_client", message = "client must be CONTROLE or VOYAGEUR." });
        // La clé du téléphone est vérifiée avant le mot de passe : sans elle, la session ne pourrait pas servir.
        var (proof, refusal) = guard.Check(http.Request, token: null);
        if (proof is null || !guard.Accept(proof))
            return RefuseProof(http, refusal ?? DeviceProofGuard.Replayed);
        var device = new MobileDevice(client, ShortText.ReadOrNull(request!.DeviceName, SessionClients.DeviceNameMaxLength) ?? UnnamedDevice, proof.KeyThumbprint);
        return await SessionEndpoints.SignInAsync(new LoginRequest(request.Login, request.Password, request.Code), http, services, SignInOrigin.OfPhone(http, proof.KeyThumbprint),
            account => account.Role == SessionClients.RoleOf(client) ? null : WrongApplication(),
            (transaction, account, gate, now) =>
            {
                gate.Succeed(DeviceCookie.HashOfPhone(device.KeyThumbprint), now);
                return OpenDeviceAsync(transaction, account, device, now, http, services.Db, cancellationToken);
            }, cancellationToken);
    }

    private static async Task<IResult> OpenDeviceAsync(
        AccountTransaction transaction, Account account, MobileDevice device, DateTimeOffset now, HttpContext http, JanusDbContext db, CancellationToken cancellationToken)
    {
        var token = await transaction.OpenDeviceSessionAsync(account.Id, device, now, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return Results.Ok(new MobileSessionOpened(token, await DescribeAsync(db, http, account, device.Client, now + SessionClients.AbsoluteTimeout(device.Client), cancellationToken)));
    }

    private static async Task<IResult> CurrentAsync(HttpContext http, ClaimsPrincipal user, JanusDbContext db, CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        var sessionId = JanusClaims.GetSessionId(user);
        var found = await db.AccountSessions.AsNoTracking().Where(s => s.Id == sessionId)
            .Join(db.Accounts.AsNoTracking(), s => s.AccountId, a => a.Id, (s, a) => new { s.Client, s.ExpiresAt, Account = a })
            .SingleAsync(cancellationToken);
        return Results.Ok(await DescribeAsync(db, http, found.Account, found.Client, found.ExpiresAt, cancellationToken));
    }

    private static async Task<IResult> EndAsync(ClaimsPrincipal user, JanusDbContext db, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        await CloseAsync(db, JanusClaims.GetSessionId(user)!.Value, JanusClaims.GetAccountId(user)!.Value, SessionEndReasons.LoggedOut, timeProvider, cancellationToken);
        return Results.NoContent();
    }

    private static async Task<IResult> ChangePasswordAsync(
        PasswordChangeRequest? request, HttpContext http, ClaimsPrincipal user, [AsParameters] AccountServices services, CancellationToken cancellationToken)
    {
        var sessionId = JanusClaims.GetSessionId(user);
        var device = await services.Db.AccountSessions.AsNoTracking().Where(s => s.Id == sessionId)
            .Select(s => new MobileDevice(s.Client, s.DeviceName!, s.DeviceKeyThumbprint!)).SingleAsync(cancellationToken);
        return await SessionEndpoints.ReplacePasswordAsync(request, http, user, services, SignInOrigin.OfPhone(http, device.KeyThumbprint),
            (transaction, account, now) => OpenDeviceAsync(transaction, account, device, now, http, services.Db, cancellationToken), cancellationToken);
    }

    private static async Task<IResult> DevicesAsync(HttpContext http, ClaimsPrincipal user, JanusDbContext db, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        var accountId = JanusClaims.GetAccountId(user);
        var current = JanusClaims.GetSessionId(user);
        var now = timeProvider.GetUtcNow();
        var sessions = await db.AccountSessions.AsNoTracking().Where(s => s.AccountId == accountId && s.RevokedAt == null && s.ExpiresAt > now)
            .OrderByDescending(s => s.LastSeenAt).ToListAsync(cancellationToken);
        return Results.Ok(sessions.Where(s => s.IsOpen(now)).Select(s => new DeviceView(s.Id, s.Client, s.DeviceName, s.CreatedAt, s.LastSeenAt, s.Id == current)));
    }

    private static async Task<IResult> RemoveDeviceAsync(long deviceId, ClaimsPrincipal user, JanusDbContext db, TimeProvider timeProvider, CancellationToken cancellationToken) =>
        await CloseAsync(db, deviceId, JanusClaims.GetAccountId(user)!.Value, SessionEndReasons.DeviceRemoved, timeProvider, cancellationToken)
            ? Results.NoContent()
            : Results.NotFound(new { error = "device_not_found", message = "This device is not connected to your account." });

    // Le compte est toujours dans la condition : la session d'une autre personne répond comme une session absente.
    private static async Task<bool> CloseAsync(JanusDbContext db, long sessionId, long accountId, string reason, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        return await db.AccountSessions.Where(s => s.Id == sessionId && s.AccountId == accountId && s.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, now).SetProperty(x => x.EndReason, reason), cancellationToken) == 1;
    }

    private static async Task<MobileSessionView> DescribeAsync(JanusDbContext db, HttpContext http, Account account, string client, DateTimeOffset expiresAt, CancellationToken cancellationToken)
    {
        var view = await SessionEndpoints.DescribeAsync(db, http, account, "", expiresAt, cancellationToken);
        return new MobileSessionView(view.Login, view.DisplayName, client, view.OrganizationName, view.PendingStep, expiresAt);
    }

    private static IResult WrongApplication() =>
        Results.Json(new { error = "wrong_application", message = "This account does not use this application." }, statusCode: StatusCodes.Status403Forbidden);

    private static IResult RefuseProof(HttpContext http, string reason)
    {
        JanusMetrics.SecurityAuthFailuresTotal.Add(1,
            new KeyValuePair<string, object?>("endpoint", SecurityPathHelper.NormalizeEndpoint(http.Request.Path)),
            new KeyValuePair<string, object?>("reason", reason));
        return Results.Json(new { error = reason, message = "The proof of this device is missing, wrong or already used. Check its clock with the Date header of this response." },
            statusCode: StatusCodes.Status401Unauthorized);
    }
}
