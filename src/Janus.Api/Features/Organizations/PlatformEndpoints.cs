using System.Security.Claims;
using Janus.Api.Configuration;
using Janus.Api.Features.Network;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Security;
using Janus.Domain.Accounts;
using Janus.Domain.Organizations;
using Janus.Domain.Subscriptions;
using Janus.Domain.Terminals;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.Organizations;

/// <summary>
/// Vue de l'administrateur de la plateforme : les organisations, les clés que portent les cartes et les logiciels des équipements.
/// Des comptages seulement : ni carte, ni nom, ni montant.
/// </summary>
public static class PlatformEndpoints
{
    /// <summary>Jours de passages lus pour les clés et l'activité.</summary>
    public const int ActivityDays = 7;

    /// <summary>Enregistre les routes.</summary>
    public static IEndpointRouteBuilder MapPlatformEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/platform/overview", OverviewAsync).RequireAuthorization(AccountPermissions.OrganizationsManage).RequireRateLimiting(JanusRateLimitPolicies.Admin);
        endpoints.MapPost("/api/organizations/{organizationCode}/status", ChangeStatusAsync).RequireAuthorization(AccountPermissions.OrganizationsManage).RequireRateLimiting(JanusRateLimitPolicies.Admin);
        return endpoints;
    }

    private static async Task<IResult> OverviewAsync(JanusDbContext db, TimeProvider timeProvider, ServiceDayClock clock, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var today = clock.ServiceDayOf(now);
        var since = today.AddDays(1 - ActivityDays);

        var organizations = await db.Organizations.AsNoTracking().OrderBy(o => o.Code)
            .Select(o => new
            {
                o.Id, o.Code, o.Name, o.Status, o.CreatedAt,
                Cards = db.Cards.Count(c => c.OrganizationId == o.Id),
                Terminals = db.Terminals.Count(t => t.OrganizationId == o.Id && t.Status == TerminalStatus.Active && t.EquipmentType != EquipmentTypes.Counter),
                Counters = db.Terminals.Count(t => t.OrganizationId == o.Id && t.Status == TerminalStatus.Active && t.EquipmentType == EquipmentTypes.Counter),
                Accounts = db.Accounts.Count(a => a.OrganizationId == o.Id && a.Status == AccountStatus.Active),
                PassagesToday = db.EdgePassages.Count(p => p.OrganizationId == o.Id && p.ServiceDay == today),
                SalesToday = db.Sales.Count(s => s.OrganizationId == o.Id && s.ServiceDay == today),
                LastChange = db.OrganizationStatusChanges.Where(c => c.OrganizationId == o.Id).OrderByDescending(c => c.Id).Select(c => new PlatformStatusChange(c.CreatedAt, c.CreatedBy, c.Reason)).FirstOrDefault()
            }).ToListAsync(cancellationToken);

        var passageKeys = await db.EdgePassages.AsNoTracking().Where(p => p.ServiceDay >= since && p.KeyVersion != null)
            .GroupBy(p => p.KeyVersion!.Value).Select(g => new { Version = g.Key, Count = g.Count(), Last = g.Max(p => p.ReceivedAt) }).ToListAsync(cancellationToken);
        var saleKeys = await db.Sales.AsNoTracking().Where(s => s.KeyVersion != null)
            .GroupBy(s => s.KeyVersion!.Value).Select(g => new { Version = g.Key, First = g.Min(s => s.SoldAt), Last = g.Max(s => s.ReceivedAt), Cards = g.Select(s => s.CardUid).Distinct().Count() }).ToListAsync(cancellationToken);
        var keys = passageKeys.Select(k => k.Version).Union(saleKeys.Select(k => k.Version)).Order().Select(version =>
        {
            var passages = passageKeys.Find(k => k.Version == version);
            var sales = saleKeys.Find(k => k.Version == version);
            return new PlatformKeyVersion(version, sales?.Cards ?? 0, passages?.Count ?? 0, sales?.First, passages?.Last > (sales?.Last ?? DateTimeOffset.MinValue) ? passages!.Last : sales?.Last);
        }).ToList();

        // Un équipement compte pour la version de son dernier envoi. La liste reste courte : une ligne par équipement en service.
        var equipment = db.Terminals.AsNoTracking().Where(t => t.Status == TerminalStatus.Active);
        var terminals = await equipment.Where(t => t.EquipmentType != EquipmentTypes.Counter)
            .Select(t => new { t.EquipmentType, Last = db.EdgeBatches.Where(b => b.TerminalId == t.Code).OrderByDescending(b => b.Id).Select(b => new { b.SoftwareVersion, b.ReceivedAt }).FirstOrDefault() })
            .ToListAsync(cancellationToken);
        var counters = await equipment.Where(t => t.EquipmentType == EquipmentTypes.Counter)
            .Select(t => new { t.EquipmentType, Last = db.SaleBatches.Where(b => b.CounterId == t.Id).OrderByDescending(b => b.Id).Select(b => new { b.SoftwareVersion, b.ReceivedAt }).FirstOrDefault() })
            .ToListAsync(cancellationToken);
        var software = terminals.Concat(counters)
            .GroupBy(e => (e.EquipmentType, e.Last?.SoftwareVersion))
            .Select(g => new PlatformSoftware(g.Key.EquipmentType, g.Key.SoftwareVersion, g.Count(), g.Max(e => e.Last?.ReceivedAt)))
            .OrderBy(s => s.EquipmentType, StringComparer.Ordinal).ThenByDescending(s => s.Equipment).ToList();

        return Results.Ok(new PlatformOverview(now, today,
            [.. organizations.Select(o => new PlatformOrganization(o.Code, o.Name, o.Status.ToString(), o.CreatedAt, o.Cards, o.Terminals, o.Counters, o.Accounts, o.PassagesToday, o.SalesToday, o.LastChange))],
            keys, software));
    }

    private static async Task<IResult> ChangeStatusAsync(
        string organizationCode, OrganizationStatusRequest? request, ClaimsPrincipal user, JanusDbContext db, IConfiguration configuration, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        var code = OrganizationCodes.Normalize(organizationCode);
        if (!OrganizationCodes.IsValidOrganizationCode(code))
            return Results.BadRequest(new { error = "invalid_organization_code", message = "Invalid organization code." });
        OrganizationStatus? wanted = request?.Status switch { nameof(OrganizationStatus.Active) => OrganizationStatus.Active, nameof(OrganizationStatus.Suspended) => OrganizationStatus.Suspended, _ => null };
        if (wanted is not { } status)
            return Results.BadRequest(new { error = "invalid_status", message = "status must be Active or Suspended." });
        if (ReferentialTransaction.NormalizeReason(request!.Reason) is not { } reason)
            return ReferentialTransaction.InvalidReason();

        var lockTimeoutMs = ConfigurationReader.GetClampedInt(configuration, "Database:LockTimeoutMs", "DATABASE_LOCK_TIMEOUT_MS", 5000, 50, 60000);
        var statementTimeoutMs = ConfigurationReader.GetClampedInt(configuration, "Database:StatementTimeoutMs", "DATABASE_STATEMENT_TIMEOUT_MS", 10000, 100, 120000);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            await PostgresTransactions.ApplyTimeoutsAsync(db, lockTimeoutMs, statementTimeoutMs);
            // Le verrou de ligne fait passer deux décisions l'une après l'autre : la seconde voit l'état laissé par la première.
            var organization = await db.Organizations.FromSqlInterpolated($"SELECT * FROM \"Organizations\" WHERE \"Code\" = {code} FOR NO KEY UPDATE").SingleOrDefaultAsync(cancellationToken);
            if (organization is null)
                return Results.NotFound(new { error = "organization_not_found" });
            if (organization.Status == status)
                return Results.Conflict(new { error = "organization_status_unchanged", message = $"The organization is already {status}." });

            var now = timeProvider.GetUtcNow();
            var change = new OrganizationStatusChange
            {
                OrganizationId = organization.Id, PreviousStatus = organization.Status, NewStatus = status, Reason = reason, CreatedBy = ReferentialTransaction.ActorOf(user), CreatedAt = now
            };
            db.OrganizationStatusChanges.Add(change);
            organization.Status = status;
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(CancellationToken.None);
            return Results.Ok(new OrganizationDto(organization.Code, organization.Name, organization.Status.ToString(), organization.CreatedAt));
        }
        catch (Exception ex) when (PostgresErrors.TryGetSqlState(ex) is PostgresErrors.LockNotAvailable or PostgresErrors.QueryCanceled)
        {
            return Results.Json(new { error = "database_busy", message = "The organization is temporarily locked. Please retry." }, statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    }
}
