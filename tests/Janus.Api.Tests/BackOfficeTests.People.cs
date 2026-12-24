using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Janus.Api.Features.Travellers;
using Janus.Domain.Accounts;
using Janus.Domain.Field;
using Janus.Domain.Sales;
using Janus.Domain.Subscriptions;
using Microsoft.EntityFrameworkCore;
using static Janus.Api.Tests.DemoOrganization;

namespace Janus.Api.Tests;

/// <summary>Contrôleur à bord, voyageur et plateforme : chacun ne voit et ne fait que ce qui le regarde.</summary>
public sealed partial class BackOfficeTests
{
    private const string Inspector = AccountRoles.Inspector;
    private static readonly string[] ProfileNatureCodes = ["CIVIL", "SCHOOL", "UNIVERSITY", "FREE"];

    /// <summary>Carte de démonstration dans la situation demandée, telle que la route de simulation la propose au contrôleur.</summary>
    private async Task<string> DemoCardAsync(string situation)
    {
        var cards = await GetAsync("/api/simulator/inspection/cards", Inspector);
        return cards.EnumerateArray().First(c => c.GetProperty("situation").GetString() == situation).GetProperty("cardUid").GetString()!;
    }

    private static object Check(string? uid, Guid? id = null, string line = "4", string section = "BARDO") => new { requestId = id ?? Guid.NewGuid(), cardUid = uid, lineCode = line, sectionCode = section };

    /// <summary>Carte dont le titre court sur tout le réseau : en règle sur n'importe quelle ligne.</summary>
    private async Task<string> NetworkCardAsync()
    {
        await using var db = demo.Factory.CreateDbContext();
        return await db.Sales.Where(s => s.OrganizationId == demo.Id && s.LastServiceDay >= Today && s.FirstServiceDay <= Today && s.ProductCode!.StartsWith("RES") && db.Cards.Any(c => c.Id == s.CardId && c.Status == CardStatus.Active))
            .Select(s => s.CardUid).FirstAsync();
    }

    [Fact]
    public async Task Off20_AnInspector_GetsTheDecisionOfAReader_WithoutWritingTheCard()
    {
        var before = await PassageCountAsync();
        // Une carte dont le titre court sur le réseau : acceptée, et le contrôle rejoué rend la même ligne.
        var uid = await NetworkCardAsync();
        var id = Guid.NewGuid();
        var first = await PostAsync("/api/inspection/checks", Check(uid, id), HttpStatusCode.OK, role: Inspector);
        var again = await PostAsync("/api/inspection/checks", Check(uid, id), HttpStatusCode.OK, role: Inspector);
        Assert.Equal(first.GetProperty("id").GetInt64(), again.GetProperty("id").GetInt64());
        Assert.NotEqual(JsonValueKind.Null, first.GetProperty("productName").ValueKind);
        Assert.Contains(first.GetProperty("profileNature").GetString(), ProfileNatureCodes);
        await PostAsync("/api/inspection/checks", Check(uid, id, section: "BARCELONE"), HttpStatusCode.Conflict, "request_id_conflict", Inspector);

        var ended = await PostAsync("/api/inspection/checks", Check(await DemoCardAsync("ENDED")), HttpStatusCode.OK, role: Inspector);
        Assert.False(ended.GetProperty("accepted").GetBoolean());
        var lost = await DemoCardAsync("RUNNING");
        using (var revoked = await (await demo.AsAsync(AccountRoles.Manager)).PutAsJsonAsync("/api/cards/" + lost, new { status = nameof(CardStatus.Revoked), reason = "Essai du contrôle" }))
            Assert.True(revoked.IsSuccessStatusCode, await revoked.Content.ReadAsStringAsync());
        Assert.Equal(lost, await DemoCardAsync("BLOCKED"));
        var blocked = await PostAsync("/api/inspection/checks", Check(lost), HttpStatusCode.OK, role: Inspector);
        Assert.Equal((false, SubscriptionValidationReasons.CardOpposed), (blocked.GetProperty("accepted").GetBoolean(), blocked.GetProperty("reason").GetString()));
        Assert.Equal(before, await PassageCountAsync());
    }

    private async Task<int> PassageCountAsync()
    {
        await using var db = demo.Factory.CreateDbContext();
        return await db.EdgePassages.CountAsync(p => p.OrganizationId == demo.Id);
    }

