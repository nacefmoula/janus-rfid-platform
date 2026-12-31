using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Janus.Domain.Accounts;
using Janus.Domain.Holders;
using Janus.Domain.OnlineSales;
using Janus.Domain.Sales;
using Janus.Domain.Terminals;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SkiaSharp;
using static Janus.Api.Tests.DemoOrganization;
using static Janus.Api.Tests.OnlineSalesTests;

namespace Janus.Api.Tests;

/// <summary>Vente d'un titre numérique au guichet (ADR-020) : de la fiche du client à la clôture de la caisse et aux comptes du mois.</summary>
[Collection(ProfilesAndHoldersCollection.Name)]
public sealed class CounterPassTests : IClassFixture<OnlineSalesTests.Shop>
{
    private const string Clerk = AccountRoles.CounterClerk, Manager = AccountRoles.Manager;
    private const string Month = "/accounting/months/2026-03";
    private readonly DemoOrganization _demo;

    public CounterPassTests(OnlineSalesTests.Shop shop) => _demo = shop.Demo;

    private async Task<JsonElement> SendAsync(HttpMethod method, string path, object? body = null, HttpStatusCode expected = HttpStatusCode.OK, string? error = null, string role = Manager)
    {
        using var request = new HttpRequestMessage(method, _demo.Base + path) { Content = body as HttpContent ?? (body is null ? null : JsonContent.Create(body)) };
        return await ReadAsync(await (await _demo.AsAsync(role)).SendAsync(request), expected, error);
    }

    private Task<JsonElement> PostAsync(string path, object? body = null, HttpStatusCode expected = HttpStatusCode.OK, string? error = null, string role = Manager) =>
        SendAsync(HttpMethod.Post, path, body, expected, error, role);

