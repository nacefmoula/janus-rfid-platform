using System.Security.Claims;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Security;
using Janus.Domain.Accounts;
using Janus.Domain.Network;
using Janus.Domain.Subscriptions;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.Network;

/// <summary>
/// Référentiel du réseau d'une organisation (lot 7.1a, ADR-010 §2.2) : lignes et sections, en versions datées.
/// Administrateur uniquement. Une version n'est jamais modifiée : une correction est une nouvelle version, qui prend
/// effet au plus tôt à la journée de service suivante. Les bornes ne lisent pas encore ce référentiel (paquet signé, lot 7.4).
/// </summary>
public static class NetworkEndpoints
{
    /// <summary>Enregistre les routes de la fonctionnalité.</summary>
    public static IEndpointRouteBuilder MapNetworkEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/organizations/{organizationCode}/lines", CreateLineAsync)
            .RequireAuthorization(AccountPermissions.ReferentialManage)
            .RequireRateLimiting(JanusRateLimitPolicies.Admin);

        endpoints.MapGet("/api/organizations/{organizationCode}/lines", ListLinesAsync)
            .RequireAuthorization(AccountPermissions.ReferentialRead)
            .RequireRateLimiting(JanusRateLimitPolicies.Admin);

        endpoints.MapGet("/api/organizations/{organizationCode}/lines/{lineCode}/versions", ListVersionsAsync)
            .RequireAuthorization(AccountPermissions.ReferentialRead)
            .RequireRateLimiting(JanusRateLimitPolicies.Admin);

        endpoints.MapPost("/api/organizations/{organizationCode}/lines/{lineCode}/versions", PublishVersionAsync)
            .RequireAuthorization(AccountPermissions.ReferentialManage)
            .RequireRateLimiting(JanusRateLimitPolicies.Admin);