    [Fact]
    public async Task Off21_ACardOfAnotherCompany_IsAnsweredLikeAnUnknownOne()
    {
        await using var db = demo.Factory.CreateDbContext();
        var other = new TransitCard { OrganizationId = 1, Uid = "04" + Guid.NewGuid().ToString("N")[..12].ToUpperInvariant(), Status = CardStatus.Active, Label = "Autre société" };
        db.Cards.Add(other);
        await db.SaveChangesAsync();
        var foreign = await PostAsync("/api/inspection/checks", Check(other.Uid), HttpStatusCode.OK, role: Inspector);
        var unknown = await PostAsync("/api/inspection/checks", Check("04" + Guid.NewGuid().ToString("N")[..12]), HttpStatusCode.OK, role: Inspector);
        foreach (var answer in new[] { foreign, unknown })
            Assert.Equal((false, SubscriptionValidationReasons.CardNotAuthenticated, JsonValueKind.Null),
                (answer.GetProperty("accepted").GetBoolean(), answer.GetProperty("reason").GetString(), answer.GetProperty("productName").ValueKind));
    }

    [Fact]
    public async Task Off22_BadChecks_AreRefusedWithTheirReason()
    {
        var uid = await DemoCardAsync("RUNNING");
        await PostAsync("/api/inspection/checks", Check(uid, Guid.Empty), HttpStatusCode.BadRequest, "invalid_request_id", Inspector);
        foreach (var bad in new[] { null, "", " ", new string('A', 400), "04;DROP", "04\n7A" })
            await PostAsync("/api/inspection/checks", Check(bad), HttpStatusCode.BadRequest, "invalid_card_uid", Inspector);
        await PostAsync("/api/inspection/checks", Check(uid, line: "4;--"), HttpStatusCode.BadRequest, "invalid_line_code", Inspector);
        await PostAsync("/api/inspection/checks", Check(uid, line: "99"), HttpStatusCode.NotFound, "line_not_found", Inspector);
        await PostAsync("/api/inspection/checks", Check(uid, section: "LUNE"), HttpStatusCode.BadRequest, "invalid_section_code", Inspector);
    }

    [Fact]
    public async Task Off23_AnOffence_ComesFromOneOfTheInspectorsOwnChecks_AndOnlyOnce()
    {
        var check = (await PostAsync("/api/inspection/checks", Check(await DemoCardAsync("ENDED")), HttpStatusCode.OK, role: Inspector)).GetProperty("id").GetInt64();
        var offence = FieldReportKinds.All.First(k => FieldReportKinds.CategoryOf(k) == FieldReportCategories.Offence);
        var incident = FieldReportKinds.All.First(k => FieldReportKinds.CategoryOf(k) == FieldReportCategories.Incident && k != FieldReportKinds.Other);
        var body = new { requestId = Guid.NewGuid(), checkId = (long?)check, kind = offence, lineCode = (string?)null, sectionCode = (string?)null, note = (string?)"Titre fini depuis janvier" };

        using var colleague = await AccountSessionClient.SignInAsAsync(demo.Factory, Inspector, demo.Id);
        await ReadAsync(await colleague.PostAsJsonAsync("/api/inspection/reports", body), HttpStatusCode.NotFound, "check_not_found");
        var made = await PostAsync("/api/inspection/reports", body, HttpStatusCode.Created, role: Inspector);
        Assert.Equal(("4", "BARDO"), (made.GetProperty("lineCode").GetString(), made.GetProperty("sectionCode").GetString()));
        await PostAsync("/api/inspection/reports", body, HttpStatusCode.OK, role: Inspector);
        await PostAsync("/api/inspection/reports", body with { note = "Autre" }, HttpStatusCode.Conflict, "request_id_conflict", Inspector);
        await PostAsync("/api/inspection/reports", body with { requestId = Guid.NewGuid() }, HttpStatusCode.Conflict, "check_already_reported", Inspector);

        await PostAsync("/api/inspection/reports", body with { requestId = Guid.NewGuid(), kind = incident, lineCode = "4" }, HttpStatusCode.BadRequest, "invalid_kind", Inspector);
        await PostAsync("/api/inspection/reports", body with { requestId = Guid.NewGuid(), kind = "RIEN" }, HttpStatusCode.BadRequest, "invalid_kind", Inspector);
        await PostAsync("/api/inspection/reports", body with { requestId = Guid.NewGuid(), kind = FieldReportKinds.Other, checkId = null, lineCode = "4", note = " " }, HttpStatusCode.BadRequest, "invalid_note", Inspector);
        var seen = await PostAsync("/api/inspection/reports", body with { requestId = Guid.NewGuid(), kind = incident, checkId = null, lineCode = "4", note = null }, HttpStatusCode.Created, role: Inspector);
        Assert.Equal(JsonValueKind.Null, seen.GetProperty("sectionCode").ValueKind);

        // Sa journée, puis celle que le responsable suit : la carte n'y apparaît que par sa fin.
        var day = await GetAsync("/api/inspection/checks", Inspector);
        Assert.Contains(day.GetProperty("items").EnumerateArray(), c => c.GetProperty("id").GetInt64() == check && c.GetProperty("reported").GetBoolean() && c.GetProperty("cardEnd").GetString()!.Length == 4);
        var activity = await GetAsync(demo.Base + "/field/activity", AccountRoles.Manager);
        Assert.Contains(activity.GetProperty("inspectors").EnumerateArray(), i => i.GetProperty("checked").GetInt32() == day.GetProperty("checked").GetInt32() && i.GetProperty("reports").GetInt32() == 2);
        var page = await GetAsync(demo.Base + "/field/reports?limit=1", AccountRoles.Manager);
        var next = page.GetProperty("nextAfterId").GetInt64();
        var following = await GetAsync($"{demo.Base}/field/reports?limit=1&afterId={next}", AccountRoles.Manager);
        Assert.True(following.GetProperty("items")[0].GetProperty("id").GetInt64() < next);
        await ReadAsync(await (await demo.AsAsync(AccountRoles.Manager)).GetAsync(demo.Base + "/field/reports?limit=0"), HttpStatusCode.BadRequest, "invalid_limit");
    }