    /// <summary>Guichet neuf ; son code est unique sur la plateforme.</summary>
    private async Task<string> CounterAsync(long? floatMillimes = 50_000)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var code = "GUICHET-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        await using var db = _demo.Factory.CreateDbContext();
        db.Terminals.Add(new Terminal
        {
            OrganizationId = _demo.Id, Code = code, Label = "Guichet d'essai", EquipmentType = EquipmentTypes.Counter, JournalPublicKey = SaleJournalKeys.Export(key), Status = TerminalStatus.Active,
            TokenHash = Convert.ToHexString(Guid.NewGuid().ToByteArray()).PadRight(64, '0'), ExpiresAt = Now.AddYears(1), CreatedAt = Now, CreatedBy = "TEST"
        });
        await db.SaveChangesAsync();
        if (floatMillimes is { } amount)
            await PostAsync($"/counters/{code}/till/openings", new { requestId = Guid.NewGuid(), floatMillimes = amount }, HttpStatusCode.Created);
        return code;
    }

    private async Task<long> HolderAsync(string birthDate = "1990-06-01", string lastName = "Guichetier") =>
        (await PostAsync("/holders", new { requestId = Guid.NewGuid(), lastName, firstName = "Mounir", birthDate }, HttpStatusCode.Created)).GetProperty("id").GetInt64();

    private static object Choice(string profile = "CIVIL", string product = "RESEAU-30", long? proofId = null, string? guardian = null, bool consent = true) =>
        new { requestId = Guid.NewGuid(), productCode = product, profileCode = profile, firstServiceDay = Iso(Today), guardianName = guardian, consent, proofId };

    private Task<JsonElement> ChooseAsync(long holder, object choice, HttpStatusCode expected = HttpStatusCode.OK, string? error = null) =>
        SendAsync(HttpMethod.Put, $"/holders/{holder}/application", choice, expected, error);

    private Task<JsonElement> PhotoAsync(long holder, SKColor color) => SendAsync(HttpMethod.Put, $"/holders/{holder}/application/photo", Body(Picture(color)));

    private async Task<long> ReadyAsync(long holder, string profile = "CIVIL", long? proofId = null)
    {
        await ChooseAsync(holder, Choice(profile, proofId: proofId));
        return (await PhotoAsync(holder, Good)).GetProperty("application").GetProperty("id").GetInt64();
    }

    /// <summary>Demande de vente telle que la page l'envoie : ce que l'agent a sous les yeux.</summary>
    private async Task<object> OrderAsync(long application, int amount, string? method)
    {
        await using var db = _demo.Factory.CreateDbContext();
        var seen = await db.SubscriptionApplications.Where(a => a.Id == application).Select(a => new
        {
            Product = db.Products.Where(p => p.Id == a.ProductId).Select(p => p.Code).First(), a.RequestedFirstDay,
            Photo = db.ApplicationFiles.Where(f => f.ApplicationId == a.Id && f.Kind == ApplicationFileKinds.Photo && f.Content != null).OrderByDescending(f => f.Id).Select(f => (long?)f.Id).FirstOrDefault()
        }).SingleOrDefaultAsync();
        return new { applicationId = application, expectedAmountMillimes = amount, productCode = seen?.Product, firstServiceDay = seen is null ? null : Iso(seen.RequestedFirstDay), photoId = seen?.Photo, method };
    }

    private async Task<JsonElement> SellAsync(string counter, long application, int amount, string? method, HttpStatusCode expected = HttpStatusCode.Created, string? error = null, string role = Manager) =>
        await PostAsync($"/counters/{counter}/till/passes", await OrderAsync(application, amount, method), expected, error, role);

    private Task<JsonElement> CloseAsync(string counter, Dictionary<int, int> pieces, long card) =>
        PostAsync($"/counters/{counter}/till/closings", new { requestId = Guid.NewGuid(), pieces, cardMillimes = card }, HttpStatusCode.Created);

    [Fact]
    public async Task Cpt01_ATitleSoldInCash_IsIssued_CountedByTheTill_AndEntersTheMonth()
    {
        var before = await SendAsync(HttpMethod.Get, Month);
        var counter = await CounterAsync(null);
        var holder = await HolderAsync();
        await ChooseAsync(holder, Choice(consent: false), HttpStatusCode.BadRequest, "consent_required");
        var draft = await ChooseAsync(holder, Choice());
        var id = draft.GetProperty("id").GetInt64();
        Assert.Equal(("photo_required", 60_000), (draft.GetProperty("missing").GetString(), draft.GetProperty("priceMillimes").GetInt32()));

        // Dans l'ordre : caisse ouverte, dossier complet, prix montré au client.
        await SellAsync(counter, id, 60_000, "CASH", HttpStatusCode.Conflict, "till_not_open");
        await PostAsync($"/counters/{counter}/till/openings", new { requestId = Guid.NewGuid(), floatMillimes = 50_000 }, HttpStatusCode.Created);
        await SellAsync(counter, id, 60_000, "CASH", HttpStatusCode.Conflict, "photo_required");
        // Le guichet reçoit justement les personnes dont la photo est refusée dix fois en ligne.
        for (var i = 0; i <= ApplicationRules.MaxPhotosPerDay; i++)
            Assert.Equal(PhotoVerdicts.Refused, (await PhotoAsync(holder, SKColors.Red)).GetProperty("verdict").GetString());
        await SellAsync(counter, id, 60_000, "CASH", HttpStatusCode.Conflict, "photo_required");
        // L'agent a la personne devant lui : une photo que l'analyse laisse au jugement d'une personne lui suffit.
        Assert.Equal(PhotoVerdicts.ToReview, (await PhotoAsync(holder, SKColors.Orange)).GetProperty("verdict").GetString());
        await SellAsync(counter, id, 59_000, "CASH", HttpStatusCode.Conflict, "price_changed");
        await SellAsync(counter, id, 60_000, null, HttpStatusCode.BadRequest, "invalid_method");
        await SellAsync(counter, id, 60_000, "CHEQUE", HttpStatusCode.BadRequest, "invalid_method");
        await SellAsync(counter, id, -1, "CASH", HttpStatusCode.BadRequest, "invalid_sale");
        await SellAsync(counter, long.MaxValue, 60_000, "CASH", HttpStatusCode.NotFound, "application_not_found");
        // Rien n'a été écrit par ces refus : le dossier est toujours en préparation.
        var state = await SendAsync(HttpMethod.Get, $"/holders/{holder}/application");
        Assert.Equal(ApplicationStatuses.Draft, state.GetProperty("application").GetProperty("status").GetString());

        var sold = await SellAsync(counter, id, 60_000, "CASH");
        var passId = sold.GetProperty("passId").GetInt64();
        Assert.Equal((Iso(Today), Iso(Today.AddDays(29))), (sold.GetProperty("firstServiceDay").GetString(), sold.GetProperty("lastServiceDay").GetString()));
        Assert.Equal(passId, (await SellAsync(counter, id, 60_000, "CASH", HttpStatusCode.OK)).GetProperty("passId").GetInt64());
        await SellAsync(counter, id, 60_000, "CARD", HttpStatusCode.Conflict, "already_paid");
        await SellAsync(await CounterAsync(), id, 60_000, "CASH", HttpStatusCode.Conflict, "already_paid");

        state = await SendAsync(HttpMethod.Get, $"/holders/{holder}/application");
        Assert.Equal(JsonValueKind.Null, state.GetProperty("application").ValueKind);
        Assert.Equal(passId, state.GetProperty("passes")[0].GetProperty("id").GetInt64());
        Assert.StartsWith("JP1|", (await PostAsync($"/passes/{passId}/paper")).GetProperty("ticket").GetString(), StringComparison.Ordinal);

        // Caisse encore ouverte : l'argent est connu, pas encore compté.
        Assert.Equal(1, (await SendAsync(HttpMethod.Get, $"/counters/{counter}/till")).GetProperty("salesSinceOpening").GetInt32());
        var during = await SendAsync(HttpMethod.Get, Month);
        Assert.Equal(60_000, Money(during, "cashNotCountedMillimes") - Money(before, "cashNotCountedMillimes"));
        var tills = await SendAsync(HttpMethod.Get, $"/accounting/tills?from={Iso(Today)}&to={Iso(Today)}");
        var open = tills.GetProperty("notClosed").EnumerateArray().Single(t => t.GetProperty("counterCode").GetString() == counter);
        Assert.Equal((1, 60_000), (open.GetProperty("sales").GetInt32(), open.GetProperty("amountMillimes").GetInt64()));

        var closed = await CloseAsync(counter, new() { [50_000] = 2, [10_000] = 1 }, 0);
        Assert.Equal((1, 110_000L, 0L), (closed.GetProperty("saleCount").GetInt32(), closed.GetProperty("expectedCashMillimes").GetInt64(), closed.GetProperty("cashDifferenceMillimes").GetInt64()));
        var after = await SendAsync(HttpMethod.Get, Month);
        Assert.Equal(60_000, after.GetProperty("cashMillimes").GetInt64() - before.GetProperty("cashMillimes").GetInt64());
        Assert.Equal(Money(before, "cashNotCountedMillimes"), Money(after, "cashNotCountedMillimes"));
        Assert.Equal(60_000, after.GetProperty("counters").EnumerateArray().Single(c => c.GetProperty("counterCode").GetString() == counter).GetProperty("amountMillimes").GetInt64());

        // La banque voit la même journée : vendu, et compté.
        var day = (await SendAsync(HttpMethod.Get, "/accounting/months/2026-03/reconciliation")).GetProperty("days").EnumerateArray().Single(d => d.GetProperty("day").GetString() == Iso(Today));
        Assert.True(day.GetProperty("salesMillimes").GetInt64() >= 60_000);

        // Cette ligne d'argent ne se change ni ne s'efface, même pour le propriétaire de la base.
        foreach (var order in new[] { $"UPDATE \"CounterPassSales\" SET \"AmountMillimes\" = 1 WHERE \"PassId\" = {passId}", $"DELETE FROM \"CounterPassSales\" WHERE \"PassId\" = {passId}" })
            await Assert.ThrowsAsync<PostgresException>(() => _demo.OwnerAsync(order));
    }

    private static long Money(JsonElement month, string name) => month.GetProperty("money").GetProperty(name).GetInt64();

    [Fact]
    public async Task Cpt02_AReducedFare_NeedsADocumentSeenByTheAgent_AndAMinorTheirParent()
    {
        var counter = await CounterAsync();
        var holder = await HolderAsync("2012-04-02", "Élève");
        var draft = await ChooseAsync(holder, Choice("SCOLAIRE"));
        var id = draft.GetProperty("id").GetInt64();
        await PhotoAsync(holder, Good);
        await SellAsync(counter, id, 20_000, "CARD", HttpStatusCode.Conflict, "proof_required");
        async Task<long> ProofAsync(string profile, string? validUntil = null) => (await PostAsync($"/holders/{holder}/proofs",
            new { requestId = Guid.NewGuid(), profileCode = profile, documentReference = "CERT-2026-7", issuer = "Lycée", validUntil }, HttpStatusCode.Created)).GetProperty("id").GetInt64();
        // Le document d'un autre tarif, ou d'une autre personne, ne sert à rien.
        await ChooseAsync(holder, Choice("SCOLAIRE", proofId: await ProofAsync("GRAT-HANDICAP", Iso(Today.AddDays(100)))), HttpStatusCode.BadRequest, "invalid_proof");
        var proof = await ProofAsync("SCOLAIRE");
        await ChooseAsync(await HolderAsync("2012-04-02", "Autre"), Choice("SCOLAIRE", proofId: proof), HttpStatusCode.BadRequest, "invalid_proof");
        await ChooseAsync(holder, Choice("SCOLAIRE", proofId: proof));
        await SellAsync(counter, id, 20_000, "CARD", HttpStatusCode.Conflict, "guardian_required");
        // Changer de tarif retire le document : il ne suit pas la personne vers un autre prix.
        await ChooseAsync(holder, Choice("UNIVERSITAIRE", guardian: "Salma Élève"));
        await SellAsync(counter, id, 30_000, "CARD", HttpStatusCode.Conflict, "proof_required");
        await ChooseAsync(holder, Choice("SCOLAIRE", proofId: proof, guardian: "Salma Élève"));
        await SellAsync(counter, id, 20_000, "CARD");
        var closed = await CloseAsync(counter, new() { [50_000] = 1 }, 20_000);
        Assert.Equal((50_000L, 20_000L, 0L), (closed.GetProperty("expectedCashMillimes").GetInt64(), closed.GetProperty("expectedCardMillimes").GetInt64(), closed.GetProperty("cardDifferenceMillimes").GetInt64()));

        // L'agent a vu le document : la compensation du tarif réduit compte ce titre comme justifié.
        var school = (await SendAsync(HttpMethod.Get, "/accounting/months/2026-03/compensation")).GetProperty("lines").EnumerateArray().Single(l => l.GetProperty("profileCode").GetString() == "SCOLAIRE");
        Assert.True(school.GetProperty("dueMillimes").GetInt64() >= 40_000);
    }

    [Fact]
    public async Task Cpt03_AFreeTitle_IsIssued_WithoutAnyMoney()
    {
        var counter = await CounterAsync();
        var holder = await HolderAsync("1980-01-01", "Gratuit");
        var proof = (await PostAsync($"/holders/{holder}/proofs", new { requestId = Guid.NewGuid(), profileCode = "GRAT-HANDICAP", documentReference = "H-7", validUntil = Iso(Today.AddDays(12)) }, HttpStatusCode.Created)).GetProperty("id").GetInt64();
        var id = await ReadyAsync(holder, "GRAT-HANDICAP", proof);
        await SellAsync(counter, id, 0, "CASH", HttpStatusCode.BadRequest, "invalid_method");
        var sold = await SellAsync(counter, id, 0, null);
        Assert.Equal(Iso(Today.AddDays(12)), sold.GetProperty("lastServiceDay").GetString());
        var closed = await CloseAsync(counter, new() { [50_000] = 1 }, 0);
        Assert.Equal((1, 50_000L), (closed.GetProperty("saleCount").GetInt32(), closed.GetProperty("expectedCashMillimes").GetInt64()));
    }

    [Fact]
    public async Task Cpt04_AnApplicationMadeOnline_IsPaidAtTheCounter_AndALateOnlinePaymentIsGivenBack()
    {
        var counter = await CounterAsync();
        using var visitor = AccountSessionClient.NewBrowser(_demo.Factory);
        var login = (await ReadAsync(await visitor.PostAsJsonAsync("/api/online/accounts",
            new { requestId = Guid.NewGuid(), lastName = "Internaute", firstName = "Olfa", birthDate = "1995-02-03", password = AccountSessionClient.Password }), HttpStatusCode.Created)).GetProperty("login").GetString()!;
        using var browser = await AccountSessionClient.SignInAsync(_demo.Factory, login);
        const string mine = "/api/traveller/application";
        await ReadAsync(await browser.PutAsJsonAsync(mine, new { requestId = Guid.NewGuid(), productCode = "RESEAU-30", profileCode = "CIVIL", firstServiceDay = Iso(Today), consent = true }));
        await ReadAsync(await browser.PutAsync(mine + "/photo", Body(Picture(SKColors.Orange))));
        var sent = await ReadAsync(await browser.PostAsync(mine + "/submission", null));
        await using var db = _demo.Factory.CreateDbContext();
        var id = sent.GetProperty("id").GetInt64();
        var holder = await db.SubscriptionApplications.Where(a => a.Id == id).Select(a => a.HolderId).SingleAsync();

        // Un dossier envoyé se décide dans « Demandes » : ni la caisse ni le guichet ne passent par-dessus.
        await SellAsync(counter, id, 60_000, "CASH", HttpStatusCode.Conflict, "application_not_ready");
        await ChooseAsync(holder, Choice(), HttpStatusCode.Conflict, "application_not_editable");
        await PostAsync($"/holders/{holder}/application/cancellation", null, HttpStatusCode.Conflict, "application_not_editable");
        await PostAsync($"/applications/{id}/decision", new { action = "APPROVE" });
        var page = (await ReadAsync(await browser.PostAsync(mine + "/payment", null))).GetProperty("paymentUrl").GetString()!;
        await SellAsync(counter, id, 60_000, "CASH");

        // La page de paiement restée ouverte à la maison est payée quand même : cet argent est à rendre, et un seul titre existe.
        (await browser.PostAsJsonAsync("/api/simulated-payments/" + page[(page.LastIndexOf('/') + 1)..], new { paid = true, method = "CARD" })).EnsureSuccessStatusCode();
        await ReadAsync(await browser.PostAsync(mine + "/payment/check", null));
        Assert.Equal(PaymentStatuses.ToRefund, await db.OnlinePayments.Where(p => p.ApplicationId == id).Select(p => p.Status).SingleAsync());
        Assert.Equal(1, await db.DigitalPasses.CountAsync(p => p.HolderId == holder));
    }

    [Fact]
    public async Task Cpt05_ARenewal_KeepsThePhoto_AndGivingUpErasesIt()
    {
        var counter = await CounterAsync();
        var holder = await HolderAsync("1991-01-01", "Fidèle");
        await PostAsync($"/holders/{holder}/application/photo/previous", null, HttpStatusCode.Conflict, "application_not_editable");
        var first = await ReadyAsync(holder);
        await PostAsync($"/holders/{holder}/application/photo/previous", null, HttpStatusCode.Conflict, "no_previous_photo");
        await SellAsync(counter, first, 60_000, "CASH");
        Assert.True((await SendAsync(HttpMethod.Get, $"/holders/{holder}/application")).GetProperty("previousPhoto").GetBoolean());

        await ChooseAsync(holder, Choice());
        var again = await PostAsync($"/holders/{holder}/application/photo/previous");
        Assert.Equal((JsonValueKind.Null, PhotoVerdicts.Accepted), (again.GetProperty("missing").ValueKind, again.GetProperty("photo").GetProperty("verdict").GetString()));
        var (id, photo) = (again.GetProperty("id").GetInt64(), again.GetProperty("photo").GetProperty("id").GetInt64());
        using (var picture = await (await _demo.AsAsync(Manager)).GetAsync($"{_demo.Base}/applications/{id}/files/{photo}"))
            Assert.Equal("image/jpeg", picture.Content.Headers.ContentType?.MediaType);
        Assert.Equal(ApplicationStatuses.Cancelled, (await PostAsync($"/holders/{holder}/application/cancellation")).GetProperty("status").GetString());
        await using var db = _demo.Factory.CreateDbContext();
        Assert.Null(await db.ApplicationFiles.Where(f => f.Id == photo).Select(f => f.Content).SingleAsync());
        // Celle du titre en cours reste : un contrôleur en a besoin.
        Assert.True(await db.ApplicationFiles.AnyAsync(f => f.ApplicationId == first && f.Content != null));
    }

    [Fact]
    public async Task Cpt06_OnlyTheAgentOfThisCounter_SellsThere()
    {
        var counter = await CounterAsync();
        var id = await ReadyAsync(await HolderAsync("1992-01-01", "Droits"));
        await SellAsync(counter, id, 60_000, "CASH", HttpStatusCode.Forbidden, "counter_not_assigned", Clerk);
        var inspector = await _demo.AsAsync(AccountRoles.Inspector);
        Assert.Equal(HttpStatusCode.Forbidden, (await inspector.PostAsJsonAsync($"{_demo.Base}/counters/{counter}/till/passes", new { applicationId = id, expectedAmountMillimes = 60_000, method = "CASH" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await inspector.GetAsync($"{_demo.Base}/holders/1/application")).StatusCode);
        await SendAsync(HttpMethod.Get, $"/holders/{long.MaxValue}/application", null, HttpStatusCode.NotFound, "holder_not_found");
        await using var db = _demo.Factory.CreateDbContext();
        var stranger = await db.Holders.Where(h => h.OrganizationId != _demo.Id).Select(h => (long?)h.Id).FirstOrDefaultAsync();
        if (stranger is { } other)
            await SendAsync(HttpMethod.Get, $"/holders/{other}/application", null, HttpStatusCode.NotFound, "holder_not_found");
        await SellAsync("INCONNU", id, 60_000, "CASH", HttpStatusCode.NotFound, "counter_not_found");
    }

    [Fact]
    public async Task Cpt07_SalesAndClosingAtTheSameTime_NeverLoseMoney()
    {
        var counter = await CounterAsync(0);
        var applications = new List<long>();
        for (var i = 0; i < 4; i++)
            applications.Add(await ReadyAsync(await HolderAsync("1993-01-01", "Foule" + (char)('A' + i))));
        var browser = await _demo.AsAsync(Manager);
        // Chaque vente part deux fois, et la caisse se ferme au milieu.
        var orders = new List<object>();
        foreach (var id in applications)
            orders.Add(await OrderAsync(id, 60_000, "CASH"));
        var sales = orders.Concat(orders).Select(order => browser.PostAsJsonAsync($"{_demo.Base}/counters/{counter}/till/passes", order)).ToList();
        var closing = browser.PostAsJsonAsync($"{_demo.Base}/counters/{counter}/till/closings", new { requestId = Guid.NewGuid(), pieces = new Dictionary<int, int>(), cardMillimes = 0 });
        await Task.WhenAll(sales);
        var closed = await ReadAsync(await closing, HttpStatusCode.Created);
        Assert.All(sales, s => Assert.Contains(s.Result.StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.Created, HttpStatusCode.Conflict }));
        await using var db = _demo.Factory.CreateDbContext();
        var rows = await db.CounterPassSales.Where(s => s.CounterCode == counter).ToListAsync();
        // Tout ce qui est vendu est dans la caisse fermée, une seule fois ; le reste a été refusé, sans titre.
        Assert.Equal(sales.Count(s => s.Result.StatusCode == HttpStatusCode.Created), rows.Count);
        Assert.Equal((rows.Count, rows.Sum(r => (long)r.AmountMillimes)), (closed.GetProperty("saleCount").GetInt32(), closed.GetProperty("expectedCashMillimes").GetInt64()));
        Assert.Equal(rows.Count, await db.DigitalPasses.CountAsync(p => applications.Contains(p.ApplicationId)));
    }

    [Fact]
    public async Task Cpt08_TheRevenue_CountsTitlesSoldAtTheCounterAndOnline()
    {
        async Task<(long Count, long Amount)> DigitalAsync()
        {
            var summary = await SendAsync(HttpMethod.Get, $"/sales/summary?from={Iso(Today)}&to={Iso(Today)}&untilNow=true");
            var line = summary.GetProperty("types").EnumerateArray().Single(t => t.GetProperty("type").GetString() == "DIGITAL_PASS");
            return (line.GetProperty("count").GetInt64(), line.GetProperty("amountMillimes").GetInt64());
        }
        var before = await DigitalAsync();
        await SellAsync(await CounterAsync(), await ReadyAsync(await HolderAsync("1994-01-01", "Recette")), 60_000, "CARD");
        Assert.Equal((before.Count + 1, before.Amount + 60_000), await DigitalAsync());
    }

    [Fact]
    public async Task Cpt09_APictureSentOnline_IsNotADocumentSeenByTheAgent()
    {
        var counter = await CounterAsync();
        var holder = await HolderAsync("2003-05-05", "Étudiant");
        var id = await ReadyAsync(holder, "UNIVERSITAIRE");
        await using (var db = _demo.Factory.CreateDbContext())
        {
            // Comme si le voyageur avait envoyé n'importe quelle image depuis chez lui.
            db.ApplicationFiles.Add(new ApplicationFile { OrganizationId = _demo.Id, ApplicationId = id, Kind = ApplicationFileKinds.Proof, DocumentType = ProofDocumentTypes.StudentCard, Content = [1], CreatedAt = Now });
            await db.SaveChangesAsync();
        }
        await SellAsync(counter, id, 30_000, "CASH", HttpStatusCode.Conflict, "proof_required");
        await using var after = _demo.Factory.CreateDbContext();
        Assert.False(await after.DigitalPasses.AnyAsync(p => p.ApplicationId == id));
    }

    [Fact]
    public async Task Cpt10_WhatTheAgentDidNotSee_IsNotSold()
    {
        var counter = await CounterAsync();
        var holder = await HolderAsync("1997-05-05", "Échange");
        var id = await ReadyAsync(holder);
        var order = await OrderAsync(id, 60_000, "CASH");
        // Une autre photo arrive entre le regard de l'agent et l'encaissement.
        await PhotoAsync(holder, Good);
        await PostAsync($"/counters/{counter}/till/passes", order, HttpStatusCode.Conflict, "application_changed");
        order = await OrderAsync(id, 60_000, "CASH");
        await ChooseAsync(holder, new { requestId = Guid.NewGuid(), productCode = "RESEAU-30", profileCode = "CIVIL", firstServiceDay = Iso(Today.AddDays(5)), consent = true });
        await PostAsync($"/counters/{counter}/till/passes", order, HttpStatusCode.Conflict, "application_changed");
        await SellAsync(counter, id, 60_000, "CASH");
        await using var db = _demo.Factory.CreateDbContext();
        // L'agent qui prend la photo est nommé.
        Assert.False(await db.ApplicationEvents.AnyAsync(e => e.ApplicationId == id && e.Type == ApplicationEventTypes.PhotoChecked && e.Actor == ApplicationRules.AutomaticActor));
    }

    [Fact]
    public async Task Cpt11_ADocumentOutOfDate_OpensNothing_AndACurrentOneNeverOpensTheNextYear()
    {
        var counter = await CounterAsync();
        var holder = await HolderAsync("2010-05-05", "Rentrée");
        var proof = (await PostAsync($"/holders/{holder}/proofs", new { requestId = Guid.NewGuid(), profileCode = "SCOLAIRE", documentReference = "CERT-9" }, HttpStatusCode.Created)).GetProperty("id").GetInt64();
        await ChooseAsync(holder, Choice("SCOLAIRE", "RESEAU-365", proof, "Salma"));
        var id = (await PhotoAsync(holder, Good)).GetProperty("application").GetProperty("id").GetInt64();
        await using var db = _demo.Factory.CreateDbContext();
        var last = await db.HolderProofs.Where(p => p.Id == proof).Select(p => p.LastValidDay).SingleAsync();
        try
        {
            // Le dernier jour du document, l'abonnement d'un an ne vaut plus qu'un jour : il ne saute pas à l'année suivante.
            _demo.Factory.SimulatedTime.SetUtcNow(Clock.StartOf(last).AddHours(6).ToUniversalTime());
            using var manager = await AccountSessionClient.SignInAsAsync(_demo.Factory, Manager, _demo.Id);
            Assert.Equal(Iso(last), (await ReadAsync(await manager.GetAsync($"{_demo.Base}/holders/{holder}/application"))).GetProperty("application").GetProperty("lastServiceDay").GetString());
            _demo.Factory.SimulatedTime.SetUtcNow(Clock.StartOf(last.AddDays(1)).AddHours(6).ToUniversalTime());
            using var later = await AccountSessionClient.SignInAsAsync(_demo.Factory, Manager, _demo.Id);
            await ReadAsync(await later.PostAsJsonAsync($"{_demo.Base}/counters/{counter}/till/passes", await OrderAsync(id, 200_000, "CASH")), HttpStatusCode.Conflict, "not_sold");
        }
        finally
        {
            _demo.Factory.SimulatedTime.SetUtcNow(Now);
        }
    }

    [Fact]
    public async Task Cpt12_ARetiredCounter_SellsNothing_ButItsTillIsStillCounted()
    {
        var counter = await CounterAsync();
        var id = await ReadyAsync(await HolderAsync("1996-05-05", "Retraite"));
        await _demo.OwnerAsync($"UPDATE \"Terminals\" SET \"Status\" = {(int)TerminalStatus.Revoked}, \"RevokedAt\" = now(), \"RevokedBy\" = 'TEST', \"RevocationReason\" = 'Essai' WHERE \"Code\" = '{counter}'");
        await SellAsync(counter, id, 60_000, "CASH", HttpStatusCode.Conflict, "counter_revoked");
        Assert.Equal(0, (await CloseAsync(counter, new() { [50_000] = 1 }, 0)).GetProperty("cashDifferenceMillimes").GetInt64());
        await PostAsync($"/counters/{counter}/till/openings", new { requestId = Guid.NewGuid(), floatMillimes = 0 }, HttpStatusCode.Conflict, "counter_revoked");
    }
}

