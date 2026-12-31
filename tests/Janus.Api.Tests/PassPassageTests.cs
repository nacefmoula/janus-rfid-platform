using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Janus.Domain.EdgeSync;
using Janus.Domain.Holders;
using Janus.Domain.OnlineSales;
using Janus.Domain.Passes;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using static Janus.Api.Tests.DemoOrganization;

namespace Janus.Api.Tests;

/// <summary>ADR-022 — titres numériques présentés aux bornes : les listes qui permettent de décider, et la réception des réponses.</summary>
[Collection(ProfilesAndHoldersCollection.Name)]
public sealed class PassPassageTests : IAsyncLifetime
{
    private const string Url = "/api/terminals/me/pass-passages";
    private readonly DemoOrganization _demo = new() { WithActivity = false };
    private HttpClient _terminal = null!;
    private string _code = "";

    public async Task InitializeAsync()
    {
        await _demo.InitializeAsync();
        (_code, _terminal) = await EnrollAsync();
    }

    public Task DisposeAsync()
    {
        _terminal.Dispose();
        return _demo.DisposeAsync();
    }

    private async Task<(string, HttpClient)> EnrollAsync()
    {
        var code = "BORNE-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        using var admin = _demo.Factory.CreateClient();
        admin.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", JanusApiFactory.AdminToken);
        var enrolled = await ReadAsync(await admin.PostAsJsonAsync(_demo.Base + "/terminals", new { code, label = code, type = "TERMINAL" }), HttpStatusCode.Created);
        var client = _demo.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", enrolled.GetProperty("token").GetString());
        return (code, client);
    }

    private async Task<PassCredential> CredentialAsync(DateTimeOffset? revokedAt = null)
    {
        await using var db = _demo.Factory.CreateDbContext();
        var holder = new Holder { OrganizationId = _demo.Id, RequestId = Guid.NewGuid(), LastName = "Essai", FirstName = "Montée", BirthDate = new DateOnly(1990, 1, 1), IdentityRevision = 1, CreatedBy = "TEST", CreatedAt = Now };
        db.Holders.Add(holder);
        await db.SaveChangesAsync();
        var application = new SubscriptionApplication
        {
            OrganizationId = _demo.Id, HolderId = holder.Id, RequestId = Guid.NewGuid(), ProductId = await db.Products.Where(p => p.OrganizationId == _demo.Id && p.Code == "RESEAU-30").Select(p => p.Id).SingleAsync(),
            ProfileId = await db.Profiles.Where(p => p.OrganizationId == _demo.Id && p.Code == "CIVIL").Select(p => p.Id).SingleAsync(), RequestedFirstDay = Today, Status = ApplicationStatuses.Issued,
            PriceMillimes = 60_000, GridVersion = 1, CreatedAt = Now
        };
        db.SubscriptionApplications.Add(application);
        await db.SaveChangesAsync();
        var pass = new DigitalPass
        {
            OrganizationId = _demo.Id, HolderId = holder.Id, ApplicationId = application.Id, ProductCode = "RESEAU-30", ProfileCode = "CIVIL", ProfileNature = "CIVIL", Variant = "ALL_DAYS", Perimeter = "*",
            FirstServiceDay = Today, LastServiceDay = Today.AddDays(29), AmountMillimes = 60_000, GridVersion = 1, SoldOn = Today, CreatedAt = Now
        };
        db.DigitalPasses.Add(pass);
        await db.SaveChangesAsync();
        var credential = new PassCredential
        {
            OrganizationId = _demo.Id, PassId = pass.Id, Code = PassTicketFormat.NewCredentialCode(), Kind = PassKinds.Paper, IssuedAt = Now, IssuedBy = "TEST", ExpiresAt = Now.AddDays(30), RevokedAt = revokedAt
        };
        db.PassCredentials.Add(credential);
        await db.SaveChangesAsync();
        return credential;
    }

    private static PassEvent Event(PassCredential? credential, string reason = PassReasons.Valid) =>
        new(Guid.NewGuid(), Now.AddMinutes(-5), credential?.PassId, credential?.Code, reason == PassReasons.Valid, reason, "4", "BARDO", "DRIVER", 1, false);

    private sealed record PassEvent(
        Guid EventId, DateTimeOffset OccurredAt, long? PassId, string? CredentialCode, bool Accepted, string Reason, string LineId, string SectionId, string SectionSource, long ListVersion, bool ListsStale);

    private async Task<List<(string Result, string? Reason)>> SendAsync(params PassEvent[] events) =>
        [.. (await ReadAsync(await _terminal.PostAsJsonAsync(Url, new { events }))).GetProperty("results").EnumerateArray().Select(r => (r.GetProperty("result").GetString()!, r.GetProperty("reason").GetString()))];

    private async Task<List<PassPassage>> StoredAsync()
    {
        await using var db = _demo.Factory.CreateDbContext();
        return await db.PassPassages.AsNoTracking().Where(p => p.TerminalId == _code).OrderBy(p => p.Id).ToListAsync();
    }