    [Fact]
    public async Task Off24_AMessage_ReachesTheInspectorsOfTheCompany_AsPlainText()
    {
        await PostAsync(demo.Base + "/field/messages", new { text = "" }, HttpStatusCode.BadRequest, "invalid_text", AccountRoles.Manager);
        await PostAsync(demo.Base + "/field/messages", new { text = new string('a', FieldMessage.TextMaxLength + 1) }, HttpStatusCode.BadRequest, "invalid_text", AccountRoles.Manager);
        await PostAsync(demo.Base + "/field/messages", new { text = "faux\u202Etexte" }, HttpStatusCode.BadRequest, "invalid_text", AccountRoles.Manager);
        const string text = "<img src=x onerror=alert(1)> Contrôle renforcé à Bardo";
        await PostAsync(demo.Base + "/field/messages", new { text }, HttpStatusCode.Created, role: AccountRoles.Manager);
        var received = (await GetAsync("/api/inspection/messages", Inspector))[0];
        Assert.Equal(text, received.GetProperty("text").GetString());
        Assert.False(string.IsNullOrEmpty(received.GetProperty("authorName").GetString()));
        Assert.Equal(text, (await GetAsync(demo.Base + "/field/messages", AccountRoles.Manager))[0].GetProperty("text").GetString());

        using var elsewhere = await AccountSessionClient.SignInAsAsync(demo.Factory, Inspector);
        Assert.DoesNotContain((await ReadAsync(await elsewhere.GetAsync("/api/inspection/messages"))).EnumerateArray(), m => m.GetProperty("text").GetString() == text);
    }

    // ------------------------------------------------------------------ voyageur

