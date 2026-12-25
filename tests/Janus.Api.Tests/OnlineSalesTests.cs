using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Janus.Api.Features.OnlineSales;
using Janus.Api.Features.OnlineSales.Payments;
using Janus.Api.Features.OnlineSales.Photos;
using Janus.Domain.Accounts;
using Janus.Domain.OnlineSales;
using Janus.Domain.Passes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using SkiaSharp;
using static Janus.Api.Tests.DemoOrganization;

namespace Janus.Api.Tests;

/// <summary>
/// Abonnement en ligne et titre numérique (ADR-017 à ADR-019), du premier écran au contrôle dans le bus, par les vraies routes. Seule
/// l'analyse du visage est remplacée ici : la couleur de l'image d'essai dit l'avis à rendre.
/// </summary>
[Collection(ProfilesAndHoldersCollection.Name)]
public sealed class OnlineSalesTests : IClassFixture<OnlineSalesTests.Shop>
{
    private const string Clerk = AccountRoles.CounterClerk;
    internal static readonly SKColor Good = SKColors.Green, Doubtful = SKColors.Orange, Bad = SKColors.Red;
    private readonly DemoOrganization _demo;

    public OnlineSalesTests(Shop shop) => _demo = shop.Demo;

    /// <summary>Société de démonstration dont l'analyse de photo obéit au test.</summary>
    public sealed class Shop : IAsyncLifetime
    {
        public DemoOrganization Demo { get; } = new() { WithActivity = false };

        public Task InitializeAsync()
        {
            Demo.Factory.ExtraServices = services => services.Replace(ServiceDescriptor.Singleton<IPhotoAnalyzer, ColorAnalyzer>());
            return Demo.InitializeAsync();
        }

        public Task DisposeAsync() => Demo.DisposeAsync();
    }

    private sealed class ColorAnalyzer : IPhotoAnalyzer
    {
        public Task<AnalyzedPhoto?> AnalyzeAsync(byte[] content, CancellationToken cancellationToken)
        {
            using var image = ImageRewriter.Decode(content, 640);
            if (image is null)
                return Task.FromResult<AnalyzedPhoto?>(null);
            var color = image.GetPixel(5, 5);
            var assessment = color.Red < 100 ? new PhotoAssessment(PhotoVerdicts.Accepted, [])
                : color.Green > 100 ? new PhotoAssessment(PhotoVerdicts.ToReview, [PhotoIssues.UnclearFace])
                : new PhotoAssessment(PhotoVerdicts.Refused, [PhotoIssues.NoFace]);
            return Task.FromResult<AnalyzedPhoto?>(new AnalyzedPhoto(assessment, assessment.Verdict == PhotoVerdicts.Refused ? null : ImageRewriter.Encode(image)));
        }
    }

