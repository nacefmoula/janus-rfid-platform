using System.Globalization;
using Janus.Api.Infrastructure.Persistence;
using Janus.Domain.Catalog;
using Janus.Domain.Holders;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.Demo;

/// <summary>Clients fictifs des tarifs réduits et gratuits, avec leurs justificatifs. Aucun nom ne désigne une vraie personne.</summary>
internal static class DemoBeneficiaries
{
    internal static readonly string[] FirstNames =
        ["Amine", "Yasmine", "Skander", "Emna", "Khalil", "Nour", "Aziz", "Farah", "Malek", "Ines", "Rayen", "Salma", "Oussama", "Mariem", "Ghassen", "Cyrine", "Iheb", "Asma", "Wassim", "Hela"];
    internal static readonly string[] LastNames =
        ["Trabelsi", "Gharbi", "Mejri", "Ayari", "Jlassi", "Riahi", "Chebbi", "Dridi", "Khelifi", "Zouari", "Belhadj", "Mansouri", "Saidi", "Toumi", "Ferjani", "Guesmi", "Abidi", "Karoui", "Maaloul", "Selmi"];
    /// <summary>Un profil par rang : cinq élèves, trois étudiants, un militaire et une personne handicapée sur dix clients.</summary>
    private static readonly string[] Mix =
        ["UNIVERSITAIRE", "SCOLAIRE", "SCOLAIRE", "UNIVERSITAIRE", "GRAT-HANDICAP", "SCOLAIRE", "UNIVERSITAIRE", "SCOLAIRE", "GRAT-MILITAIRE", "SCOLAIRE"];

    /// <summary>Enregistre les clients et rend ce que la génération des ventes doit savoir d'eux.</summary>
    public static async Task<IReadOnlyList<DemoBeneficiary>> WriteAsync(JanusDbContext db, int organizationId, DemoActivitySize size, DateOnly today, DateTimeOffset now)
    {
        var profiles = await db.Profiles.AsNoTracking().Where(p => p.OrganizationId == organizationId).ToDictionaryAsync(p => p.Code, p => p.Id, StringComparer.Ordinal);
        if (!Mix.All(profiles.ContainsKey))
            return [];
        var dice = new DemoDice(541_706);
        var start = today.AddDays(1 - size.Days);
        var createdAt = now.AddDays(-size.Days);
        var clients = new List<(Holder Holder, string Profile)>();
        for (var i = 0; i < size.Cards / 3; i++)
        {
            var profile = Mix[i % Mix.Length];
            var age = profile switch { "SCOLAIRE" => 8 + dice.Next(10), "UNIVERSITAIRE" => 19 + dice.Next(6), "GRAT-MILITAIRE" => 20 + dice.Next(5), _ => 25 + dice.Next(45) };
            clients.Add((new Holder
            {
                OrganizationId = organizationId, RequestId = Guid.CreateVersion7(), FirstName = FirstNames[dice.Next(FirstNames.Length)], LastName = LastNames[dice.Next(LastNames.Length)],
                BirthDate = start.AddYears(-age).AddDays(-dice.Next(330)), IdentityRevision = 1, CreatedBy = DemoActivitySeeder.Actor, CreatedAt = createdAt
            }, profile));
        }
        db.Holders.AddRange(clients.Select(c => c.Holder));
        await db.SaveChangesAsync();

        var ends = DemoCatalogSeeder.DemoProfiles.ToDictionary(p => p.Code, p => p.EndOfYear, StringComparer.Ordinal);
        var proofs = clients.Select((c, i) => (c.Holder, c.Profile, Rows: ProofDays(ends[c.Profile], start, today)
            .Select((last, n) => new HolderProof
            {
                OrganizationId = organizationId, HolderId = c.Holder.Id, RequestId = Guid.CreateVersion7(), ProfileId = profiles[c.Profile],
                DocumentReference = string.Create(CultureInfo.InvariantCulture, $"DEMO-{i + 1:00000}-{n + 1}"), Issuer = "Établissement de démonstration",
                VerifiedOn = start, LastValidDay = last, CreatedBy = DemoActivitySeeder.Actor, CreatedAt = createdAt
            }).ToList())).ToList();
        db.HolderProofs.AddRange(proofs.SelectMany(p => p.Rows));
        db.HolderAuditLogs.AddRange(clients.Select(c => new HolderAuditLog
        {
            OrganizationId = organizationId, HolderId = c.Holder.Id, Action = HolderAuditActions.Created, CreatedBy = DemoActivitySeeder.Actor, CreatedAt = createdAt
        }));
        await db.SaveChangesAsync();
        IReadOnlyList<DemoBeneficiary> result = [.. proofs.Select(p => new DemoBeneficiary(p.Holder.Id, p.Profile, ends[p.Profile], [.. p.Rows.Select(r => (r.Id, r.LastValidDay))]))];
        db.ChangeTracker.Clear();
        return result;
    }

    /// <summary>Fins de validité : une par année scolaire de la période, ou une seule pour une gratuité.</summary>
    private static IEnumerable<DateOnly> ProofDays(EndOfYear? endOfYear, DateOnly start, DateOnly today)
    {
        if (endOfYear is not { } end)
        {
            yield return today.AddYears(1);
            yield break;
        }
        for (var last = ProfileEndRule.EndOfYearAfter(start.AddDays(-1), end); ; last = last.AddYears(1))
        {
            yield return last;
            if (last > today)
                yield break;
        }
    }
}