    [Fact]
    public async Task Off25_ATraveller_SeesOnlyTheirOwnCards_AndBlocksALostOne()
    {
        var uid = await DemoCardAsync("RUNNING");
        var account = await AccountSessionClient.CreateAccountAsync(demo.Factory, AccountRoles.Traveller, demo.Id);
        await using (var db = demo.Factory.CreateDbContext())
        {
            var sale = await db.Sales.Where(s => s.CardUid == uid).OrderBy(s => s.Id).FirstAsync();
            db.CardHolders.Add(new CardHolder { OrganizationId = demo.Id, HolderId = account.HolderId!.Value, CardId = sale.CardId!.Value, SaleId = sale.Id, LinkedAt = Now });
            await db.SaveChangesAsync();
        }
        using var traveller = await AccountSessionClient.SignInAsync(demo.Factory, account.Login);
        var cards = await ReadAsync(await traveller.GetAsync("/api/traveller/cards"));
        var card = Assert.Single(cards.GetProperty("cards").EnumerateArray());
        Assert.Equal((uid, CardBlockStates.Usable), (card.GetProperty("cardUid").GetString(), card.GetProperty("state").GetString()));
        Assert.NotEqual(0, card.GetProperty("contracts").GetArrayLength());

        var trips = (await ReadAsync(await traveller.GetAsync("/api/traveller/trips"))).GetProperty("trips").EnumerateArray().ToList();
        Assert.All(trips, t => Assert.Equal(uid[^4..], t.GetProperty("cardEnd").GetString()));
        Assert.Equal(trips.Select(t => t.GetProperty("at").GetDateTimeOffset()).OrderDescending(), trips.Select(t => t.GetProperty("at").GetDateTimeOffset()));
        var network = await ReadAsync(await traveller.GetAsync("/api/traveller/network"));
        Assert.Contains(network.GetProperty("lines").EnumerateArray(), l => l.GetProperty("code").GetString() == "4" && l.GetProperty("stops").GetArrayLength() == 2);

        // La carte de quelqu'un d'autre n'existe pas pour ce voyageur.
        var stranger = await DemoCardAsync("ENDED");
        await ReadAsync(await traveller.PostAsJsonAsync("/api/traveller/loss-declarations", new { cardUid = stranger, reason = CardLossReasons.Lost, requestId = Guid.NewGuid() }), HttpStatusCode.NotFound, "card_not_found");
        await ReadAsync(await traveller.PostAsJsonAsync("/api/traveller/loss-declarations", new { cardUid = (string?)null, reason = CardLossReasons.Lost, requestId = Guid.NewGuid() }), HttpStatusCode.NotFound, "card_not_found");
        using var declared = await traveller.PostAsJsonAsync("/api/traveller/loss-declarations", new { cardUid = uid, reason = CardLossReasons.Lost, requestId = Guid.NewGuid() });
        Assert.Equal(["declaredAt", "reason", "serviceDay"], (await ReadAsync(declared, HttpStatusCode.Created)).EnumerateObject().Select(p => p.Name).Order());
        Assert.NotEqual(CardBlockStates.Usable, (await ReadAsync(await traveller.GetAsync("/api/traveller/cards"))).GetProperty("cards")[0].GetProperty("state").GetString());
        // Le contrôleur la voit bloquée à l'instant même.
        Assert.False((await PostAsync("/api/inspection/checks", Check(uid), HttpStatusCode.OK, role: Inspector)).GetProperty("accepted").GetBoolean());
    }

    [Fact]
    public async Task Off26_ACounter_GivesATravellerTheirAccess_AndItIsShownOnce()
    {
        var account = await AccountSessionClient.CreateAccountAsync(demo.Factory, AccountRoles.Traveller, demo.Id);
        await using var db = demo.Factory.CreateDbContext();
        var holder = new Janus.Domain.Holders.Holder
        {
            OrganizationId = demo.Id, RequestId = Guid.NewGuid(), LastName = "Ayari", FirstName = "Meriem", BirthDate = new DateOnly(2001, 2, 3), IdentityRevision = 1, CreatedAt = Now, CreatedBy = "TEST"
        };
        db.Holders.Add(holder);
        await db.SaveChangesAsync();
        var path = $"{demo.Base}/holders/{holder.Id}/account";
        await PostAsync(path, null, HttpStatusCode.BadRequest, "invalid_reason", AccountRoles.CounterClerk);
        var access = await PostAsync(path, new { reason = AccessReasons.FirstAccess }, HttpStatusCode.Created, role: AccountRoles.CounterClerk);
        Assert.Equal($"voyageur-{holder.Id}", access.GetProperty("login").GetString());
        // Une seconde remise remplace la première : l'ancien mot de passe ne vaut plus rien, et le motif reste au journal.
        await PostAsync(path, new { reason = AccessReasons.FirstAccess }, HttpStatusCode.Conflict, "access_already_given", AccountRoles.CounterClerk);
        var renewed = await PostAsync(path, new { reason = AccessReasons.ForgottenPassword }, HttpStatusCode.Created, role: AccountRoles.CounterClerk);
        Assert.Equal((string?[])[null, AccessReasons.ForgottenPassword], await db.AccountAuditLogs.Where(a => db.Accounts.Any(x => x.Id == a.AccountId && x.HolderId == holder.Id)).OrderBy(a => a.Id).Select(a => a.Reason).ToArrayAsync());
        using var browser = AccountSessionClient.NewBrowser(demo.Factory);
        using var old = await browser.PostAsJsonAsync("/api/session", new { login = $"voyageur-{holder.Id}", password = access.GetProperty("temporaryPassword").GetString() });
        Assert.Equal(HttpStatusCode.Unauthorized, old.StatusCode);
        using var fresh = await browser.PostAsJsonAsync("/api/session", new { login = $"voyageur-{holder.Id}", password = renewed.GetProperty("temporaryPassword").GetString() });
        Assert.Equal(HttpStatusCode.OK, fresh.StatusCode);
        await PostAsync($"{demo.Base}/holders/{long.MaxValue}/account", new { reason = AccessReasons.FirstAccess }, HttpStatusCode.NotFound, "holder_not_found", AccountRoles.CounterClerk);
        // Une autre société ne peut pas remettre l'accès de ce client.
        using var elsewhere = await AccountSessionClient.SignInAsAsync(demo.Factory, AccountRoles.Manager);
        using var refused = await elsewhere.PostAsJsonAsync($"{demo.Base}/holders/{account.HolderId}/account", new { reason = AccessReasons.PhoneChanged });
        Assert.Contains(refused.StatusCode, new[] { HttpStatusCode.Forbidden, HttpStatusCode.NotFound });
    }

