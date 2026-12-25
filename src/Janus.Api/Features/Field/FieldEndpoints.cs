using System.Security.Claims;
using Janus.Api.Features.Network;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Security;
using Janus.Domain;
using Janus.Domain.Accounts;
using Janus.Domain.Field;
using Janus.Domain.Passes;
using Janus.Domain.Organizations;
using Janus.Domain.Subscriptions;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.Field;

/// <summary>Terrain vu par le responsable : signalements reçus, activité du jour et messages aux contrôleurs.</summary>
public static class FieldEndpoints
{
    /// <summary>Taille de page maximale.</summary>
    public const int MaxLimit = 100;
    private const int DefaultLimit = 50;

    /// <summary>Enregistre les routes.</summary>
    public static IEndpointRouteBuilder MapFieldEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/organizations/{organizationCode}/field").RequireAuthorization(AccountPermissions.FieldManage).RequireRateLimiting(JanusRateLimitPolicies.Admin);
        group.MapGet("/reports", ReportsAsync);
        group.MapGet("/activity", ActivityAsync);
        group.MapGet("/messages", MessagesAsync);
        group.MapPost("/messages", SendAsync);
        return endpoints;
    }

    private static async Task<IResult> ReportsAsync(string organizationCode, int? limit, long? afterId, JanusDbContext db, CancellationToken cancellationToken)
    {
        var size = limit ?? DefaultLimit;
        if (size is < 1 or > MaxLimit)
            return Results.BadRequest(new { error = "invalid_limit", message = $"limit must be between 1 and {MaxLimit}." });
        var (organization, error) = await ReferentialTransaction.FindOrganizationAsync(db, organizationCode, cancellationToken);
        if (organization is null)
            return error!;
        var items = await db.FieldReports.AsNoTracking()
            .Where(r => r.OrganizationId == organization.Id && (afterId == null || r.Id < afterId))
            .OrderByDescending(r => r.Id).Take(size + 1)
            .Select(r => new FieldReportView(r.Id, r.Category, r.Kind, r.LineCode, r.SectionCode, r.Note, r.ReportedAt, r.ReceivedAt, r.CreatedBy,
                r.PassCheckId != null
                    ? db.PassChecks.Where(c => c.Id == r.PassCheckId).Select(c => new ReportedCheckView("", c.CheckedAt, c.ReceivedAt, c.Reason == PassReasons.Valid, c.Reason, null, false, c.PassId ?? 0)).SingleOrDefault()
                    : db.InspectionChecks.Where(c => c.Id == r.CheckId).Select(c => new ReportedCheckView(
                    c.CardUid.Substring(c.CardUid.Length > 4 ? c.CardUid.Length - 4 : 0), c.CheckedAt, c.ReceivedAt, c.Accepted, c.Reason, c.Source,
                    db.InspectionChecks.Any(o => o.OrganizationId == c.OrganizationId && o.ServiceDay == c.ServiceDay && o.CardUid == c.CardUid && o.Accepted != c.Accepted), null))
                    .SingleOrDefault()))
            .ToListAsync(cancellationToken);
        var hasMore = items.Count > size;
        if (hasMore)
            items.RemoveAt(items.Count - 1);
        return Results.Ok(new { items, limit = size, nextAfterId = hasMore ? items[^1].Id : (long?)null });
    }

    private static async Task<IResult> ActivityAsync(string organizationCode, JanusDbContext db, TimeProvider timeProvider, ServiceDayClock clock, CancellationToken cancellationToken)
    {
        var (organization, error) = await ReferentialTransaction.FindOrganizationAsync(db, organizationCode, cancellationToken);
        if (organization is null)
            return error!;
        var today = clock.ServiceDayOf(timeProvider.GetUtcNow());
        var inspectors = await db.Accounts.AsNoTracking()
            .Where(a => a.OrganizationId == organization.Id && a.Role == AccountRoles.Inspector)
            .OrderBy(a => a.Login)
            .Select(a => new FieldActivityLine(a.Login, a.DisplayName,
                db.InspectionChecks.Count(c => c.AccountId == a.Id && c.ServiceDay == today) + db.PassChecks.Count(c => c.AccountId == a.Id && c.ServiceDay == today),
                db.InspectionChecks.Count(c => c.AccountId == a.Id && c.ServiceDay == today && c.Accepted)
                    + db.PassChecks.Count(c => c.AccountId == a.Id && c.ServiceDay == today && c.Reason == PassReasons.Valid),
                db.FieldReports.Count(r => r.AccountId == a.Id && r.ServiceDay == today)))
            .ToListAsync(cancellationToken);
        return Results.Ok(new FieldActivityResponse(today, inspectors));
    }

    private static async Task<IResult> MessagesAsync(string organizationCode, JanusDbContext db, CancellationToken cancellationToken)
    {
        var (organization, error) = await ReferentialTransaction.FindOrganizationAsync(db, organizationCode, cancellationToken);
        if (organization is null)
            return error!;
        return Results.Ok(await Views(db, db.FieldMessages.AsNoTracking().Where(m => m.OrganizationId == organization.Id)
            .OrderByDescending(m => m.Id).Take(DefaultLimit)).ToListAsync(cancellationToken));
    }

    /// <summary>Messages avec le nom de leur auteur : une personne, pas un identifiant.</summary>
    internal static IQueryable<FieldMessageView> Views(JanusDbContext db, IQueryable<FieldMessage> messages) =>
        messages.Select(m => new FieldMessageView(m.Id, m.Text, m.CreatedBy,
            db.Accounts.Where(a => a.Login == m.CreatedBy).Select(a => a.DisplayName).FirstOrDefault(), m.CreatedAt));

    private static async Task<IResult> SendAsync(
        string organizationCode, FieldMessageRequest? request, ClaimsPrincipal user, JanusDbContext db, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        if (!ShortText.TryRead(request?.Text, FieldMessage.TextMaxLength, out var text) || text is null)
            return Results.BadRequest(new { error = "invalid_text", message = $"text must be 1 to {FieldMessage.TextMaxLength} characters." });
        var (organization, error) = await ReferentialTransaction.FindOrganizationAsync(db, organizationCode, cancellationToken);
        if (organization is null)
            return error!;
        if (organization.Status == OrganizationStatus.Suspended)
            return Results.Conflict(new { error = "organization_suspended", message = "A suspended organization sends no message." });
        var message = new FieldMessage { OrganizationId = organization.Id, Text = text, CreatedBy = ReferentialTransaction.ActorOf(user), CreatedAt = timeProvider.GetUtcNow() };
        db.FieldMessages.Add(message);
        await db.SaveChangesAsync(cancellationToken);
        return Results.Json(await Views(db, db.FieldMessages.AsNoTracking().Where(m => m.Id == message.Id)).SingleAsync(cancellationToken), statusCode: StatusCodes.Status201Created);
    }
}
