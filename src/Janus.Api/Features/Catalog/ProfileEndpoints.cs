using System.Security.Claims;
using Janus.Api.Features.Network;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Security;
using Janus.Domain.Accounts;
using Janus.Domain.Catalog;
using Janus.Domain.Network;
using Janus.Domain.Subscriptions;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.Catalog;

/// <summary>
/// Profils d'une organisation (lot 7.1b, ADR-010 §2.5) : code et nature immuables, nom, statut et fin d'année en versions
/// datées (au plus tôt le lendemain). Administrateur uniquement.
/// </summary>
public static class ProfileEndpoints
{
    /// <summary>Enregistre les routes de la fonctionnalité.</summary>
    public static IEndpointRouteBuilder MapProfileEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/organizations/{organizationCode}/profiles", CreateAsync)
            .RequireAuthorization(AccountPermissions.ReferentialManage)
            .RequireRateLimiting(JanusRateLimitPolicies.Admin);

        endpoints.MapGet("/api/organizations/{organizationCode}/profiles", ListAsync)
            .RequireAuthorization(AccountPermissions.ReferentialRead)
            .RequireRateLimiting(JanusRateLimitPolicies.Admin);

        endpoints.MapGet("/api/organizations/{organizationCode}/profiles/{profileCode}/versions", ListVersionsAsync)
            .RequireAuthorization(AccountPermissions.ReferentialRead)
            .RequireRateLimiting(JanusRateLimitPolicies.Admin);

        endpoints.MapPost("/api/organizations/{organizationCode}/profiles/{profileCode}/versions", PublishVersionAsync)
            .RequireAuthorization(AccountPermissions.ReferentialManage)
            .RequireRateLimiting(JanusRateLimitPolicies.Admin);