        return endpoints;
    }

    private static async Task<IResult> CreateLineAsync(
        string organizationCode,
        LineCreateRequest request,
        ClaimsPrincipal user,
        JanusDbContext db,
        IConfiguration configuration,
        TimeProvider timeProvider,
        ServiceDayClock clock,
        CancellationToken cancellationToken)
    {
        var code = NetworkCodes.Normalize(request.Code);
        if (!NetworkCodes.IsValid(code))
            return Results.BadRequest(new { error = "invalid_line_code", message = "Line code must be 1 to 16 characters: A-Z, 0-9 and '-', starting with a letter or digit." });
        var reason = ReferentialTransaction.NormalizeReason(request.Reason);
        if (reason is null)
            return ReferentialTransaction.InvalidReason();

        var now = timeProvider.GetUtcNow();
        var (version, refusal) = LineVersionRules.Validate(request.Name, LineStatuses.Active, request.EffectiveFrom, Drafts(request.Sections), clock.ServiceDayOf(now),
            request.Mode, request.Color);
        if (refusal is not null)
            return ReferentialTransaction.Refused(refusal);
        var actor = ReferentialTransaction.ActorOf(user);

        return await ReferentialTransaction.RunAsync(db, configuration, organizationCode, async organization =>
        {
            if (await db.NetworkLines.AnyAsync(l => l.OrganizationId == organization.Id && l.Code == code, cancellationToken))
                return LineCodeTaken();

            var line = new NetworkLine { OrganizationId = organization.Id, Code = code!, CreatedBy = actor, CreatedAt = now };
            db.NetworkLines.Add(line);
            await db.SaveChangesAsync(cancellationToken);

            var saved = AddVersion(db, organization.Id, line.Id, null, version!, reason, actor, now);
            await db.SaveChangesAsync(cancellationToken);
            return Results.Created($"/api/organizations/{organization.Code}/lines/{line.Code}/versions",
                ToDto(line.Code, organization.Code, saved));
        }, cancellationToken, uniqueViolation: constraint => constraint == "IX_NetworkLines_OrganizationId_Code" ? LineCodeTaken() : null);
    }

    private static async Task<IResult> PublishVersionAsync(
        string organizationCode,
        string lineCode,
        LineVersionRequest request,
        ClaimsPrincipal user,
        JanusDbContext db,
        IConfiguration configuration,
        TimeProvider timeProvider,
        ServiceDayClock clock,
        CancellationToken cancellationToken)
    {
        var code = NetworkCodes.Normalize(lineCode);
        if (!NetworkCodes.IsValid(code))
            return Results.BadRequest(new { error = "invalid_line_code", message = "Invalid line code." });
        if (request.BaseVersion is not { } baseVersion || baseVersion < 1)
            return Results.BadRequest(new { error = "invalid_base_version", message = "baseVersion (the latest version known to the client, from 1) is required." });
        var reason = ReferentialTransaction.NormalizeReason(request.Reason);
        if (reason is null)
            return ReferentialTransaction.InvalidReason();

        var now = timeProvider.GetUtcNow();
        var (version, refusal) = LineVersionRules.Validate(request.Name, request.Status, request.EffectiveFrom, Drafts(request.Sections), clock.ServiceDayOf(now),
            request.Mode, request.Color);
        if (refusal is not null)
            return ReferentialTransaction.Refused(refusal);
        var actor = ReferentialTransaction.ActorOf(user);

        return await ReferentialTransaction.RunAsync(db, configuration, organizationCode, async organization =>
        {
            var line = await db.NetworkLines.AsNoTracking().SingleOrDefaultAsync(l => l.OrganizationId == organization.Id && l.Code == code, cancellationToken);
            if (line is null)
                return Results.NotFound(new { error = "line_not_found" });

            var latest = await db.NetworkLineVersions.AsNoTracking().Where(v => v.LineId == line.Id)
                .OrderByDescending(v => v.Version).FirstAsync(cancellationToken);
            if (latest.Version != baseVersion)
                return StaleVersion(latest.Version);

            var saved = AddVersion(db, organization.Id, line.Id, latest, version!, reason, actor, now);
            await db.SaveChangesAsync(cancellationToken);
            return Results.Created($"/api/organizations/{organization.Code}/lines/{line.Code}/versions",
                ToDto(line.Code, organization.Code, saved));
        }, cancellationToken, uniqueViolation: constraint => constraint == "IX_NetworkLineVersions_LineId_Version" ? StaleVersion(null) : null);
    }

    private static async Task<IResult> ListLinesAsync(
        string organizationCode,
        string? day,
        JanusDbContext db,
        TimeProvider timeProvider,
        ServiceDayClock clock,
        CancellationToken cancellationToken)
    {
        DateOnly serviceDay;
        if (day is null)
            serviceDay = clock.ServiceDayOf(timeProvider.GetUtcNow());
        else if (!ReferentialTransaction.TryParseDay(day, out serviceDay))
            return Results.BadRequest(new { error = "invalid_day", message = "day must be a service day yyyy-MM-dd." });

        var (organization, error) = await ReferentialTransaction.FindOrganizationAsync(db, organizationCode, cancellationToken);
        if (organization is null)
            return error!;

        var lines = await db.NetworkLines.AsNoTracking()
            .Where(l => l.OrganizationId == organization.Id)
            .ToDictionaryAsync(l => l.Id, l => l.Code, cancellationToken);
        var candidates = await db.NetworkLineVersions.AsNoTracking()
            .Where(v => v.OrganizationId == organization.Id && v.EffectiveFrom <= serviceDay)
            .ToListAsync(cancellationToken);
        var inEffectIds = candidates
            .GroupBy(v => v.LineId)
            .Select(g => LineVersionRules.InEffect(g, serviceDay)!.Id)
            .ToList();
        var versions = await db.NetworkLineVersions.AsNoTracking()
            .Include(v => v.Sections)
            .Where(v => inEffectIds.Contains(v.Id))
            .ToListAsync(cancellationToken);

        var dtos = versions
            .Select(v => ToDto(lines[v.LineId], organization.Code, v))
            .OrderBy(d => d.LineCode, StringComparer.Ordinal)
            .ToList();
        return Results.Ok(new LinesInEffectDto(organization.Code, serviceDay, dtos));
    }

    private static async Task<IResult> ListVersionsAsync(string organizationCode, string lineCode, JanusDbContext db, CancellationToken cancellationToken)
    {
        var code = NetworkCodes.Normalize(lineCode);
        if (!NetworkCodes.IsValid(code))
            return Results.BadRequest(new { error = "invalid_line_code", message = "Invalid line code." });
        var (organization, error) = await ReferentialTransaction.FindOrganizationAsync(db, organizationCode, cancellationToken);
        if (organization is null)
            return error!;

        var line = await db.NetworkLines.AsNoTracking().SingleOrDefaultAsync(l => l.OrganizationId == organization.Id && l.Code == code, cancellationToken);
        if (line is null)
            return Results.NotFound(new { error = "line_not_found" });

        var versions = await db.NetworkLineVersions.AsNoTracking()
            .Include(v => v.Sections)
            .Where(v => v.LineId == line.Id)
            .OrderBy(v => v.Version)
            .ToListAsync(cancellationToken);
        return Results.Ok(versions.Select(v => ToDto(line.Code, organization.Code, v)).ToList());
    }

    private static NetworkLineVersion AddVersion(JanusDbContext db, int organizationId, int lineId, NetworkLineVersion? previous, ValidLineVersion valid, string reason, string actor, DateTimeOffset now)
    {
        var version = new NetworkLineVersion
        {
            OrganizationId = organizationId,
            LineId = lineId,
            Version = (previous?.Version ?? 0) + 1,
            EffectiveFrom = valid.EffectiveFrom,
            Status = valid.Status,
            Name = valid.Name,
            Mode = valid.Mode ?? previous?.Mode ?? TransportModes.Bus,
            Color = valid.Color ?? previous?.Color ?? LineColors.Default,
            Reason = reason,
            CreatedBy = actor,
            CreatedAt = now
        };
        var position = 0;
        foreach (var (sectionCode, sectionName) in valid.Sections)
            version.Sections.Add(new NetworkSection { OrganizationId = organizationId, Position = ++position, Code = sectionCode, Name = sectionName });
        db.NetworkLineVersions.Add(version);
        return version;
    }

    private static List<SectionDraft>? Drafts(IReadOnlyList<SectionRequest>? sections) =>
        sections?.Select(s => new SectionDraft(s?.Code, s?.Name)).ToList();

    private static LineVersionDto ToDto(string lineCode, string organizationCode, NetworkLineVersion v)
    {
        var sections = v.Sections.OrderBy(s => s.Position).Select(s => new SectionDto(s.Position, s.Code, s.Name)).ToList();
        return new LineVersionDto(lineCode, organizationCode, v.Version, v.EffectiveFrom, v.Status, v.Name, v.Mode, v.Color,
            LineVersionRules.DefaultSection(v)?.Code, sections, v.Reason, v.CreatedBy, v.CreatedAt);
    }

    private static IResult LineCodeTaken() =>
        Results.Conflict(new { error = "line_code_taken", message = "A line with this code already exists in the organization; line codes are never reused." });

    private static IResult StaleVersion(int? currentVersion) =>
        Results.Conflict(new { error = LineVersionRules.StaleVersion, message = "Another version of this line was published since baseVersion: read the line again.", currentVersion });
}