    [Fact]
    public async Task Off29_AnAccessGivenAgain_TellsTheOldPhone_AndHidesThePast()
    {
        var uid = await DemoCardAsync("RUNNING");
        var account = await AccountSessionClient.CreateAccountAsync(demo.Factory, AccountRoles.Traveller, demo.Id);
        await using var db = demo.Factory.CreateDbContext();
        var sale = await db.Sales.Where(s => s.CardUid == uid).OrderBy(s => s.Id).FirstAsync();
        db.CardHolders.Add(new CardHolder { OrganizationId = demo.Id, HolderId = account.HolderId!.Value, CardId = sale.CardId!.Value, SaleId = sale.Id, LinkedAt = Now });
        await db.SaveChangesAsync();
        using var phone = new TestPhone(demo.Factory);
        (await phone.SignInAsync(account.Login, SessionClients.Traveller)).EnsureSuccessStatusCode();
        var before = await ReadAsync(await phone.Http.GetAsync("/api/traveller/trips"));
        Assert.Equal(JsonValueKind.Null, before.GetProperty("since").ValueKind);
        Assert.NotEqual(0, before.GetProperty("trips").GetArrayLength());

        var path = $"{demo.Base}/holders/{account.HolderId}/account";
        var access = await PostAsync(path, new { reason = AccessReasons.ForgottenPassword }, HttpStatusCode.Created, role: AccountRoles.CounterClerk);
        // Si la demande ne venait pas d'elle, la personne l'apprend de son propre téléphone.
        await ReadAsync(await phone.Http.GetAsync("/api/traveller/trips"), HttpStatusCode.Unauthorized, "access_reset");

        using var browser = AccountSessionClient.NewBrowser(demo.Factory);
        using (var opened = await browser.PostAsJsonAsync("/api/session", new { login = account.Login, password = access.GetProperty("temporaryPassword").GetString() }))
            await AccountSessionClient.UseCsrfTokenAsync(browser, opened);
        using (var changed = await browser.PostAsJsonAsync("/api/session/password", new { currentPassword = access.GetProperty("temporaryPassword").GetString(), newPassword = "le dernier métro quitte la gare" }))
            await AccountSessionClient.UseCsrfTokenAsync(browser, changed);
        var after = await ReadAsync(await browser.GetAsync("/api/traveller/trips"));
        Assert.Equal((Now, 0), (after.GetProperty("since").GetDateTimeOffset(), after.GetProperty("trips").GetArrayLength()));

        // Une double vérification ne se retire pas au guichet : le responsable décide, et l'accès repart sans elle.
        await db.Accounts.Where(a => a.Id == account.Id).ExecuteUpdateAsync(s => s.SetProperty(a => a.SecondFactorSecret, "v1.x").SetProperty(a => a.SecondFactorEnabledAt, Now));
        await PostAsync(path, new { reason = AccessReasons.PhoneChanged }, HttpStatusCode.Conflict, "manager_required", AccountRoles.CounterClerk);
        await PostAsync(path, new { reason = AccessReasons.PhoneChanged }, HttpStatusCode.Created, role: AccountRoles.Manager);
        Assert.Null(await db.Accounts.Where(a => a.Id == account.Id).Select(a => a.SecondFactorSecret).SingleAsync());
    }

