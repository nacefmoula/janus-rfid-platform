using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Janus.Domain.Accounts;
using Janus.Domain.Field;
using Janus.Domain.Sales;
using Janus.Domain.Subscriptions;
using Microsoft.EntityFrameworkCore;
using static Janus.Api.Tests.DemoOrganization;

namespace Janus.Api.Tests;

/// <summary>Contrôles faits sans réseau et envoyés plus tard (ADR-014) : la réponse est celle qui valait à l'heure du contrôle.</summary>
public sealed partial class BackOfficeTests
{
    private static object Deferred(string uid, DateTimeOffset? at, Guid? id = null) =>
        new { requestId = id ?? Guid.NewGuid(), cardUid = uid, lineCode = "4", sectionCode = "BARDO", occurredAt = at };

    /// <summary>Carte dont le titre vient de finir, avec un moment de son dernier jour : valable alors, plus aujourd'hui.</summary>
    private async Task<(string CardUid, DateTimeOffset At)> EndedLatelyAsync()
    {
        await using var db = demo.Factory.CreateDbContext();
        var sale = await db.Sales.AsNoTracking()
            .Where(s => s.OrganizationId == demo.Id && s.LastServiceDay < Today && s.LastServiceDay >= Today.AddDays(-3) && (s.ProductCode!.StartsWith("RES") || s.ProductCode.StartsWith("L4"))
                        && db.Cards.Any(c => c.Id == s.CardId && c.Status == CardStatus.Active) && !db.Sales.Any(o => o.CardUid == s.CardUid && o.LastServiceDay > s.LastServiceDay))
            .OrderByDescending(s => s.LastServiceDay).FirstAsync();
        return (sale.CardUid, Now.AddDays(sale.LastServiceDay!.Value.DayNumber - Today.DayNumber));
    }

    [Fact]
    public async Task Off40_ACheckMadeWithoutNetwork_GetsTheAnswerOfItsOwnTime()
    {
        var (uid, at) = await EndedLatelyAsync();
        var live = await PostAsync("/api/inspection/checks", Deferred(uid, null), HttpStatusCode.OK, role: Inspector);
        Assert.False(live.GetProperty("accepted").GetBoolean());

        var id = Guid.NewGuid();
        var late = await PostAsync("/api/inspection/checks", Deferred(uid, at, id), HttpStatusCode.OK, role: Inspector);
        Assert.True(late.GetProperty("accepted").GetBoolean(), late.ToString());
        // Le téléphone renvoie tant qu'il n'a pas reçu la réponse : une seule ligne.
        Assert.Equal(late.GetProperty("id").GetInt64(), (await PostAsync("/api/inspection/checks", Deferred(uid, at, id), HttpStatusCode.OK, role: Inspector)).GetProperty("id").GetInt64());

        await using var db = demo.Factory.CreateDbContext();
        var rows = await db.InspectionChecks.AsNoTracking().Where(c => c.CardUid == uid && c.OrganizationId == demo.Id).ToListAsync();
        var deferred = Assert.Single(rows, r => r.RequestId == id);
        Assert.Equal((at, Clock.ServiceDayOf(at), (DateTimeOffset?)Now), (deferred.CheckedAt, deferred.ServiceDay, deferred.ReceivedAt));
        Assert.Null(Assert.Single(rows, r => r.Id == live.GetProperty("id").GetInt64()).ReceivedAt);
    }

    [Fact]
    public async Task Off41_ATitleBoughtAfterTheCheck_DoesNotMakeItGood()
    {
        // Titre vendu à une heure connue, et valable dès ce jour-là : une minute avant l'achat, la personne n'avait rien.
        await using var db = demo.Factory.CreateDbContext();
        var from = Now.AddHours(-70);
        var sale = await db.Sales.AsNoTracking()
            .Where(s => s.OrganizationId == demo.Id && s.Type == SaleTypes.Subscription && s.ProductCode!.StartsWith("RES") && s.SoldAt > from && s.SoldAt < Now && s.FirstServiceDay == s.ServiceDay
                        && db.Cards.Any(c => c.Id == s.CardId && c.Status == CardStatus.Active)
                        && !db.Sales.Any(o => o.CardUid == s.CardUid && o.Id != s.Id && o.Type == SaleTypes.Subscription && o.LastServiceDay >= s.FirstServiceDay))
            .OrderBy(s => s.Id).FirstOrDefaultAsync();
        Assert.True(sale is not null, "La démonstration n'a pas de titre vendu dans les trois derniers jours.");
        var before = await PostAsync("/api/inspection/checks", Deferred(sale.CardUid, sale.SoldAt.AddMinutes(-1)), HttpStatusCode.OK, role: Inspector);
        Assert.False(before.GetProperty("accepted").GetBoolean(), before.ToString());
        var after = await PostAsync("/api/inspection/checks", Deferred(sale.CardUid, sale.SoldAt), HttpStatusCode.OK, role: Inspector);
        Assert.True(after.GetProperty("accepted").GetBoolean(), after.ToString());
    }