        return endpoints;
    }

    private static async Task<IResult> CreateAsync(
        string organizationCode,
        ProfileCreateRequest request,
        ClaimsPrincipal user,
        JanusDbContext db,
        IConfiguration configuration,
        TimeProvider timeProvider,
        ServiceDayClock clock,
        CancellationToken cancellationToken)
    {
        var code = NetworkCodes.Normalize(request.Code);
        if (!NetworkCodes.IsValid(code))
            return Results.BadRequest(new { error = "invalid_profile_code", message = "Profile code must be 1 to 16 characters: A-Z, 0-9 and '-', starting with a letter or digit." });
        var nature = ProfileNatures.Normalize(request.Nature);
        if (nature is null)
            return Results.BadRequest(new { error = "invalid_nature", message = "nature must be CIVIL, SCHOOL, UNIVERSITY or FREE." });
        var reason = ReferentialTransaction.NormalizeReason(request.Reason);
        if (reason is null)
            return ReferentialTransaction.InvalidReason();

        var now = timeProvider.GetUtcNow();
        var (version, refusal) = ProfileRules.Validate(nature, request.Name, ProfileStatuses.Active, request.EndOfYear, request.EffectiveFrom, clock.ServiceDayOf(now));
        if (refusal is not null)
            return ReferentialTransaction.Refused(refusal);
        var actor = ReferentialTransaction.ActorOf(user);

        return await ReferentialTransaction.RunAsync(db, configuration, organizationCode, async organization =>
        {
            if (await db.Profiles.AnyAsync(p => p.OrganizationId == organization.Id && p.Code == code, cancellationToken))
                return CodeTaken();

            var profile = new Profile { OrganizationId = organization.Id, Code = code!, Nature = nature, CreatedBy = actor, CreatedAt = now };
            db.Profiles.Add(profile);
            await db.SaveChangesAsync(cancellationToken);

            var saved = AddVersion(db, profile, 1, version!, reason, actor, now);
            await db.SaveChangesAsync(cancellationToken);
            return Results.Created($"/api/organizations/{organization.Code}/profiles/{profile.Code}/versions", ToDto(profile, organization.Code, saved));
        }, cancellationToken, uniqueViolation: constraint => constraint == "IX_Profiles_OrganizationId_Code" ? CodeTaken() : null);
    }

    private static async Task<IResult> PublishVersionAsync(
        string organizationCode,
        string profileCode,
        ProfileVersionRequest request,
        ClaimsPrincipal user,
        JanusDbContext db,
        IConfiguration configuration,
        TimeProvider timeProvider,
        ServiceDayClock clock,
        CancellationToken cancellationToken)
    {
        var code = NetworkCodes.Normalize(profileCode);
        if (!NetworkCodes.IsValid(code))
            return Results.BadRequest(new { error = "invalid_profile_code", message = "Invalid profile code." });
        if (request.BaseVersion is not { } baseVersion || baseVersion < 1)
            return Results.BadRequest(new { error = "invalid_base_version", message = "baseVersion (the latest version known to the client, from 1) is required." });
        var reason = ReferentialTransaction.NormalizeReason(request.Reason);
        if (reason is null)
            return ReferentialTransaction.InvalidReason();
        var actor = ReferentialTransaction.ActorOf(user);
        var now = timeProvider.GetUtcNow();

        return await ReferentialTransaction.RunAsync(db, configuration, organizationCode, async organization =>
        {
            var profile = await db.Profiles.AsNoTracking().SingleOrDefaultAsync(p => p.OrganizationId == organization.Id && p.Code == code, cancellationToken);
            if (profile is null)
                return Results.NotFound(new { error = "profile_not_found" });

            var (version, refusal) = ProfileRules.Validate(profile.Nature, request.Name, request.Status, request.EndOfYear, request.EffectiveFrom, clock.ServiceDayOf(now));
            if (refusal is not null)
                return ReferentialTransaction.Refused(refusal);

            var latest = await db.ProfileVersions.Where(v => v.ProfileId == profile.Id).MaxAsync(v => v.Version, cancellationToken);
            if (latest != baseVersion)
                return StaleVersion(latest);

            var saved = AddVersion(db, profile, latest + 1, version!, reason, actor, now);
            await db.SaveChangesAsync(cancellationToken);
            return Results.Created($"/api/organizations/{organization.Code}/profiles/{profile.Code}/versions", ToDto(profile, organization.Code, saved));
        }, cancellationToken, uniqueViolation: constraint => constraint == "IX_ProfileVersions_ProfileId_Version" ? StaleVersion(null) : null);
    }

    private static async Task<IResult> ListAsync(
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

        var profiles = await db.Profiles.AsNoTracking().Where(p => p.OrganizationId == organization.Id).ToDictionaryAsync(p => p.Id, cancellationToken);
        var versions = await db.ProfileVersions.AsNoTracking()
            .Where(v => v.OrganizationId == organization.Id && v.EffectiveFrom <= serviceDay)
            .ToListAsync(cancellationToken);
        var dtos = versions
            .GroupBy(v => v.ProfileId)
            .Select(g => VersionSchedule.InEffect(g, serviceDay)!)
            .Select(v => ToDto(profiles[v.ProfileId], organization.Code, v))
            .OrderBy(d => d.ProfileCode, StringComparer.Ordinal)
            .ToList();
        return Results.Ok(new ProfilesInEffectDto(organization.Code, serviceDay, dtos));
    }

    private static async Task<IResult> ListVersionsAsync(string organizationCode, string profileCode, JanusDbContext db, CancellationToken cancellationToken)
    {
        var code = NetworkCodes.Normalize(profileCode);
        if (!NetworkCodes.IsValid(code))
            return Results.BadRequest(new { error = "invalid_profile_code", message = "Invalid profile code." });
        var (organization, error) = await ReferentialTransaction.FindOrganizationAsync(db, organizationCode, cancellationToken);
        if (organization is null)
            return error!;

        var profile = await db.Profiles.AsNoTracking().SingleOrDefaultAsync(p => p.OrganizationId == organization.Id && p.Code == code, cancellationToken);
        if (profile is null)
            return Results.NotFound(new { error = "profile_not_found" });
        var versions = await db.ProfileVersions.AsNoTracking().Where(v => v.ProfileId == profile.Id).OrderBy(v => v.Version).ToListAsync(cancellationToken);
        return Results.Ok(versions.Select(v => ToDto(profile, organization.Code, v)).ToList());
    }

    private static ProfileVersion AddVersion(JanusDbContext db, Profile profile, int number, ValidProfileVersion valid, string reason, string actor, DateTimeOffset now)
    {
        var version = new ProfileVersion
        {
            OrganizationId = profile.OrganizationId,
            ProfileId = profile.Id,
            Version = number,
            EffectiveFrom = valid.EffectiveFrom,
            Status = valid.Status,
            Name = valid.Name,
            EndOfYearMonth = valid.EndOfYear?.Month,
            EndOfYearDay = valid.EndOfYear?.Day,
            Reason = reason,
            CreatedBy = actor,
            CreatedAt = now
        };
        db.ProfileVersions.Add(version);
        return version;
    }

    private static ProfileVersionDto ToDto(Profile profile, string organizationCode, ProfileVersion v) =>
        new(profile.Code, organizationCode, profile.Nature, v.Version, v.EffectiveFrom, v.Status, v.Name,
            v.EndOfYearMonth is { } month && v.EndOfYearDay is { } day ? new EndOfYear(month, day).ToString() : null,
            v.Reason, v.CreatedBy, v.CreatedAt);

    private static IResult CodeTaken() =>
        Results.Conflict(new { error = "profile_code_taken", message = "A profile with this code already exists in the organization." });

    private static IResult StaleVersion(int? currentVersion) =>
        Results.Conflict(new { error = LineVersionRules.StaleVersion, message = "Another version of this profile was published since baseVersion: read the profile again.", currentVersion });
}