    [Fact]
    public async Task Psg01_TheListsCarryThePublicKeys_AndTheBlockedPasses()
    {
        var (good, blocked) = (await CredentialAsync(), await CredentialAsync(revokedAt: Now.AddHours(-1)));
        using var response = await _terminal.GetAsync("/api/terminals/me/lists");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var lists = JsonDocument.Parse(System.Buffers.Text.Base64Url.DecodeFromChars((await response.Content.ReadAsStringAsync()).Split('.')[1])).RootElement;
        using var key = PassKeys.CreateDemoKey();
        Assert.Equal([PassKeys.ExportPoint(key)], lists.GetProperty("passKeys").EnumerateArray().Select(k => k.GetString()));
        var codes = lists.GetProperty("blockedPasses").EnumerateArray().Select(k => k.GetString()).ToList();
        Assert.Equal([blocked.Code], codes);
        Assert.DoesNotContain(good.Code, codes);
    }

    [Fact]
    public async Task Psg02_EachEventIsWrittenOnce_AndAnotherContentIsAConflict()
    {
        var accepted = Event(await CredentialAsync());
        var forged = Event(null, PassReasons.Forged);
        Assert.Equal([("RECORDED", null), ("RECORDED", null)], await SendAsync(accepted, forged));
        Assert.Equal([("DUPLICATE", null), ("CONFLICT", null)], await SendAsync(accepted, forged with { Reason = PassReasons.Unreadable }));
        var stored = await StoredAsync();
        Assert.Equal([(accepted.PassId, true, "VALID", Today), (null, false, "FORGED", Today)], stored.Select(p => (p.PassId, p.Accepted, p.Reason, p.ServiceDay)));
    }

    [Fact]
    public async Task Psg03_WhatIsWrong_IsMarked_ButKept()
    {
        var blocked = await CredentialAsync(revokedAt: Now.AddHours(-1));
        var unknown = Event(new PassCredential { PassId = 987_654_321, Code = PassTicketFormat.NewCredentialCode(), Kind = PassKinds.Paper, IssuedBy = "X" });
        // Un support connu, mais avec le numéro d'un autre titre.
        var crossed = Event(await CredentialAsync()) with { PassId = blocked.PassId };
        Assert.Equal([("ANOMALY", "BLOCKED_PASS"), ("RECORDED", null), ("ANOMALY", "UNKNOWN_PASS"), ("ANOMALY", "UNKNOWN_PASS"), ("ANOMALY", "CLOCK_SKEW")], await SendAsync(
            Event(blocked), Event(blocked, PassReasons.Blocked), unknown, crossed, Event(await CredentialAsync()) with { OccurredAt = Now.AddHours(2) }));
        Assert.Equal(2, (await StoredAsync()).Count(p => p.PassId is null));
    }

    [Fact]
    public async Task Psg04_AnEventOutsideTheContract_DoesNotHoldTheOthers()
    {
        var good = Event(await CredentialAsync());
        PassEvent New() => good with { EventId = Guid.NewGuid() };
        Assert.Equal(
            [
                ("INVALID", "eventId"), ("INVALID", "reason"), ("INVALID", "accepted"), ("INVALID", "accepted"), ("INVALID", "credentialCode"), ("INVALID", "credentialCode"),
                ("INVALID", "lineId"), ("INVALID", "sectionId"), ("INVALID", "sectionSource"), ("INVALID", "occurredAt"), ("RECORDED", null)
            ],
            await SendAsync(good with { EventId = Guid.Empty }, New() with { Reason = "MAYBE" }, New() with { Accepted = false }, New() with { PassId = null, CredentialCode = null },
                New() with { CredentialCode = null }, New() with { CredentialCode = "<script>alert(1)" }, New() with { LineId = "no such" }, New() with { SectionId = "" },
                New() with { SectionSource = "GUESS" }, New() with { OccurredAt = new DateTimeOffset(1970, 1, 1, 0, 0, 0, TimeSpan.Zero) }, good));
        foreach (var body in new object[] { new { }, new { events = Array.Empty<object>() }, new { events = Enumerable.Range(0, 101).Select(_ => New()) }, new { events = new object?[] { null } } })
            await ReadAsync(await _terminal.PostAsJsonAsync(Url, body), HttpStatusCode.BadRequest, "invalid_batch");
    }

    [Fact]
    public async Task Psg05_AnotherTerminalMayReuseAnIdentifier_AndAPersonCannotSendPassages()
    {
        var e = Event(await CredentialAsync());
        await SendAsync(e);
        var (_, other) = await EnrollAsync();
        using (other)
            Assert.Equal("RECORDED", (await ReadAsync(await other.PostAsJsonAsync(Url, new { events = new[] { e } }))).GetProperty("results")[0].GetProperty("result").GetString());
        using var manager = await (await _demo.AsAsync("MANAGER")).PostAsJsonAsync(Url, new { events = new[] { e } });
        Assert.Equal(HttpStatusCode.Forbidden, manager.StatusCode);
    }

    [Fact]
    public async Task Psg06_APassageCannotBeRewritten()
    {
        await SendAsync(Event(await CredentialAsync()));
        foreach (var sql in new[] { """UPDATE "PassPassages" SET "Accepted" = "Accepted" WHERE "TerminalId" = {0}""", """DELETE FROM "PassPassages" WHERE "TerminalId" = {0}""" })
        {
            await using var runtime = _demo.Factory.CreateDbContext();
            Assert.Equal("42501", (await Assert.ThrowsAsync<PostgresException>(() => runtime.Database.ExecuteSqlRawAsync(sql, _code))).SqlState);
            await using var owner = _demo.Factory.CreateMigrationDbContext();
            Assert.Equal("23000", (await Assert.ThrowsAsync<PostgresException>(() => owner.Database.ExecuteSqlRawAsync(sql, _code))).SqlState);
        }
        Assert.Single(await StoredAsync());
    }
}