    [Fact]
    public async Task Off42_AnUnbelievableTime_IsRefused()
    {
        var (uid, _) = await EndedLatelyAsync();
        foreach (var at in new[] { Now.AddMinutes(3), Now.AddDays(1), Now.AddHours(-73), DateTimeOffset.UnixEpoch, DateTimeOffset.MaxValue })
        {
            await PostAsync("/api/inspection/checks", Deferred(uid, at), HttpStatusCode.BadRequest, "invalid_occurred_at", Inspector);
            await PostAsync("/api/inspection/reports", new { requestId = Guid.NewGuid(), kind = Incident, lineCode = "4", occurredAt = at }, HttpStatusCode.BadRequest, "invalid_occurred_at", Inspector);
        }
        var body = new { requestId = Guid.NewGuid(), kind = Incident, lineCode = "4", occurredAt = Now.AddHours(-5) };
        var report = await PostAsync("/api/inspection/reports", body, HttpStatusCode.Created, role: Inspector);
        await PostAsync("/api/inspection/reports", body, HttpStatusCode.OK, role: Inspector);
        await using var db = demo.Factory.CreateDbContext();
        var row = await db.FieldReports.AsNoTracking().SingleAsync(r => r.Id == report.GetProperty("id").GetInt64());
        Assert.Equal((Now.AddHours(-5), (DateTimeOffset?)Now), (row.ReportedAt, row.ReceivedAt));
    }

    private static string Incident => FieldReportKinds.All.First(k => FieldReportKinds.CategoryOf(k) == FieldReportCategories.Incident && k != FieldReportKinds.Other);

    [Fact]
    public async Task Off43_TheBlockedCards_AreTheOnesOfTheCompany_AndTravelOnlyWhenTheyChange()
    {
        using var phone = await TestPhone.OfAsync(demo.Factory, Inspector, demo.Id);
        var stranger = "04" + Guid.NewGuid().ToString("N")[..12].ToUpperInvariant();
        await using (var db = demo.Factory.CreateDbContext())
        {
            db.Cards.Add(new TransitCard { OrganizationId = 1, Uid = stranger, Status = CardStatus.Revoked, Label = "Autre société" });
            await db.SaveChangesAsync();
        }
        using var first = await phone.Http.GetAsync("/api/inspection/blocked-cards");
        var list = await ReadAsync(first);
        var cards = list.GetProperty("cards").EnumerateArray().Select(c => c.GetString()).ToList();
        Assert.Equal(Now, list.GetProperty("issuedAt").GetDateTimeOffset());
        Assert.DoesNotContain(stranger, cards);
        await using (var db = demo.Factory.CreateDbContext())
            Assert.Equal(await db.Cards.Where(c => c.OrganizationId == demo.Id && c.Status == CardStatus.Revoked).CountAsync(), cards.Count);

        async Task<HttpResponseMessage> AgainAsync()
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/inspection/blocked-cards");
            request.Headers.IfNoneMatch.Add(first.Headers.ETag!);
            return await phone.Http.SendAsync(request);
        }
        using (var same = await AgainAsync())
            Assert.Equal((HttpStatusCode.NotModified, 0), (same.StatusCode, (await same.Content.ReadAsByteArrayAsync()).Length));

        var uid = await DemoCardAsync("RUNNING");
        using (var revoked = await (await demo.AsAsync(AccountRoles.Manager)).PutAsJsonAsync("/api/cards/" + uid, new { status = nameof(CardStatus.Revoked), reason = "Essai de la liste" }))
            Assert.True(revoked.IsSuccessStatusCode);
        using var changed = await AgainAsync();
        Assert.Contains((await ReadAsync(changed)).GetProperty("cards").EnumerateArray(), c => c.GetString() == uid);

        // Le voyageur et le siège n'ont pas cette liste ; le bon rôle, sur le site comme sur le téléphone, oui.
        using var traveller = await TestPhone.OfAsync(demo.Factory, AccountRoles.Traveller, demo.Id);
        await ReadAsync(await traveller.Http.GetAsync("/api/inspection/blocked-cards"), HttpStatusCode.Forbidden, "forbidden");
        Assert.Equal(JsonValueKind.Array, (await GetAsync("/api/inspection/blocked-cards", Inspector)).GetProperty("cards").ValueKind);
    }

    [Fact]
    public async Task Off44_TheInspector_ReadsTheNetworkOfTheDay_LikeTheTraveller()
    {
        using var inspector = await TestPhone.OfAsync(demo.Factory, Inspector, demo.Id);
        using var traveller = await TestPhone.OfAsync(demo.Factory, AccountRoles.Traveller, demo.Id);
        var network = await ReadAsync(await inspector.Http.GetAsync("/api/inspection/network"));
        Assert.Equal((await ReadAsync(await traveller.Http.GetAsync("/api/traveller/network"))).ToString(), network.ToString());
        var line = Assert.Single(network.GetProperty("lines").EnumerateArray());
        Assert.Equal(("4", "BARCELONE"), (line.GetProperty("code").GetString(), line.GetProperty("stops")[0].GetProperty("code").GetString()));
        await ReadAsync(await traveller.Http.GetAsync("/api/inspection/network"), HttpStatusCode.Forbidden, "forbidden");
    }
}