    // ------------------------------------------------------------------ plateforme

    [Fact]
    public async Task Off27_ASuspendedCompany_IsClosedAtOnce_AndComesBackAsItWas()
    {
        using var platform = await AccountSessionClient.SignInAsAsync(demo.Factory, AccountRoles.Platform);
        var code = "PAUSE-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        using (var created = await platform.PostAsJsonAsync("/api/organizations", new { code, name = "Société en pause" }))
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        await using var db = demo.Factory.CreateDbContext();
        var id = await db.Organizations.Where(o => o.Code == code).Select(o => o.Id).SingleAsync();
        var member = await AccountSessionClient.CreateAccountAsync(demo.Factory, AccountRoles.Manager, id);
        using var manager = await AccountSessionClient.SignInAsync(demo.Factory, member.Login);
        var status = $"/api/organizations/{code}/status";

        async Task Change(object body, HttpStatusCode expected, string? error = null) => await ReadAsync(await platform.PostAsJsonAsync(status, body), expected, error);
        await Change(new { status = "Closed", reason = "x" }, HttpStatusCode.BadRequest, "invalid_status");
        await Change(new { status = "Suspended", reason = " " }, HttpStatusCode.BadRequest, "invalid_reason");
        await Change(new { status = "Active", reason = "Déjà active" }, HttpStatusCode.Conflict, "organization_status_unchanged");
        await Change(new { status = "Suspended", reason = "Contrat terminé" }, HttpStatusCode.OK);

        // La session ouverte ne sert plus, et aucune autre ne s'ouvre.
        using (var cut = await manager.GetAsync($"/api/organizations/{code}/lines"))
            Assert.False(cut.IsSuccessStatusCode, $"{(int)cut.StatusCode}");
        using var browser = AccountSessionClient.NewBrowser(demo.Factory);
        using (var refused = await browser.PostAsJsonAsync("/api/session", new { login = member.Login, password = AccountSessionClient.Password }))
            Assert.False(refused.IsSuccessStatusCode);
        var shown = (await ReadAsync(await platform.GetAsync("/api/platform/overview"))).GetProperty("organizations").EnumerateArray().Single(o => o.GetProperty("code").GetString() == code);
        Assert.Equal(("Suspended", "Contrat terminé"), (shown.GetProperty("status").GetString(), shown.GetProperty("lastChange").GetProperty("reason").GetString()));

        await Change(new { status = "Active", reason = "Contrat signé" }, HttpStatusCode.OK);
        using (await AccountSessionClient.SignInAsync(demo.Factory, member.Login)) { }
        await ReadAsync(await platform.PostAsJsonAsync("/api/organizations/ABSENTE/status", new { status = "Active", reason = "x" }), HttpStatusCode.NotFound, "organization_not_found");
    }

    [Fact]
    public async Task Off28_ThePlatform_ReadsCountsOnly_NeverPeopleOrMoney()
    {
        using var platform = await AccountSessionClient.SignInAsAsync(demo.Factory, AccountRoles.Platform);
        var overview = await ReadAsync(await platform.GetAsync("/api/platform/overview"));
        var shown = overview.GetProperty("organizations").EnumerateArray().Single(o => o.GetProperty("code").GetString() == demo.Code);
        await using var db = demo.Factory.CreateDbContext();
        Assert.Equal(await db.Cards.CountAsync(c => c.OrganizationId == demo.Id), shown.GetProperty("cards").GetInt32());
        Assert.Equal(await db.EdgePassages.CountAsync(p => p.OrganizationId == demo.Id && p.ServiceDay == Today), shown.GetProperty("passagesToday").GetInt32());
        Assert.NotEqual(0, overview.GetProperty("keys").GetArrayLength());
        Assert.NotEqual(0, overview.GetProperty("software").GetArrayLength());
        Assert.DoesNotContain("illimes", overview.GetRawText(), StringComparison.OrdinalIgnoreCase);
        foreach (var path in new[] { "/accounting/months", "/holders/1", "/statistics/live", "/journal/cards" })
        {
            using var refused = await platform.GetAsync(demo.Base + path);
            Assert.True(refused.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound, $"{path}: {(int)refused.StatusCode}");
        }
    }
}