/// <summary>Une société sans aucune carte : le mois se ferme avec les seuls titres numériques. Elle a sa propre base de temps, car elle avance d'un mois.</summary>
[Collection(ProfilesAndHoldersCollection.Name)]
public sealed class CardlessMonthTests : IClassFixture<OnlineSalesTests.Shop>
{
    private readonly DemoOrganization _demo;

    public CardlessMonthTests(OnlineSalesTests.Shop shop) => _demo = shop.Demo;

    [Fact]
    public async Task Cpt20_AMonthWithoutAnySignedSale_IsClosed()
    {
        await using (var db = _demo.Factory.CreateDbContext())
        {
            var holder = new Holder { OrganizationId = _demo.Id, RequestId = Guid.NewGuid(), LastName = "Seul", FirstName = "Titre", BirthDate = new DateOnly(1990, 1, 1), IdentityRevision = 1, CreatedBy = "TEST", CreatedAt = Now };
            db.Holders.Add(holder);
            await db.SaveChangesAsync();
            var application = new SubscriptionApplication
            {
                OrganizationId = _demo.Id, HolderId = holder.Id, RequestId = Guid.NewGuid(), ProductId = await db.Products.Where(p => p.OrganizationId == _demo.Id && p.Code == "RESEAU-30").Select(p => p.Id).SingleAsync(),
                ProfileId = await db.Profiles.Where(p => p.OrganizationId == _demo.Id && p.Code == "CIVIL").Select(p => p.Id).SingleAsync(), RequestedFirstDay = Today, Status = ApplicationStatuses.Issued, PriceMillimes = 60_000,
                GridVersion = 1, CreatedAt = Now
            };
            db.SubscriptionApplications.Add(application);
            await db.SaveChangesAsync();
            db.DigitalPasses.Add(new Janus.Domain.Passes.DigitalPass
            {
                OrganizationId = _demo.Id, HolderId = holder.Id, ApplicationId = application.Id, ProductCode = "RESEAU-30", ProfileCode = "CIVIL", ProfileNature = "CIVIL", Variant = "ALL_DAYS", Perimeter = "*",
                FirstServiceDay = Today, LastServiceDay = Today.AddDays(29), AmountMillimes = 60_000, GridVersion = 1, SoldOn = Today, CreatedAt = Now
            });
            await db.SaveChangesAsync();
        }
        _demo.Factory.SimulatedTime.SetUtcNow(Clock.StartOf(new DateOnly(2026, 4, 2)).AddHours(6).ToUniversalTime());
        var accountant = await _demo.AsAsync(AccountRoles.Accountant);
        var closed = await ReadAsync(await accountant.PostAsync(_demo.Base + "/accounting/months/2026-03/closing", null), HttpStatusCode.Created);
        Assert.True(closed.GetProperty("closed").GetBoolean());
        var month = await ReadAsync(await accountant.GetAsync(_demo.Base + "/accounting/months/2026-03"));
        Assert.Equal(60_000, month.GetProperty("collectedMillimes").GetInt64());
    }
}
