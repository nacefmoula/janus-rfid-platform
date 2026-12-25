using Janus.Api.Configuration;
using Janus.Api.Features.Accounts;
using Janus.Api.Features.Travellers;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Security;
using Janus.Domain.Accounts;
using Janus.Domain.Holders;
using Janus.Domain.OnlineSales;
using Janus.Domain.Organizations;
using Janus.Domain.Subscriptions;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.OnlineSales;

/// <summary>Vente en ligne vue par le public : ce qui se vend, et l'inscription d'un voyageur.</summary>
public static class SignUpEndpoints
{
    /// <summary>Acteur des fiches créées par leur propriétaire : un agent les distingue de celles du guichet.</summary>
    public const string Actor = "ONLINE";

    /// <summary>Enregistre les routes.</summary>
    public static IEndpointRouteBuilder MapSignUpEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/online/catalog", CatalogAsync).AllowAnonymous();
        endpoints.MapPost("/api/online/accounts", SignUpAsync).AllowAnonymous().RequireRateLimiting(JanusRateLimitPolicies.SignUp);
        return endpoints;
    }

    /// <summary>Société qui vend en ligne ; null si la vente est fermée ou la société suspendue.</summary>
    internal static async Task<Organization?> SellerAsync(JanusDbContext db, OnlineSalesSettings settings, CancellationToken cancellationToken) =>
        settings.OrganizationCode is { } code
            ? await db.Organizations.AsNoTracking().SingleOrDefaultAsync(o => o.Code == code && o.Status == OrganizationStatus.Active, cancellationToken)
            : null;

    internal static IResult Closed() => Results.NotFound(new { error = "online_sales_closed", message = "Subscriptions are not sold online here." });

    private static async Task<IResult> CatalogAsync(JanusDbContext db, OnlineSalesSettings settings, TimeProvider timeProvider, ServiceDayClock clock, CancellationToken cancellationToken)
    {
        if (await SellerAsync(db, settings, cancellationToken) is not { } organization)
            return Closed();
        var today = clock.ServiceDayOf(timeProvider.GetUtcNow());
        return await OnlineCatalog.ReadAsync(db, organization.Id, today, cancellationToken) is { } catalog
            ? Results.Ok(new { organizationName = organization.Name, simulatedPayment = settings.PaymentProvider == PaymentProviders.Simulated, catalog = await catalog.PresentAsync(db, organization.Id, today, cancellationToken) })
            : Closed();
    }

    private static async Task<IResult> SignUpAsync(
        SignUpRequest? request, HttpContext http, JanusDbContext db, IConfiguration configuration, OnlineSalesSettings settings, PasswordVerifier passwords,
        TimeProvider timeProvider, ServiceDayClock clock, CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (await SellerAsync(db, settings, cancellationToken) is not { } organization)
            return Closed();
        if (request is null || request.RequestId == Guid.Empty)
            return Results.BadRequest(new { error = "invalid_request_id", message = "A client-generated requestId (UUID) is required." });
        var now = timeProvider.GetUtcNow();
        var (identity, refusal) = HolderIdentityRules.Validate(request.LastName, request.FirstName, request.BirthDate, clock.ServiceDayOf(now));
        if (identity is null)
            return Results.BadRequest(new { error = refusal!.Code, message = refusal.Message });
        // L'identifiant n'existe pas encore : le mot de passe est comparé au nom, qu'il ne doit pas être non plus.
        if (PasswordRules.Validate(request.Password, $"{identity.FirstName}{identity.LastName}".ToLowerInvariant()) is { } weak)
            return Results.BadRequest(new { error = weak, message = $"The password must be {PasswordRules.MinLength} to {PasswordRules.MaxLength} characters, not common and not repetitive." });
        if (await passwords.CreateAsync(request.Password!, cancellationToken) is not { } hash)
            return AccountTransaction.Busy();

        return await OnlineTransaction.RunAsync(db, configuration, async () =>
        {
            // Réponse perdue en route : la même demande rend le même identifiant à qui donne le même mot de passe, et à personne d'autre.
            var known = await db.Holders.AsNoTracking().Where(h => h.OrganizationId == organization.Id && h.RequestId == request.RequestId)
                .Select(h => new { Account = db.Accounts.FirstOrDefault(a => a.HolderId == h.Id) }).SingleOrDefaultAsync(cancellationToken);
            if (known is not null)
                return known.Account is { CreatedBy: Actor, PasswordHash: { } stored } first && await passwords.VerifyAsync(request.Password!, stored, cancellationToken) == true
                    ? Results.Ok(new { login = first.Login })
                    : Results.Conflict(new { error = "already_registered", message = "This registration was already received." });
            var holder = new Holder
            {
                OrganizationId = organization.Id, RequestId = request.RequestId, LastName = identity.LastName, FirstName = identity.FirstName, BirthDate = identity.BirthDate,
                IdentityRevision = 1, CreatedBy = Actor, CreatedAt = now
            };
            db.Holders.Add(holder);
            await db.SaveChangesAsync(cancellationToken);
            db.HolderAuditLogs.Add(new HolderAuditLog { OrganizationId = organization.Id, HolderId = holder.Id, Action = HolderAuditActions.Created, CreatedBy = Actor, CreatedAt = now });
            var account = new Account
            {
                OrganizationId = organization.Id, HolderId = holder.Id, Login = TravellerAccessEndpoints.LoginOf(holder.Id), Role = AccountRoles.Traveller, Status = AccountStatus.Active,
                PasswordHash = hash, PasswordChangedAt = now, MustChangePassword = false, CreatedAt = now, CreatedBy = Actor
            };
            db.Accounts.Add(account);
            await db.SaveChangesAsync(cancellationToken);
            new AccountTransaction(db, configuration).Audit(account, AccountAuditActions.Created, Actor, now);
            await db.SaveChangesAsync(cancellationToken);
            return Results.Json(new { login = account.Login }, statusCode: StatusCodes.Status201Created);
        }, cancellationToken);
    }
}
