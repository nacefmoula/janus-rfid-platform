using System.Globalization;
using System.Security.Cryptography;
using Janus.Api.Features.Accounting;
using Janus.Api.Infrastructure.Persistence;
using Janus.Domain.Accounts;
using Janus.Domain.Catalog;
using Janus.Domain.Holders;
using Janus.Domain.Network;
using Janus.Domain.OnlineSales;
using Janus.Domain.Passes;
using Janus.Domain.Subscriptions;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.Demo;

/// <summary>
/// Voyageurs fictifs qui ont acheté un titre numérique : leurs montées scannées et leurs contrôles, depuis le début du mois précédent. Rien
/// dans un mois déjà fermé, ni avant. Tous paient le plein tarif, un tarif réduit demanderait un justificatif.
/// </summary>
internal sealed class DemoJourneys(JanusDbContext db, ServiceDayClock clock, DateTimeOffset now, int organizationId)
{
    /// <summary>Voyageurs créés.</summary>
    public const int Travellers = 240;
    private const string Product = "RESEAU-30";
    private const int Days = 30;
    /// <summary>Un voyageur sur cinq a un titre papier, qui ne scanne pas ; un trajet sur trois n'est pas scanné par les autres.</summary>
    private const double PaperShare = 0.2, ScanShare = 0.66, CheckShare = 0.05;
    /// <summary>Heures de montée d'un jour ouvré, de 5 h à 22 h.</summary>
    private static readonly double[] HourShare = [2, 7, 12, 9, 4, 3, 4, 6, 6, 4, 5, 9, 11, 7, 4, 2, 1, 0.5];

    private readonly DemoDice _dice = new(10_171_926);
    private readonly DateOnly _today = clock.ServiceDayOf(now);

    private sealed record Traveller(Holder Holder, SubscriptionApplication Application, DigitalPass Pass, PassCredential Credential);

    /// <summary>Écrit les voyageurs et leurs trajets. Sans effet s'ils existent déjà. Rend le nombre de montées.</summary>
    public async Task<int> WriteAsync()
    {
        var lines = DemoNetworkSeeder.ReadDemoLines().Where(l => l.Mode == TransportModes.Bus).ToList();
        if (await db.Vehicles.AnyAsync(v => v.OrganizationId == organizationId && v.Code == BusCode(lines[0], 1)))
            return 0;
        var product = await db.Products.AsNoTracking().Where(p => p.OrganizationId == organizationId && p.Code == Product).Select(p => p.Id).SingleOrDefaultAsync();
        var profile = await db.Profiles.AsNoTracking().Where(p => p.OrganizationId == organizationId && p.Code == ProfileNatures.Civil).Select(p => p.Id).SingleOrDefaultAsync();
        if (product == 0 || profile == 0)
            return 0;
        var inspector = await db.Accounts.AsNoTracking().Where(a => a.OrganizationId == organizationId && a.Role == AccountRoles.Inspector).OrderBy(a => a.Id).Select(a => (long?)a.Id).FirstOrDefaultAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var buses = lines.SelectMany(l => Enumerable.Range(1, 2).Select(n => new Vehicle { OrganizationId = organizationId, Code = BusCode(l, n), LineCode = l.Code, CreatedAt = now, CreatedBy = DemoActivitySeeder.Actor })).ToList();
        // Un bus de réserve, sans ligne : ses montées sont comptées sans ligne.
        buses.Add(new Vehicle { OrganizationId = organizationId, Code = "BUS-RESERVE", CreatedAt = now, CreatedBy = DemoActivitySeeder.Actor });
        db.Vehicles.AddRange(buses);
        var travellers = await SellAsync(product, profile);
        var written = travellers.Sum(t => Travel(t, buses, inspector));
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        db.ChangeTracker.Clear();
        return written;
    }

    private static string BusCode(DemoLine line, int number) => string.Create(CultureInfo.InvariantCulture, $"BUS-{line.Code}-Q{number}");

    private async Task<List<Traveller>> SellAsync(int product, int profile)
    {
        var first = AccountingStore.MonthOf(_today).AddMonths(-1);
        // Une démonstration déjà utilisée : le comptable a pu fermer ce mois lui-même.
        if (await db.AccountingMonths.Where(m => m.OrganizationId == organizationId).MaxAsync(m => (DateOnly?)m.Month) is { } closed && closed >= first)
            first = closed.AddMonths(1);
        var span = _today.DayNumber - first.DayNumber;
        var travellers = new List<Traveller>();
        var holders = Enumerable.Range(0, Travellers).Select(_ => new Holder
        {
            OrganizationId = organizationId, RequestId = Guid.CreateVersion7(), FirstName = Pick(DemoBeneficiaries.FirstNames), LastName = Pick(DemoBeneficiaries.LastNames),
            BirthDate = _today.AddYears(-20 - _dice.Next(40)).AddDays(-_dice.Next(330)), IdentityRevision = 1, CreatedBy = DemoActivitySeeder.Actor, CreatedAt = now
        }).ToList();
        db.Holders.AddRange(holders);
        await db.SaveChangesAsync();
        foreach (var holder in holders)
        {
            var paper = _dice.Next() < PaperShare;
            // Les clients arrivent peu à peu, puis renouvellent le lendemain de la fin.
            for (var day = first.AddDays(_dice.Next(span + 1)); day <= _today; day = day.AddDays(Days))
                travellers.Add(Sale(holder, day, product, profile, paper));
        }
        db.SubscriptionApplications.AddRange(travellers.Select(t => t.Application));
        await db.SaveChangesAsync();
        travellers.ForEach(t => t.Pass.ApplicationId = t.Application.Id);
        db.DigitalPasses.AddRange(travellers.Select(t => t.Pass));
        db.OnlinePayments.AddRange(travellers.Select(t => new OnlinePayment
        {
            OrganizationId = organizationId, ApplicationId = t.Application.Id, Reference = Guid.CreateVersion7(), Provider = PaymentProviders.Simulated, ProviderPaymentId = Guid.NewGuid().ToString("N"),
            PaymentUrl = "/paiement/demonstration", AmountMillimes = t.Pass.AmountMillimes, Status = PaymentStatuses.Paid, Method = OnlinePaymentMethods.Card, CreatedAt = t.Pass.CreatedAt,
            ExpiresAt = t.Pass.CreatedAt.AddMinutes(30), SettledAt = t.Pass.CreatedAt
        }));
        await db.SaveChangesAsync();
        travellers.ForEach(t => t.Credential.PassId = t.Pass.Id);
        db.PassCredentials.AddRange(travellers.Select(t => t.Credential));
        return travellers;
    }

