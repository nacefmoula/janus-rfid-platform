using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Janus.Domain.Accounts;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Janus.Api.Tests;

/// <summary>
/// Serveur dont les limites de débit ne gênent pas ces tests : ils partagent une seule adresse, et une machine rapide y dépasse trente
/// demandes sans identité par seconde. Les limites ont leurs propres tests (SecurityHardeningTests).
/// </summary>
public sealed class PhoneApiFactory : JanusApiFactory
{
    public PhoneApiFactory()
    {
        foreach (var limit in new[] { "AnonymousPermitLimit", "AdminPermitLimit", "SessionPermitLimit" })
            ExtraSettings["RateLimiting:" + limit] = "100000";
    }
}

/// <summary>Sessions des applications mobiles (ADR-014), vues par une personne, par un voleur de jeton et par un autre téléphone.</summary>
[Collection(ProfilesAndHoldersCollection.Name)]
public sealed class MobileSessionTests(PhoneApiFactory factory) : IClassFixture<PhoneApiFactory>
{
    private const string Route = "/api/mobile/session";
    private const string Password = AccountSessionClient.Password;

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK, string? error = null)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"{(int)response.StatusCode} {text}");
        if (text.Length == 0)
            return default;
        var body = JsonSerializer.Deserialize<JsonElement>(text);
        if (error is not null)
            Assert.Equal(error, body.GetProperty("error").GetString());
        return body;
    }

    private Task<Account> NewAccountAsync(string role) => AccountSessionClient.CreateAccountAsync(factory, role);

    private async Task<HttpResponseMessage> SendAsync(string? authorization, params string[] proofs)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Route);
        // Client sans signature : ce que l'attaquant envoie est exactement ce qui est écrit ici.
        using var client = factory.CreateDefaultClient(new Uri("https://localhost"));
        if (authorization is not null)
            request.Headers.Authorization = AuthenticationHeaderValue.Parse(authorization);
        foreach (var proof in proofs)
            request.Headers.TryAddWithoutValidation(DeviceProof.Header, proof);
        return await client.SendAsync(request);
    }

    // ------------------------------------------------------------------ connexion

    [Fact]
    public async Task MOB01_EachApplication_OpensForItsRoleOnly()
    {
        foreach (var (role, client, life) in new[] { (AccountRoles.Inspector, SessionClients.Inspector, TimeSpan.FromHours(10)), (AccountRoles.Traveller, SessionClients.Traveller, TimeSpan.FromDays(30)) })
        {
            var account = await NewAccountAsync(role);
            using var phone = new TestPhone(factory);
            var response = await phone.SignInAsync(account.Login, client);
            Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
            Assert.False(response.Headers.Contains("Set-Cookie"));
            var session = (await ReadAsync(response)).GetProperty("session");
            Assert.Equal((account.Login, client), (session.GetProperty("login").GetString(), session.GetProperty("client").GetString()));
            Assert.Equal(factory.SimulatedTime.GetUtcNow() + life, session.GetProperty("expiresAt").GetDateTimeOffset(), TimeSpan.FromSeconds(1));
            Assert.Equal(account.Login, (await ReadAsync(await phone.Http.GetAsync(Route))).GetProperty("login").GetString());

            // La base garde l'empreinte du jeton et de la clé, jamais le jeton.
            await using var db = factory.CreateDbContext();
            var row = await db.AccountSessions.SingleAsync(s => s.AccountId == account.Id);
            Assert.Equal((SessionToken.ComputeHash(phone.Token!), client, "Pixel de test"), (row.TokenHash, row.Client, row.DeviceName));
        }
        foreach (var role in new[] { AccountRoles.Manager, AccountRoles.CounterClerk, AccountRoles.Accountant, AccountRoles.Platform, AccountRoles.Traveller })
        {
            var account = await NewAccountAsync(role);
            using var phone = new TestPhone(factory);
            await ReadAsync(await phone.SignInAsync(account.Login, SessionClients.Inspector), HttpStatusCode.Forbidden, "wrong_application");
            // Mot de passe faux : la réponse ne dit pas que le compte existe.
            await ReadAsync(await phone.SignInAsync(account.Login, SessionClients.Inspector, "une autre phrase de passe"), HttpStatusCode.Unauthorized, "invalid_credentials");
            await using var db = factory.CreateDbContext();
            Assert.False(await db.AccountSessions.AnyAsync(s => s.AccountId == account.Id));
            // Le mot de passe était juste : le journal en garde la trace.
            Assert.Equal([AccountAuditActions.Refused], await db.AccountAuditLogs.Where(a => a.AccountId == account.Id).Select(a => a.Action).ToArrayAsync());
        }
    }

    [Fact]
    public async Task MOB02_ASignInWithoutAGoodProof_IsRefusedBeforeThePassword()
    {
        var account = await NewAccountAsync(AccountRoles.Inspector);
        using var phone = new TestPhone(factory);
        using var bare = factory.CreateDefaultClient(new Uri("https://localhost"));
        async Task RefusedAsync(string? proof, string error)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, Route) { Content = JsonContent.Create(new { login = account.Login, password = "faux", client = SessionClients.Inspector }) };
            if (proof is not null)
                request.Headers.Add(DeviceProof.Header, proof);
            await ReadAsync(await bare.SendAsync(request), HttpStatusCode.Unauthorized, error);
        }
        await RefusedAsync(null, "invalid_proof");
        await RefusedAsync("n'importe quoi", "invalid_proof");
        await RefusedAsync(phone.Proof("POST", "/api/session", null), "invalid_proof");
        await RefusedAsync(phone.Proof("POST", Route, null, clockError: TimeSpan.FromMinutes(-10)), "proof_wrong_time");
        var used = phone.Proof("POST", Route, null);
        await RefusedAsync(used, "invalid_credentials");
        await RefusedAsync(used, "proof_replayed");
        await ReadAsync(await phone.SignInAsync(account.Login, "WEB"), HttpStatusCode.BadRequest, "invalid_client");
        await ReadAsync(await phone.SignInAsync(account.Login, ""), HttpStatusCode.BadRequest, "invalid_client");
        // Seul le mot de passe faux a compté comme un essai.
        await using var db = factory.CreateDbContext();
        Assert.Equal(1, await db.Accounts.Where(a => a.Id == account.Id).Select(a => a.FailedAttempts).SingleAsync());
    }

    [Fact]
    public async Task MOB03_BadBodiesAndNames_NeverReachAServerError()
    {
        using var phone = new TestPhone(factory);
        foreach (var body in new[] { "", "null", "[]", "{", "{\"client\":3}", "{\"client\":\"CONTROLE\"}", "{\"client\":\"CONTROLE\",\"login\":\"a\\u0000b\",\"password\":\"x\",\"deviceName\":\"\\u0000\"}" })
        {
            using var content = new StringContent(body, new MediaTypeHeaderValue("application/json"));
            var response = await phone.Http.PostAsync(Route, content);
            Assert.True((int)response.StatusCode is 400 or 401, $"{body} -> {(int)response.StatusCode}");
        }
        var account = await NewAccountAsync(AccountRoles.Inspector);
        foreach (var (given, kept) in new[] { (null, "Téléphone"), ("  ", "Téléphone"), (new string('x', 500), "Téléphone"), ("faux\u202Enom", "Téléphone"), (" Galaxy de Sami ", "Galaxy de Sami") })
        {
            await ReadAsync(await phone.SignInAsync(account.Login, SessionClients.Inspector, deviceName: given));
            var devices = await ReadAsync(await phone.Http.GetAsync("/api/account/devices"));
            Assert.Equal(kept, Assert.Single(devices.EnumerateArray()).GetProperty("deviceName").GetString());
        }
    }

    [Fact]
    public async Task MOB04_TheSecondFactorAndTheWait_AreTheSameAsOnTheSite()
    {
        var account = await NewAccountAsync(AccountRoles.Inspector);
        using var phone = new TestPhone(factory);
        for (var i = 0; i < 5; i++)
            await ReadAsync(await phone.SignInAsync(account.Login, SessionClients.Inspector, "une autre phrase de passe"), HttpStatusCode.Unauthorized);
        // Le compteur est commun : le téléphone n'ouvre pas une seconde série d'essais.
        var waiting = await phone.SignInAsync(account.Login, SessionClients.Inspector);
        Assert.NotEqual(HttpStatusCode.OK, waiting.StatusCode);
        var site = await AccountSessionClient.NewBrowser(factory).PostAsJsonAsync("/api/session", new { login = account.Login, password = Password });
        Assert.Equal(waiting.StatusCode, site.StatusCode);
        factory.SimulatedTime.Advance(TimeSpan.FromHours(1));
        await ReadAsync(await phone.SignInAsync(account.Login, SessionClients.Inspector));
    }

    // ------------------------------------------------------------------ jeton volé

    [Fact]
    public async Task MOB05_AStolenToken_IsWorthNothing()
    {
        using var phone = await TestPhone.OfAsync(factory, AccountRoles.Inspector);
        using var thief = new TestPhone(factory);
        var token = phone.Token!;
        var good = phone.Proof("GET", Route, token);
        foreach (var (authorization, proofs) in new (string?, string[])[]
                 {
                     ("DPoP " + token, []), ("Bearer " + token, []), ("Bearer " + token, [good]), ("DPoP " + token, [thief.Proof("GET", Route, token)]), (null, [good]),
                     ("DPoP " + token, [phone.Proof("POST", Route, token)]), ("DPoP " + token, [phone.Proof("GET", "/api/account/devices", token)]), ("DPoP " + token, [phone.Proof("GET", Route, null)]),
                     ("DPoP " + token, [phone.Proof("GET", Route, token), phone.Proof("GET", Route, token)]), ("DPoP " + SessionToken.Generate(SessionToken.MobilePrefix), [good]), ("DPoP", [good]),
                     ("DPoP " + token + "x", [good]), ("DPoP " + token, [phone.Proof("GET", Route, token, clockError: TimeSpan.FromMinutes(3))])
                 })
            Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(authorization, proofs)).StatusCode);

        // La preuve d'origine marche une fois, puis plus jamais.
        await ReadAsync(await SendAsync("DPoP " + token, good));
        await ReadAsync(await SendAsync("DPoP " + token, good), HttpStatusCode.Unauthorized, "proof_replayed");
        await ReadAsync(await SendAsync("DPoP " + token, phone.Proof("GET", Route, token, clockError: TimeSpan.FromMinutes(-3))), HttpStatusCode.Unauthorized, "proof_wrong_time");
        await ReadAsync(await phone.Http.GetAsync(Route));
    }

    [Fact]
    public async Task MOB06_ACookieAndADeviceToken_AreNeverSwapped()
    {
        using var phone = await TestPhone.OfAsync(factory, AccountRoles.Inspector);
        using var asCookie = new HttpRequestMessage(HttpMethod.Get, "/api/session");
        asCookie.Headers.Add("Cookie", "__Host-janus=" + phone.Token);
        using var bare = factory.CreateDefaultClient(new Uri("https://localhost"));
        Assert.Equal(HttpStatusCode.NoContent, (await bare.SendAsync(asCookie)).StatusCode);

        // Le jeton d'un cookie volé, présenté avec une clé fabriquée pour l'occasion.
        var account = await NewAccountAsync(AccountRoles.Inspector);
        var login = await AccountSessionClient.NewBrowser(factory).PostAsJsonAsync("/api/session", new { login = account.Login, password = Password });
        var cookie = AccountSessionClient.SessionCookieOf(login)["__Host-janus=".Length..];
        using var thief = new TestPhone(factory) { Token = cookie };
        Assert.Equal(HttpStatusCode.Unauthorized, (await thief.Http.GetAsync(Route)).StatusCode);
    }

    [Fact]
    public async Task MOB07_TheRoutesOfTheSiteAndOfThePhones_AreSeparate()
    {
        using var phone = await TestPhone.OfAsync(factory, AccountRoles.Inspector);
        foreach (var path in new[] { "/api/session/end", "/api/session/password", "/api/session/second-factor", "/api/session/second-factor/activation" })
            await ReadAsync(await phone.Http.PostAsJsonAsync(path, new { }), HttpStatusCode.Conflict, "web_session_required");
        var browser = await AccountSessionClient.SignInAsAsync(factory, AccountRoles.Inspector);
        await ReadAsync(await browser.GetAsync(Route), HttpStatusCode.Conflict, "mobile_session_required");
        foreach (var path in new[] { Route + "/end", Route + "/password" })
            await ReadAsync(await browser.PostAsJsonAsync(path, new { }), HttpStatusCode.Conflict, "mobile_session_required");
        // Le téléphone écrit sans jeton anti-CSRF : aucun navigateur ne peut signer à sa place.
        await ReadAsync(await phone.Http.PostAsJsonAsync("/api/inspection/checks", new { requestId = Guid.Empty }), HttpStatusCode.BadRequest, "invalid_request_id");
    }

    // ------------------------------------------------------------------ durée, fin, appareils

    [Theory]
    [InlineData(AccountRoles.Inspector, 10)]
    [InlineData(AccountRoles.Traveller, 720)]
    public async Task MOB08_ASession_LastsItsWholeTime_EvenWithoutNetwork(string role, int hours)
    {
        using var phone = await TestPhone.OfAsync(factory, role);
        factory.SimulatedTime.Advance(TimeSpan.FromHours(hours) - TimeSpan.FromMinutes(1));
        await ReadAsync(await phone.Http.GetAsync(Route));
        factory.SimulatedTime.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(HttpStatusCode.Unauthorized, (await phone.Http.GetAsync(Route)).StatusCode);
    }

    [Fact]
    public async Task MOB09_Leaving_ClosesThisPhoneOnly()
    {
        var account = await NewAccountAsync(AccountRoles.Traveller);
        using var first = new TestPhone(factory);
        using var second = new TestPhone(factory);
        await ReadAsync(await first.SignInAsync(account.Login, SessionClients.Traveller));
        await ReadAsync(await second.SignInAsync(account.Login, SessionClients.Traveller));
        await ReadAsync(await first.Http.PostAsync(Route + "/end", null), HttpStatusCode.NoContent);
        Assert.Equal(HttpStatusCode.Unauthorized, (await first.Http.GetAsync(Route)).StatusCode);
        await ReadAsync(await second.Http.GetAsync(Route));
    }

    [Fact]
    public async Task MOB10_APerson_SeesAndDisconnectsTheirDevices_AndNoOthers()
    {
        var account = await NewAccountAsync(AccountRoles.Traveller);
        using var lost = new TestPhone(factory);
        using var kept = new TestPhone(factory);
        await ReadAsync(await lost.SignInAsync(account.Login, SessionClients.Traveller, deviceName: "Perdu"));
        await ReadAsync(await kept.SignInAsync(account.Login, SessionClients.Traveller, deviceName: "Gardé"));
        var browser = await AccountSessionClient.SignInAsync(factory, account.Login);

        var devices = (await ReadAsync(await browser.GetAsync("/api/account/devices"))).EnumerateArray().ToList();
        Assert.Equal(3, devices.Count);
        Assert.Equal(SessionClients.Web, Assert.Single(devices, d => d.GetProperty("current").GetBoolean()).GetProperty("client").GetString());
        var id = devices.Single(d => d.GetProperty("deviceName").GetString() == "Perdu").GetProperty("id").GetInt64();

        using var stranger = await TestPhone.OfAsync(factory, AccountRoles.Traveller);
        await ReadAsync(await stranger.Http.PostAsync($"/api/account/devices/{id}/end", null), HttpStatusCode.NotFound, "device_not_found");
        await ReadAsync(await lost.Http.GetAsync(Route));
        await ReadAsync(await browser.PostAsync($"/api/account/devices/{id}/end", null), HttpStatusCode.NoContent);
        await ReadAsync(await browser.PostAsync($"/api/account/devices/{id}/end", null), HttpStatusCode.NotFound, "device_not_found");
        Assert.Equal(HttpStatusCode.Unauthorized, (await lost.Http.GetAsync(Route)).StatusCode);
        await ReadAsync(await kept.Http.GetAsync(Route));
    }

    [Fact]
    public async Task MOB11_ASixthPhone_ReplacesTheOldest_AndTheSamePhoneTakesOnePlace()
    {
        var account = await NewAccountAsync(AccountRoles.Traveller);
        var phones = Enumerable.Range(0, SessionClients.MaxDevices + 1).Select(_ => new TestPhone(factory)).ToList();
        try
        {
            foreach (var phone in phones.Take(SessionClients.MaxDevices))
                await ReadAsync(await phone.SignInAsync(account.Login, SessionClients.Traveller));
            var firstToken = phones[1].Token;
            await ReadAsync(await phones[1].SignInAsync(account.Login, SessionClients.Traveller));
            Assert.NotEqual(firstToken, phones[1].Token);
            // Le même téléphone qui se reconnecte remplace sa propre session, sans prendre une place de plus.
            Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync("DPoP " + firstToken, phones[1].Proof("GET", Route, firstToken))).StatusCode);
            foreach (var phone in phones.Take(SessionClients.MaxDevices))
                await ReadAsync(await phone.Http.GetAsync(Route));

            await ReadAsync(await phones[^1].SignInAsync(account.Login, SessionClients.Traveller));
            Assert.Equal(HttpStatusCode.Unauthorized, (await phones[0].Http.GetAsync(Route)).StatusCode);
            foreach (var phone in phones.Skip(1))
                await ReadAsync(await phone.Http.GetAsync(Route));
            await using var db = factory.CreateDbContext();
            Assert.Equal(SessionClients.MaxDevices, await db.AccountSessions.CountAsync(s => s.AccountId == account.Id && s.RevokedAt == null));
        }
        finally
        {
            phones.ForEach(p => p.Dispose());
        }
    }

    [Fact]
    public async Task MOB12_ANewPassword_ClosesEveryDevice_AndGivesThisOneANewToken()
    {
        var account = await NewAccountAsync(AccountRoles.Inspector);
        using var phone = new TestPhone(factory);
        using var other = new TestPhone(factory);
        await ReadAsync(await phone.SignInAsync(account.Login, SessionClients.Inspector));
        await ReadAsync(await other.SignInAsync(account.Login, SessionClients.Inspector));
        var old = phone.Token!;
        const string Next = "le dernier metro quitte la gare";
        await ReadAsync(await phone.Http.PostAsJsonAsync(Route + "/password", new { currentPassword = "faux", newPassword = Next }), HttpStatusCode.Forbidden, "invalid_current_password");
        var changed = await phone.Http.PostAsJsonAsync(Route + "/password", new { currentPassword = Password, newPassword = Next });
        await ReadAsync(changed);
        await phone.RememberAsync(changed);
        await ReadAsync(await phone.Http.GetAsync(Route));
        Assert.Equal(HttpStatusCode.Unauthorized, (await other.Http.GetAsync(Route)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync("DPoP " + old, phone.Proof("GET", Route, old))).StatusCode);
        await ReadAsync(await other.SignInAsync(account.Login, SessionClients.Inspector, Next));
    }

    [Fact]
    public async Task MOB13_ADisabledAccount_LeavesItsPhonesAtOnce()
    {
        var account = await NewAccountAsync(AccountRoles.Inspector);
        using var phone = new TestPhone(factory);
        await ReadAsync(await phone.SignInAsync(account.Login, SessionClients.Inspector));
        using var manager = await AccountSessionClient.SignInAsAsync(factory, AccountRoles.Manager);
        await ReadAsync(await manager.PostAsJsonAsync($"/api/organizations/DEMO-TRANSIT/accounts/{account.Id}/disablement", new { reason = "Départ" }));
        Assert.Equal(HttpStatusCode.Unauthorized, (await phone.Http.GetAsync(Route)).StatusCode);
    }

    // ------------------------------------------------------------------ base

    [Fact]
    public async Task MOB14_TheDatabase_RefusesToMoveASessionToAnotherPhone()
    {
        using var phone = await TestPhone.OfAsync(factory, AccountRoles.Inspector);
        var hash = SessionToken.ComputeHash(phone.Token!);
        // L'API n'a pas le droit d'écrire ces colonnes ; le propriétaire de la base, lui, est arrêté par le déclencheur.
        await using var db = factory.CreateDbContext();
        await using var owner = factory.CreateMigrationDbContext();
        await RefusedAsync(db, PostgresErrorCodes.InsufficientPrivilege);
        await RefusedAsync(owner, PostgresErrorCodes.IntegrityConstraintViolation);
        async Task RefusedAsync(Janus.Api.Infrastructure.Persistence.JanusDbContext context, string expected)
        {
            foreach (var change in new Func<Task<int>>[]
                     {
                         () => context.Database.ExecuteSqlAsync($"UPDATE \"AccountSessions\" SET \"DeviceKeyThumbprint\" = 'x' WHERE \"TokenHash\" = {hash}"),
                         () => context.Database.ExecuteSqlAsync($"UPDATE \"AccountSessions\" SET \"DeviceName\" = 'x' WHERE \"TokenHash\" = {hash}"),
                         () => context.Database.ExecuteSqlAsync($"UPDATE \"AccountSessions\" SET \"Client\" = 'VOYAGEUR' WHERE \"TokenHash\" = {hash}")
                     })
            {
                Assert.Equal(expected, (await Assert.ThrowsAsync<PostgresException>(change)).SqlState);
            }
        }
        var accountId = await db.AccountSessions.Where(s => s.TokenHash == hash).Select(s => s.AccountId).SingleAsync();
        // Une session mobile sans clé, ou une session du site avec une clé, ne peut pas être écrite.
        foreach (var (client, key) in new[] { (SessionClients.Inspector, (string?)null), (SessionClients.Web, new string('k', 43)) })
        {
            await using var write = factory.CreateDbContext();
            var now = factory.SimulatedTime.GetUtcNow();
            write.AccountSessions.Add(new AccountSession
            {
                AccountId = accountId, TokenHash = SessionToken.ComputeHash(SessionToken.Generate()), CreatedAt = now, LastSeenAt = now, ExpiresAt = now.AddHours(1),
                Client = client, DeviceName = key is null ? null : "x", DeviceKeyThumbprint = key
            });
            await Assert.ThrowsAsync<DbUpdateException>(() => write.SaveChangesAsync());
        }
    }
}