    internal static byte[] Picture(SKColor color, SKEncodedImageFormat format = SKEncodedImageFormat.Jpeg)
    {
        using var bitmap = new SKBitmap(320, 400);
        bitmap.Erase(color);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, 90);
        return data.ToArray();
    }

    internal static ByteArrayContent Body(byte[] content) => new(content) { Headers = { ContentType = new MediaTypeHeaderValue("image/jpeg") } };

    private static string Text(JsonElement json, string name) => json.GetProperty(name).GetString()!;

    private static object Choice(string profile = "CIVIL", string product = "RESEAU-30", DateOnly? first = null, string? guardian = null, bool consent = true) =>
        new { requestId = Guid.NewGuid(), productCode = product, profileCode = profile, firstServiceDay = Iso(first ?? Today), guardianName = guardian, consent };

    /// <summary>S'inscrit par la vraie route et ouvre sa session.</summary>
    private async Task<(HttpClient Browser, string Login)> SignUpAsync(string birthDate = "1996-05-20", string lastName = "Trabelsi")
    {
        using var visitor = AccountSessionClient.NewBrowser(_demo.Factory);
        var created = await ReadAsync(await visitor.PostAsJsonAsync("/api/online/accounts",
            new { requestId = Guid.NewGuid(), lastName, firstName = "Sami", birthDate, password = AccountSessionClient.Password }), HttpStatusCode.Created);
        var login = Text(created, "login");
        return (await AccountSessionClient.SignInAsync(_demo.Factory, login), login);
    }

    private static async Task<JsonElement> PutAsync(HttpClient browser, object body, HttpStatusCode expected = HttpStatusCode.OK, string? error = null) =>
        await ReadAsync(await browser.PutAsJsonAsync("/api/traveller/application", body), expected, error);

    private static async Task<JsonElement> PhotoAsync(HttpClient browser, SKColor color, HttpStatusCode expected = HttpStatusCode.OK, string? error = null) =>
        await ReadAsync(await browser.PutAsync("/api/traveller/application/photo", Body(Picture(color))), expected, error);

    private static async Task<JsonElement> PostAsync(HttpClient browser, string step, HttpStatusCode expected = HttpStatusCode.OK, string? error = null) =>
        await ReadAsync(await browser.PostAsync("/api/traveller/application" + step, null), expected, error);

    private static async Task<string> PayAsync(HttpClient browser, bool paid = true, string method = OnlinePaymentMethods.Mobile)
    {
        var url = Text(await PostAsync(browser, "/payment"), "paymentUrl");
        var id = url[(url.LastIndexOf('/') + 1)..];
        (await browser.PostAsJsonAsync($"/api/simulated-payments/{id}", new { paid, method })).EnsureSuccessStatusCode();
        return id;
    }

    /// <summary>Adulte au plein tarif, du premier écran au titre payé. Rend son navigateur, son identifiant et le numéro du titre.</summary>
    private async Task<(HttpClient Browser, string Login, long PassId)> BuyAsync()
    {
        var (browser, login) = await SignUpAsync();
        await PutAsync(browser, Choice());
        await PhotoAsync(browser, Good);
        await PostAsync(browser, "/submission");
        await PayAsync(browser);
        var done = await PostAsync(browser, "/payment/check");
        Assert.Equal(ApplicationStatuses.Issued, Text(done, "status"));
        return (browser, login, done.GetProperty("passId").GetInt64());
    }

    private async Task<TestPhone> PhoneOfAsync(string login)
    {
        var phone = new TestPhone(_demo.Factory);
        (await phone.SignInAsync(login, SessionClients.Traveller)).EnsureSuccessStatusCode();
        return phone;
    }

    // ------------------------------------------------------------------ inscription et dossier

    [Fact]
    public async Task Onl01_AnAdultAtFullFare_BuysWithoutAnyAgent()
    {
        using var visitor = AccountSessionClient.NewBrowser(_demo.Factory);
        var catalog = await ReadAsync(await visitor.GetAsync("/api/online/catalog"));
        Assert.True(catalog.GetProperty("simulatedPayment").GetBoolean());
        Assert.NotEmpty(catalog.GetProperty("catalog").GetProperty("products").EnumerateArray());

        var (browser, _) = await SignUpAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await browser.GetAsync("/api/traveller/application")).StatusCode);
        await PutAsync(browser, Choice(consent: false), HttpStatusCode.BadRequest, "consent_required");
        var draft = await PutAsync(browser, Choice());
        Assert.Equal((ApplicationStatuses.Draft, "photo_required"), (Text(draft, "status"), Text(draft, "missing")));
        await PostAsync(browser, "/submission", HttpStatusCode.Conflict, "photo_required");
        await PostAsync(browser, "/payment", HttpStatusCode.Conflict, "nothing_to_pay");

        await PhotoAsync(browser, Good);
        var approved = await PostAsync(browser, "/submission");
        Assert.Equal(ApplicationStatuses.Approved, Text(approved, "status"));
        var price = approved.GetProperty("priceMillimes").GetInt32();
        Assert.True(price > 0);

        await PayAsync(browser);
        var issued = await PostAsync(browser, "/payment/check");
        Assert.Equal((ApplicationStatuses.Issued, PaymentStatuses.Paid), (Text(issued, "status"), Text(issued, "paymentStatus")));
        Assert.Equal((Iso(Today), Iso(Today.AddDays(29))), (Text(issued, "firstServiceDay"), Text(issued, "lastServiceDay")));

        // La photo reste avec le titre ; le voyageur la revoit, réécrite.
        using var photo = await browser.GetAsync("/api/traveller/application/photo");
        Assert.Equal("image/jpeg", photo.Content.Headers.ContentType?.MediaType);
        Assert.True(photo.Headers.CacheControl?.NoStore);

        // Et l'argent entre dans le même mois que celui des guichets.
        var month = await ReadAsync(await (await _demo.AsAsync(AccountRoles.Accountant)).GetAsync(_demo.Base + "/accounting/months/2026-03"));
        Assert.Contains(month.GetProperty("counters").EnumerateArray(), c => Text(c, "counterCode") == "EN-LIGNE" && c.GetProperty("amountMillimes").GetInt64() >= price);
        Assert.Equal(month.GetProperty("collectedMillimes").GetInt64(), month.GetProperty("counters").EnumerateArray().Sum(c => c.GetProperty("amountMillimes").GetInt64()));
        var entries = await ReadAsync(await (await _demo.AsAsync(AccountRoles.Accountant)).GetAsync(_demo.Base + "/accounting/months/2026-03/entries"));
        Assert.Equal(entries.GetProperty("debitMillimes").GetInt64(), entries.GetProperty("creditMillimes").GetInt64());
    }

    [Fact]
    public async Task Onl02_AReducedFare_WaitsForAnAgent_AndTheDocumentIsErasedOnceDecided()
    {
        var (browser, _) = await SignUpAsync("2005-02-10");
        await PutAsync(browser, Choice("UNIVERSITAIRE"));
        await PhotoAsync(browser, Good);
        await PostAsync(browser, "/submission", HttpStatusCode.Conflict, "proof_required");
        await ReadAsync(await browser.PostAsync("/api/traveller/application/proofs?documentType=MILITARY_CARD", Body(Picture(Good))), HttpStatusCode.BadRequest, "invalid_document_type");
        var filed = await ReadAsync(await browser.PostAsync("/api/traveller/application/proofs?documentType=STUDENT_CARD", Body(Picture(SKColors.Navy, SKEncodedImageFormat.Png))));
        var proofId = filed.GetProperty("proofs")[0].GetProperty("id").GetInt64();
        var sent = await PostAsync(browser, "/submission");
        Assert.Equal(ApplicationStatuses.Submitted, Text(sent, "status"));
        var id = sent.GetProperty("id").GetInt64();
        await PutAsync(browser, Choice(), HttpStatusCode.Conflict, "application_not_editable");

        var clerk = await _demo.AsAsync(Clerk);
        var waiting = await ReadAsync(await clerk.GetAsync(_demo.Base + "/applications?status=SUBMITTED"));
        Assert.Contains(waiting.GetProperty("items").EnumerateArray(), a => a.GetProperty("id").GetInt64() == id);
        using (var document = await clerk.GetAsync($"{_demo.Base}/applications/{id}/files/{proofId}"))
            Assert.Equal("image/jpeg", document.Content.Headers.ContentType?.MediaType);

        // Une correction rouvre le dossier ; un accord demande la référence lue sur le document.
        var decision = $"{_demo.Base}/applications/{id}/decision";
        await ReadAsync(await clerk.PostAsJsonAsync(decision, new { action = "FIX" }), HttpStatusCode.BadRequest, "invalid_reason");
        await ReadAsync(await clerk.PostAsJsonAsync(decision, new { action = "FIX", reason = "PHOTO_UNUSABLE" }));
        var toFix = await ReadAsync(await browser.GetAsync("/api/traveller/application"));
        Assert.Equal((ApplicationStatuses.ToFix, "PHOTO_UNUSABLE", "photo_required"), (Text(toFix, "status"), Text(toFix, "decisionReason"), Text(toFix, "missing")));
        await PhotoAsync(browser, Doubtful);
        await PostAsync(browser, "/submission");
        await ReadAsync(await clerk.PostAsJsonAsync(decision, new { action = "APPROVE" }), HttpStatusCode.BadRequest, "invalid_document_reference");
        var review = await ReadAsync(await clerk.PostAsJsonAsync(decision, new { action = "APPROVE", documentReference = "ETU-2026/118", issuer = "ESPRIT" }));
        Assert.Equal(ApplicationStatuses.Approved, Text(review.GetProperty("application"), "status"));
        Assert.Contains(review.GetProperty("events").EnumerateArray(), e => Text(e, "type") == ApplicationEventTypes.FileViewed && Text(e, "detail") == "STUDENT_CARD");

        // ADR-019, décision 9 : le document n'existe plus, ni pour l'agent, ni dans la base.
        Assert.Equal(HttpStatusCode.NotFound, (await clerk.GetAsync($"{_demo.Base}/applications/{id}/files/{proofId}")).StatusCode);
        await using var db = _demo.Factory.CreateDbContext();
        Assert.Null(await db.ApplicationFiles.Where(f => f.Id == proofId).Select(f => f.Content).SingleAsync());
        Assert.Equal("ETU-2026/118", await db.HolderProofs.Where(p => db.SubscriptionApplications.Any(a => a.Id == id && a.ProofId == p.Id)).Select(p => p.DocumentReference).SingleAsync());

        // Le document se révèle faux après l'accord : retiré, il n'ouvre plus le tarif, et l'accord se reprend tant que rien n'est payé.
        Assert.Equal(JsonValueKind.String, (await ReadAsync(await browser.GetAsync("/api/traveller/application"))).GetProperty("lastServiceDay").ValueKind);
        var proof = await db.SubscriptionApplications.Where(a => a.Id == id).Select(a => new { a.HolderId, a.ProofId }).SingleAsync();
        (await clerk.PostAsJsonAsync($"{_demo.Base}/holders/{proof.HolderId}/proofs/{proof.ProofId}/withdrawal", new { reasonCode = "DOCUMENT_INVALID" })).EnsureSuccessStatusCode();
        await PostAsync(browser, "/payment", HttpStatusCode.Conflict, "period_not_possible");
        await ReadAsync(await clerk.PostAsJsonAsync(decision, new { action = "FIX", reason = "DUPLICATE" }), HttpStatusCode.Conflict, "application_not_waiting");
        var refused = await ReadAsync(await clerk.PostAsJsonAsync(decision, new { action = "REJECT", reason = "SUSPECTED_FORGERY" }));
        Assert.Equal(ApplicationStatuses.Rejected, Text(refused.GetProperty("application"), "status"));
        await ReadAsync(await clerk.PostAsJsonAsync(decision, new { action = "REJECT", reason = "DUPLICATE" }), HttpStatusCode.Conflict, "application_not_waiting");
    }

    [Fact]
    public async Task Onl03_AFreeFare_IsIssuedWithoutPayment_AndNeverSaysWhy()
    {
        var (browser, _) = await SignUpAsync("1988-01-01");
        await PutAsync(browser, Choice("GRAT-HANDICAP"));
        await PhotoAsync(browser, Good);
        await ReadAsync(await browser.PostAsync("/api/traveller/application/proofs?documentType=DISABILITY_CARD", Body(Picture(Good))));
        var id = (await PostAsync(browser, "/submission")).GetProperty("id").GetInt64();
        var clerk = await _demo.AsAsync(Clerk);
        var review = await ReadAsync(await clerk.PostAsJsonAsync($"{_demo.Base}/applications/{id}/decision",
            new { action = "APPROVE", documentReference = "H-2207", validUntil = Iso(Today.AddDays(10)) }));
        var application = review.GetProperty("application");
        Assert.Equal((ApplicationStatuses.Issued, 0), (Text(application, "status"), application.GetProperty("priceMillimes").GetInt32()));
        // La fin du document raccourcit l'abonnement.
        Assert.Equal(Iso(Today.AddDays(10)), Text(application, "lastServiceDay"));

        var paper = await ReadAsync(await clerk.PostAsync($"{_demo.Base}/passes/{application.GetProperty("passId").GetInt64()}/paper", null));
        Assert.Contains("|F|", Text(paper, "ticket"), StringComparison.Ordinal);
        Assert.DoesNotContain("HANDICAP", Text(paper, "ticket"), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Trabelsi", Text(paper, "ticket"), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Onl04_AMinor_NeedsAGuardian_AndAlwaysAnAgent()
    {
        var (browser, _) = await SignUpAsync(Iso(Today.AddYears(-18).AddDays(1)));
        await PutAsync(browser, Choice());
        await PhotoAsync(browser, Good);
        await PostAsync(browser, "/submission", HttpStatusCode.Conflict, "guardian_required");
        await PutAsync(browser, Choice(guardian: "Leila Trabelsi"));
        Assert.Equal(ApplicationStatuses.Submitted, Text(await PostAsync(browser, "/submission"), "status"));
    }

    [Fact]
    public async Task Onl05_ARefusedPhoto_IsNotKept_AndTriesAreLimited()
    {
        var (browser, login) = await SignUpAsync();
        await PutAsync(browser, Choice());
        await ReadAsync(await browser.PutAsync("/api/traveller/application/photo", Body("<svg onload=alert(1)>"u8.ToArray())), HttpStatusCode.BadRequest, "invalid_image");
        await PhotoAsync(browser, Good);
        for (var i = 1; i < ApplicationRules.MaxPhotosPerDay; i++)
        {
            var refused = await PhotoAsync(browser, Bad);
            Assert.Equal(PhotoVerdicts.Refused, Text(refused, "verdict"));
            // La bonne photo d'avant reste en place.
            Assert.Equal(PhotoVerdicts.Accepted, Text(refused.GetProperty("application").GetProperty("photo"), "verdict"));
        }
        await PhotoAsync(browser, Good, HttpStatusCode.TooManyRequests, "too_many_photos");
        await using var db = _demo.Factory.CreateDbContext();
        var holderId = await db.Accounts.Where(a => a.Login == login).Select(a => a.HolderId).SingleAsync();
        var files = await db.ApplicationFiles.AsNoTracking().Where(f => db.SubscriptionApplications.Any(a => a.Id == f.ApplicationId && a.HolderId == holderId)).ToListAsync();
        Assert.Equal((ApplicationRules.MaxPhotosPerDay, 1), (files.Count, files.Count(f => f.Content is not null)));

        // L'image gardée est chiffrée, et liée à son dossier.
        var kept = files.Single(f => f.Content is not null);
        var protector = _demo.Factory.Services.GetRequiredService<FileProtector>();
        Assert.Equal([0xFF, 0xD8], protector.Unprotect(kept.Content, kept.ApplicationId)![..2]);
        Assert.Null(protector.Unprotect(kept.Content, kept.ApplicationId + 1));
        Assert.Equal("23000", (await Assert.ThrowsAsync<PostgresException>(() => _demo.OwnerAsync($"UPDATE \"ApplicationFiles\" SET \"Content\" = 'x' WHERE \"Id\" = {kept.Id}"))).SqlState);

        await PostAsync(browser, "/cancellation");
        Assert.False(await db.ApplicationFiles.AnyAsync(f => f.ApplicationId == kept.ApplicationId && f.Content != null));
        // Un dossier fermé laisse place au suivant.
        Assert.Equal(ApplicationStatuses.Draft, Text(await PutAsync(browser, Choice()), "status"));
    }

    [Fact]
    public async Task Onl06_OnlyOneApplicationIsOpen_EvenWhenTwoRequestsArriveTogether()
    {
        var (browser, login) = await SignUpAsync();
        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => browser.PutAsJsonAsync("/api/traveller/application", Choice())));
        await using var db = _demo.Factory.CreateDbContext();
        Assert.Equal(1, await db.SubscriptionApplications.CountAsync(a => db.Accounts.Any(x => x.Login == login && x.HolderId == a.HolderId)));
    }

    // ------------------------------------------------------------------ paiement

    [Fact]
    public async Task Onl07_ARefusedPayment_CanBeRetried_AndAPaidOneIssuesOnce()
    {
        var (browser, login) = await SignUpAsync();
        await PutAsync(browser, Choice());
        await PhotoAsync(browser, Good);
        await PostAsync(browser, "/submission");
        await PayAsync(browser, paid: false);
        var failed = await PostAsync(browser, "/payment/check");
        Assert.Equal((ApplicationStatuses.Approved, PaymentStatuses.Failed), (Text(failed, "status"), Text(failed, "paymentStatus")));

        // Tant qu'une page est ouverte, la redemander rend la même : pas de double paiement.
        var first = Text(await PostAsync(browser, "/payment"), "paymentUrl");
        Assert.Equal(first, Text(await PostAsync(browser, "/payment"), "paymentUrl"));
        await PayAsync(browser);
        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => browser.PostAsync("/api/traveller/application/payment/check", null)));
        await using var db = _demo.Factory.CreateDbContext();
        var holderId = await db.Accounts.Where(a => a.Login == login).Select(a => a.HolderId).SingleAsync();
        Assert.Equal(1, await db.DigitalPasses.CountAsync(p => p.HolderId == holderId));
        var paidId = await db.OnlinePayments.Where(p => p.Status == PaymentStatuses.Paid && db.SubscriptionApplications.Any(a => a.Id == p.ApplicationId && a.HolderId == holderId)).Select(p => p.Id).SingleAsync();
        Assert.Equal("23000", (await Assert.ThrowsAsync<PostgresException>(() => _demo.OwnerAsync($"UPDATE \"OnlinePayments\" SET \"Status\" = 'PENDING' WHERE \"Id\" = {paidId}"))).SqlState);
    }

    [Fact]
    public async Task Onl08_MoneyForACancelledApplication_IsMarkedToRefund_ByTheBackgroundTask()
    {
        var (browser, login) = await SignUpAsync();
        await PutAsync(browser, Choice());
        await PhotoAsync(browser, Good);
        await PostAsync(browser, "/submission");
        await PayAsync(browser);
        await PostAsync(browser, "/cancellation");
        await using var db = _demo.Factory.CreateDbContext();
        var holderId = await db.Accounts.Where(a => a.Login == login).Select(a => a.HolderId).SingleAsync();
        var payment = await db.OnlinePayments.AsNoTracking().SingleAsync(p => db.SubscriptionApplications.Any(a => a.Id == p.ApplicationId && a.HolderId == holderId));
        Assert.Equal(PaymentStatuses.Pending, payment.Status);
        await using (var scope = _demo.Factory.Services.CreateAsyncScope())
            Assert.Equal(PaymentStatuses.ToRefund, await scope.ServiceProvider.GetRequiredService<PaymentSettlement>().SettleAsync(payment.Id, CancellationToken.None));
        Assert.False(await db.DigitalPasses.AnyAsync(p => p.HolderId == holderId));
        var list = await ReadAsync(await (await _demo.AsAsync(Clerk)).GetAsync(_demo.Base + "/applications"));
        Assert.True(list.GetProperty("toRefund").GetInt32() >= 1);

        // Un agent rend l'argent chez le prestataire, puis le note : une seule fois, avec son nom.
        var clerk = await _demo.AsAsync(Clerk);
        var toRefund = await ReadAsync(await clerk.GetAsync(_demo.Base + "/applications?toRefund=true"));
        Assert.Contains(toRefund.GetProperty("items").EnumerateArray(), a => a.GetProperty("id").GetInt64() == payment.ApplicationId);
        var refund = $"{_demo.Base}/applications/{payment.ApplicationId}/payments/{payment.Id}/refund";
        var refunded = (await ReadAsync(await clerk.PostAsync(refund, null))).GetProperty("payments")[0];
        Assert.Equal((PaymentStatuses.Refunded, false), (Text(refunded, "status"), string.IsNullOrEmpty(Text(refunded, "refundedBy"))));
        await ReadAsync(await clerk.PostAsync(refund, null), HttpStatusCode.Conflict, "payment_not_to_refund");
        Assert.Equal("23000", (await Assert.ThrowsAsync<PostgresException>(() => _demo.OwnerAsync($"UPDATE \"OnlinePayments\" SET \"Status\" = 'TO_REFUND' WHERE \"Id\" = {payment.Id}"))).SqlState);
    }

    [Fact]
    public async Task Onl08b_WhatIsForgotten_IsClosedAndErased_WithoutStoppingTheRest()
    {
        var (browser, login) = await SignUpAsync();
        await PutAsync(browser, Choice());
        await PhotoAsync(browser, Good);
        await PostAsync(browser, "/submission");
        await PostAsync(browser, "/payment");
        var (_, unused) = await SignUpAsync(lastName: "Jamais");
        await using var db = _demo.Factory.CreateDbContext();
        var (buyer, robot) = (await db.Accounts.Where(a => a.Login == login).Select(a => a.HolderId).SingleAsync(), await db.Accounts.Where(a => a.Login == unused).Select(a => a.HolderId).SingleAsync());
        var application = await db.SubscriptionApplications.Where(a => a.HolderId == buyer).Select(a => a.Id).SingleAsync();
        // Une page abandonnée depuis deux jours, et une inscription sans suite depuis huit.
        await _demo.OwnerAsync($"UPDATE \"OnlinePayments\" SET \"CreatedAt\" = \"CreatedAt\" - INTERVAL '2 days', \"ExpiresAt\" = \"ExpiresAt\" - INTERVAL '2 days' WHERE \"ApplicationId\" = {application}");
        await _demo.OwnerAsync($"ALTER TABLE \"Holders\" DISABLE TRIGGER USER; UPDATE \"Holders\" SET \"CreatedAt\" = \"CreatedAt\" - INTERVAL '8 days' WHERE \"Id\" IN ({buyer}, {robot}); ALTER TABLE \"Holders\" ENABLE TRIGGER USER");

        await _demo.Factory.Services.GetRequiredService<OnlineSalesMaintenance>().RunAsync(CancellationToken.None);
        Assert.Equal(PaymentStatuses.Failed, await db.OnlinePayments.Where(p => p.ApplicationId == application).Select(p => p.Status).SingleAsync());
        Assert.Equal(ApplicationStatuses.Approved, await db.SubscriptionApplications.Where(a => a.Id == application).Select(a => a.Status).SingleAsync());
        Assert.Equal((false, true), (await db.Holders.Where(h => h.Id == buyer).Select(h => h.ErasedAt != null).SingleAsync(), await db.Holders.Where(h => h.Id == robot).Select(h => h.ErasedAt != null).SingleAsync()));
    }

    [Fact]
    public async Task Onl08c_ALostSignUpAnswer_IsGivenAgain_OnlyToTheSamePassword()
    {
        using var visitor = AccountSessionClient.NewBrowser(_demo.Factory);
        var requestId = Guid.NewGuid();
        object Request(string password) => new { requestId, lastName = "Ayari", firstName = "Nour", birthDate = "1990-01-01", password };
        var first = Text(await ReadAsync(await visitor.PostAsJsonAsync("/api/online/accounts", Request(AccountSessionClient.Password)), HttpStatusCode.Created), "login");
        Assert.Equal(first, Text(await ReadAsync(await visitor.PostAsJsonAsync("/api/online/accounts", Request(AccountSessionClient.Password))), "login"));
        await ReadAsync(await visitor.PostAsJsonAsync("/api/online/accounts", Request("une autre phrase de passe")), HttpStatusCode.Conflict, "already_registered");
    }

    // ------------------------------------------------------------------ titre numérique

    [Fact]
    public async Task Onl09_ThePass_IsSignedForOnePhone_AndCheckedInTheBus()
    {
        var (browser, login, passId) = await BuyAsync();
        using var phone = await PhoneOfAsync(login);
        var ticket = Text(await ReadAsync(await phone.Http.PostAsync($"/api/traveller/passes/{passId}/phone", null)), "ticket");
        Assert.Equal(HttpStatusCode.Conflict, (await browser.PostAsync($"/api/traveller/passes/{passId}/phone", null)).StatusCode);
        var pass = (await ReadAsync(await phone.Http.GetAsync("/api/traveller/passes"))).EnumerateArray().Single();
        Assert.True(pass.GetProperty("onThisPhone").GetBoolean());

        using var inspector = await TestPhone.OfAsync(_demo.Factory, AccountRoles.Inspector, _demo.Id);
        async Task<JsonElement> CheckAsync(string code, string line = "4", string section = "BARDO") =>
            await ReadAsync(await inspector.Http.PostAsJsonAsync("/api/inspection/pass-checks", new { requestId = Guid.NewGuid(), code, lineCode = line, sectionCode = section }));

        var now = _demo.Factory.SimulatedTime.GetUtcNow();
        var valid = await CheckAsync(phone.PresentPass(ticket, now));
        Assert.Equal((PassReasons.Valid, "Sami T.", 1996), (Text(valid, "reason"), Text(valid, "displayName"), valid.GetProperty("birthYear").GetInt32()));
        Assert.Equal(PassReasons.Stale, Text(await CheckAsync(phone.PresentPass(ticket, now.AddMinutes(-2))), "reason"));
        Assert.Equal(PassReasons.WrongDevice, Text(await CheckAsync(ticket), "reason"));
        using (var other = new TestPhone(_demo.Factory))
            Assert.Equal(PassReasons.WrongDevice, Text(await CheckAsync(other.PresentPass(ticket, now)), "reason"));
        var forged = await CheckAsync(phone.PresentPass(ticket.Replace("|Sami T.|", "|Ali T.|", StringComparison.Ordinal), now));
        Assert.Equal(PassReasons.Forged, Text(forged, "reason"));
        Assert.Equal(JsonValueKind.Null, forged.GetProperty("displayName").ValueKind);
        Assert.Equal(PassReasons.Unreadable, Text(await CheckAsync("https://example.com/promo"), "reason"));

        // La photo s'ouvre pour ce contrôle, par ce contrôleur, pendant quelques minutes.
        var photo = $"/api/inspection/pass-checks/{valid.GetProperty("id").GetInt64()}/photo";
        Assert.Equal(HttpStatusCode.OK, (await inspector.Http.GetAsync(photo)).StatusCode);
        using var colleague = await TestPhone.OfAsync(_demo.Factory, AccountRoles.Inspector, _demo.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await colleague.Http.GetAsync(photo)).StatusCode);

        // Le même titre sur un second téléphone : le premier entre dans la liste des supports bloqués.
        using var second = await PhoneOfAsync(login);
        await ReadAsync(await second.Http.PostAsync($"/api/traveller/passes/{passId}/phone", null), HttpStatusCode.Conflict, "pass_elsewhere");
        var moved = Text(await ReadAsync(await second.Http.PostAsync($"/api/traveller/passes/{passId}/phone?take=true", null)), "ticket");
        Assert.True((await ReadAsync(await phone.Http.GetAsync("/api/traveller/passes")))[0].GetProperty("mustTake").GetBoolean());
        Assert.Equal(PassReasons.Blocked, Text(await CheckAsync(phone.PresentPass(ticket, now)), "reason"));
        Assert.Equal(PassReasons.Valid, Text(await CheckAsync(second.PresentPass(moved, now)), "reason"));
        var material = await ReadAsync(await inspector.Http.GetAsync("/api/inspection/pass-material"));
        Assert.Contains(material.GetProperty("blocked").EnumerateArray(), b => b.GetString() == ticket.Split('|')[2]);

        // Le téléphone décide pareil, sans réseau, avec ce que le serveur lui a donné.
        var offline = new PassInspectionMaterial(Text(material, "organizationCode"), [.. material.GetProperty("keys").EnumerateArray().Select(k => k.GetString()!)],
            material.GetProperty("blocked").EnumerateArray().Select(b => b.GetString()!).ToHashSet(), Domain.Subscriptions.HolidayCalendar.Empty, Clock);
        Assert.Equal(PassReasons.Valid, PassInspection.Decide(second.PresentPass(moved, now), offline, "4", "BARDO", now).Reason);

        // Ces contrôles comptent dans la journée, au même titre que ceux des cartes, et portent un constat.
        var day = await ReadAsync(await inspector.Http.GetAsync("/api/inspection/checks"));
        Assert.Equal((8, 2), (day.GetProperty("checked").GetInt32(), day.GetProperty("accepted").GetInt32()));
        Assert.Equal(passId, day.GetProperty("items")[0].GetProperty("passId").GetInt64());
        var (accepted, refused) = (valid.GetProperty("id").GetInt64(), forged.GetProperty("id").GetInt64());
        Task<HttpResponseMessage> ReportAsync(object report) => inspector.Http.PostAsJsonAsync("/api/inspection/reports", report);
        await ReadAsync(await ReportAsync(new { requestId = Guid.NewGuid(), passCheckId = accepted, kind = "NO_VALID_TICKET" }), HttpStatusCode.Conflict, "check_was_accepted");
        await ReadAsync(await ReportAsync(new { requestId = Guid.NewGuid(), checkId = refused, passCheckId = refused, kind = "NO_VALID_TICKET" }), HttpStatusCode.NotFound, "check_not_found");
        var report = new { requestId = Guid.NewGuid(), passCheckId = refused, kind = "NO_VALID_TICKET" };
        Assert.Equal(HttpStatusCode.Created, (await ReportAsync(report)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ReportAsync(report)).StatusCode);
        await ReadAsync(await ReportAsync(new { requestId = Guid.NewGuid(), passCheckId = refused, kind = "OTHER_PERSON" }), HttpStatusCode.Conflict, "check_already_reported");
        var manager = await _demo.AsAsync(AccountRoles.Manager);
        var reported = (await ReadAsync(await manager.GetAsync(_demo.Base + "/field/reports"))).GetProperty("items").EnumerateArray().First().GetProperty("check");
        Assert.Equal((0, PassReasons.Forged), (reported.GetProperty("passId").GetInt64(), Text(reported, "reason")));
        Assert.InRange((await ReadAsync(await manager.GetAsync(_demo.Base + "/journal/pass-inspections"))).GetProperty("items").GetArrayLength(), 8, 100);

        // Trois changements au plus : ensuite, un guichet.
        for (var i = 0; i < PassCredentialRules.MaxDeviceChanges - 1; i++)
        {
            using var next = await PhoneOfAsync(login);
            (await next.Http.PostAsync($"/api/traveller/passes/{passId}/phone?take=true", null)).EnsureSuccessStatusCode();
        }
        using var last = await PhoneOfAsync(login);
        await ReadAsync(await last.Http.PostAsync($"/api/traveller/passes/{passId}/phone?take=true", null), HttpStatusCode.Conflict, "too_many_phones");
    }

    [Fact]
    public async Task Onl09b_ALostPhone_IsSignedOut_AndNeverTakesThePassBack()
    {
        var (browser, login, passId) = await BuyAsync();
        using var lost = await PhoneOfAsync(login);
        (await lost.Http.PostAsync($"/api/traveller/passes/{passId}/phone", null)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsync($"/api/traveller/passes/{passId}/release", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await lost.Http.GetAsync("/api/traveller/passes")).StatusCode);
        // Le navigateur, lui, reste connecté. Une personne qui se reconnecte sur ce téléphone doit demander le titre.
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/api/traveller/passes")).StatusCode);
        (await lost.SignInAsync(login, SessionClients.Traveller)).EnsureSuccessStatusCode();
        await ReadAsync(await lost.Http.PostAsync($"/api/traveller/passes/{passId}/phone", null), HttpStatusCode.Conflict, "pass_elsewhere");
        Assert.Equal(HttpStatusCode.OK, (await lost.Http.PostAsync($"/api/traveller/passes/{passId}/phone?take=true", null)).StatusCode);
    }

    [Fact]
    public async Task Onl10_ABlockedPass_StopsWorkingEverywhere_AndPaperReplacesPaper()
    {
        var (_, login, passId) = await BuyAsync();
        var clerk = await _demo.AsAsync(Clerk);
        using var inspector = await TestPhone.OfAsync(_demo.Factory, AccountRoles.Inspector, _demo.Id);
        async Task<string> CheckAsync(string code) =>
            Text(await ReadAsync(await inspector.Http.PostAsJsonAsync("/api/inspection/pass-checks", new { requestId = Guid.NewGuid(), code, lineCode = "4", sectionCode = "BARDO" })), "reason");
        async Task<string> PrintAsync() => Text(await ReadAsync(await clerk.PostAsync($"{_demo.Base}/passes/{passId}/paper", null)), "ticket");

        var sheet = await PrintAsync();
        Assert.Equal(PassReasons.Valid, await CheckAsync(sheet));
        var newSheet = await PrintAsync();
        Assert.Equal((PassReasons.Blocked, PassReasons.Valid), (await CheckAsync(sheet), await CheckAsync(newSheet)));

        await ReadAsync(await clerk.PostAsJsonAsync($"{_demo.Base}/passes/{passId}/block", new { reason = "" }), HttpStatusCode.BadRequest, "invalid_reason");
        Assert.Equal(HttpStatusCode.NoContent, (await clerk.PostAsJsonAsync($"{_demo.Base}/passes/{passId}/block", new { reason = "Photo d'une autre personne" })).StatusCode);
        Assert.Equal(PassReasons.Blocked, await CheckAsync(newSheet));
        using var phone = await PhoneOfAsync(login);
        await ReadAsync(await phone.Http.PostAsync($"/api/traveller/passes/{passId}/phone", null), HttpStatusCode.Conflict, "pass_blocked");
        await ReadAsync(await clerk.PostAsync($"{_demo.Base}/passes/{passId}/paper", null), HttpStatusCode.Conflict, "pass_not_usable");
    }

    [Fact]
    public async Task Onl11_Boardings_AreCountedOnce_ForTheRightBus()
    {
        var (_, login, passId) = await BuyAsync();
        var manager = await _demo.AsAsync(AccountRoles.Manager);
        var bus = "BUS-" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var added = await ReadAsync(await manager.PostAsJsonAsync(_demo.Base + "/vehicles", new { code = bus, lineCode = "4" }), HttpStatusCode.Created);
        Assert.Equal($"JV1|{_demo.Code}|{bus}", Text(added, "sticker"));
        await ReadAsync(await manager.PostAsJsonAsync(_demo.Base + "/vehicles", new { code = bus }), HttpStatusCode.Conflict, "vehicle_exists");
        await ReadAsync(await manager.PostAsJsonAsync(_demo.Base + "/vehicles", new { code = "X1", lineCode = "NULLE-PART" }), HttpStatusCode.BadRequest, "line_not_found");

        using var phone = await PhoneOfAsync(login);
        var now = _demo.Factory.SimulatedTime.GetUtcNow();
        var once = new { requestId = Guid.NewGuid(), passId, vehicleCode = bus, boardedAt = now.AddHours(-1) };
        var upload = new { items = new object[] { once, new { requestId = Guid.NewGuid(), passId, vehicleCode = "INCONNU", boardedAt = now }, new { requestId = Guid.NewGuid(), passId = passId + 100_000, vehicleCode = bus, boardedAt = now } } };
        static IEnumerable<string> Results(JsonElement json) => json.GetProperty("results").EnumerateArray().Select(r => Text(r, "result"));
        Assert.Equal(["RECORDED", "UNKNOWN_VEHICLE", "REFUSED"], Results(await ReadAsync(await phone.Http.PostAsJsonAsync("/api/traveller/boardings", upload))));
        Assert.Equal("DUPLICATE", Results(await ReadAsync(await phone.Http.PostAsJsonAsync("/api/traveller/boardings", upload))).First());
        var listed = (await ReadAsync(await manager.GetAsync(_demo.Base + "/vehicles"))).EnumerateArray().Single(v => Text(v, "code") == bus);
        Assert.Equal(1, listed.GetProperty("boardingsToday").GetInt32());
    }

    [Fact]
    public async Task Onl12_NobodyReadsTheApplicationOfAnotherPerson()
    {
        var (first, _, passId) = await BuyAsync();
        var (second, login) = await SignUpAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await second.GetAsync("/api/traveller/application")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await second.GetAsync("/api/traveller/application/photo")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await second.PostAsync($"/api/traveller/passes/{passId}/release", null)).StatusCode);
        using var phone = await PhoneOfAsync(login);
        await ReadAsync(await phone.Http.PostAsync($"/api/traveller/passes/{passId}/phone", null), HttpStatusCode.NotFound, "pass_not_found");
        Assert.Equal(HttpStatusCode.Forbidden, (await first.GetAsync(_demo.Base + "/applications")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await (await _demo.AsAsync(AccountRoles.Inspector)).GetAsync(_demo.Base + "/applications")).StatusCode);
    }
}