    private Traveller Sale(Holder holder, DateOnly day, int product, int profile, bool paper)
    {
        // Avant l'ouverture des bus : le titre sert dès le premier jour.
        var at = clock.StartOf(day).ToUniversalTime();
        var price = DemoCatalogSeeder.DemoPrices[Product].Civil;
        return new Traveller(holder,
            new SubscriptionApplication
            {
                OrganizationId = organizationId, HolderId = holder.Id, RequestId = Guid.CreateVersion7(), ProductId = product, ProfileId = profile, RequestedFirstDay = day, Status = ApplicationStatuses.Issued,
                PriceMillimes = price, GridVersion = 1, SubmittedAt = at, DecidedAt = at, DecidedBy = ApplicationRules.AutomaticActor, CreatedAt = at
            },
            new DigitalPass
            {
                OrganizationId = organizationId, HolderId = holder.Id, ProductCode = Product, ProfileCode = ProfileNatures.Civil, ProfileNature = ProfileNatures.Civil, Variant = ProductVariants.AllDays,
                Perimeter = PassPerimeter.WholeNetwork, FirstServiceDay = day, LastServiceDay = day.AddDays(Days - 1), AmountMillimes = price, GridVersion = 1, SoldOn = day, CreatedAt = at
            },
            new PassCredential
            {
                OrganizationId = organizationId, Code = PassTicketFormat.NewCredentialCode(), Kind = paper ? PassKinds.Paper : PassKinds.Mobile, DeviceKey = paper ? null : NewPhoneKey(),
                IssuedAt = at, IssuedBy = DemoActivitySeeder.Actor, ExpiresAt = clock.StartOf(day.AddDays(Days + 1)).ToUniversalTime()
            });
    }

    /// <summary>Clé d'un téléphone qui n'existe pas : sa partie privée est aussitôt oubliée.</summary>
    private static string NewPhoneKey()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return PassKeys.ExportPoint(key);
    }

    /// <summary>Trajets d'un titre : presque toujours la même ligne, deux fois par jour ouvré.</summary>
    private int Travel(Traveller traveller, List<Vehicle> buses, long? inspector)
    {
        var usual = _dice.Next((buses.Count - 1) / 2);
        var boardings = 0;
        for (var day = traveller.Pass.FirstServiceDay; day <= _today && day <= traveller.Pass.LastServiceDay; day = day.AddDays(1))
        {
            var rides = day.DayOfWeek switch { DayOfWeek.Sunday => _dice.Next(4) / 3, DayOfWeek.Saturday => _dice.Next(2), _ => 1 + _dice.Next(2) };
            for (var i = 0; i < rides; i++)
            {
                var at = clock.StartOf(day).AddHours(5 + _dice.Pick(HourShare) - clock.EndTime.TotalHours).AddSeconds(_dice.Next(3600)).ToUniversalTime();
                if (at > now)
                    continue;
                var bus = _dice.Next() < 0.03 ? buses[^1] : buses[(_dice.Next() < 0.85 ? usual : _dice.Next((buses.Count - 1) / 2)) * 2 + _dice.Next(2)];
                if (traveller.Credential.Kind == PassKinds.Mobile && _dice.Next() < ScanShare)
                {
                    db.Boardings.Add(new Boarding { OrganizationId = organizationId, PassId = traveller.Pass.Id, RequestId = Guid.CreateVersion7(), VehicleId = bus.Id, LineCode = bus.LineCode, BoardedAt = at, ServiceDay = day, ReceivedAt = at.AddSeconds(4) });
                    boardings++;
                }
                // Aucun contrôle aujourd'hui : la journée du contrôleur de démonstration reste à faire.
                if (inspector is { } account && day < _today && bus.LineCode is { } line && _dice.Next() < CheckShare)
                    db.PassChecks.Add(new PassCheck
                    {
                        OrganizationId = organizationId, AccountId = account, RequestId = Guid.CreateVersion7(), PassId = traveller.Pass.Id, CredentialCode = traveller.Credential.Code, LineCode = line,
                        SectionCode = DemoNetworkSeeder.SectionCode(1 + _dice.Next(3)), CheckedAt = at.AddMinutes(4 + _dice.Next(15)), ServiceDay = day, Reason = PassReasons.Valid
                    });
            }
        }
        return boardings;
    }

    private string Pick(string[] names) => names[_dice.Next(names.Length)];
}
