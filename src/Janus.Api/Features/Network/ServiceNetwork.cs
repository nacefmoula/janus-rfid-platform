using Janus.Api.Infrastructure.Persistence;
using Janus.Domain.Network;
using Janus.Domain.Subscriptions;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.Network;

/// <summary>Arrêt d'une ligne. Le nom arabe est null s'il manque : l'application montre alors le nom français.</summary>
public sealed record ServiceStop(string Code, string Name, string? ArabicName = null);

/// <summary>Ligne en service, avec ses arrêts dans l'ordre.</summary>
public sealed record ServiceLine(string Code, string Name, string Mode, string Color, IReadOnlyList<ServiceStop> Stops);

/// <summary>Jour férié à venir.</summary>
public sealed record ServiceHoliday(DateOnly Day, string Name, string? ArabicName = null);

/// <summary>Le réseau du jour, tel qu'un voyageur ou un contrôleur le voit : aucun prix, aucun nom d'agent.</summary>
public sealed record ServiceNetworkResponse(DateOnly ServiceDay, IReadOnlyList<ServiceLine> Lines, ServiceHoliday? NextHoliday);

/// <summary>Lecture du réseau en service une journée donnée.</summary>
internal static class ServiceNetwork
{
    public static async Task<ServiceNetworkResponse> ReadAsync(JanusDbContext db, int organizationId, DateOnly today, CancellationToken cancellationToken)
    {
        var versions = await db.NetworkLineVersions.AsNoTracking().Include(v => v.Sections)
            .Where(v => v.OrganizationId == organizationId && v.EffectiveFrom <= today)
            .Join(db.NetworkLines, v => v.LineId, l => l.Id, (v, l) => new { l.Code, Version = v })
            .ToListAsync(cancellationToken);
        var arabic = await ArabicNameEndpoints.ReadAsync(db, organizationId, cancellationToken);
        var lines = versions.GroupBy(v => v.Code, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => (g.Key, Version: VersionSchedule.InEffect(g.Select(x => x.Version), today)))
            .Where(l => l.Version is { Status: LineStatuses.Active })
            .Select(l => new ServiceLine(l.Key, l.Version!.Name, l.Version.Mode, l.Version.Color, [.. l.Version.Sections.OrderBy(s => s.Position).Select(s => new ServiceStop(s.Code, s.Name, arabic.GetValueOrDefault(s.Name)))]))
            .ToList();
        var holidays = HolidaySchedule.Current(await db.PublicHolidayEvents.AsNoTracking().Where(h => h.OrganizationId == organizationId).OrderBy(h => h.Id).ToListAsync(cancellationToken));
        var next = holidays.Where(h => h.Key >= today).OrderBy(h => h.Key).Select(h => new ServiceHoliday(h.Key, h.Value, arabic.GetValueOrDefault(h.Value))).FirstOrDefault();
        return new ServiceNetworkResponse(today, lines, next);
    }
}
