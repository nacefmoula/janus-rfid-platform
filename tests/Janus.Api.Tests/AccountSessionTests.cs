using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Janus.Api.Security;
using Janus.Domain.Accounts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Janus.Api.Tests;

/// <summary>Connexion, sessions, mot de passe et second facteur (ADR-011), vus par une personne et par un attaquant.</summary>
[Collection(ProfilesAndHoldersCollection.Name)]
public sealed class AccountSessionTests(JanusApiFactory factory) : IClassFixture<JanusApiFactory>
{
    private const string Password = AccountSessionClient.Password;

    private static async Task<string?> ErrorAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString();

    private static Task<HttpResponseMessage> LoginAsync(HttpClient browser, string? login, string? password, string? code = null) =>
        browser.PostAsJsonAsync("/api/session", new { login, password, code });

    private HttpClient NewBrowser() => AccountSessionClient.NewBrowser(factory);

    // ------------------------------------------------------------------ connexion

    [Fact]
    public async Task ACC01_Login_OpensASessionAndDescribesThePerson()
    {
        var account = await AccountSessionClient.CreateAccountAsync(factory, AccountRoles.Manager);
        var browser = NewBrowser();
        Assert.Equal(HttpStatusCode.NoContent, (await browser.GetAsync("/api/session")).StatusCode);

        var response = await LoginAsync(browser, " " + account.Login.ToUpperInvariant() + " ", Password);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        var session = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(account.Login, session.GetProperty("login").GetString());
        Assert.Equal("DEMO-TRANSIT", session.GetProperty("organizationCode").GetString());
        Assert.Equal(AccountRoles.Manager, session.GetProperty("role").GetString());
        Assert.Equal(JsonValueKind.Null, session.GetProperty("pendingStep").ValueKind);
        Assert.Contains(AccountPermissions.SalesRead, session.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()));

        var current = await browser.GetFromJsonAsync<JsonElement>("/api/session");
        Assert.Equal(session.GetProperty("csrfToken").GetString(), current.GetProperty("csrfToken").GetString());
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/api/organizations/DEMO-TRANSIT/terminals")).StatusCode);
    }

    [Fact]
    public async Task ACC02_Cookie_IsUnreadableByThePageAndBoundToThisHost()
    {
        var account = await AccountSessionClient.CreateAccountAsync(factory, AccountRoles.Inspector);
        var response = await LoginAsync(factory.CreateClient(), account.Login, Password);

        var cookies = response.Headers.GetValues("Set-Cookie").ToArray();
        Assert.Equal(["__Host-janus", "__Host-janus-device"], cookies.Select(c => c.Split('=')[0]).Order());
        Assert.All(cookies, c => Assert.Contains("; secure; samesite=strict; httponly", c, StringComparison.OrdinalIgnoreCase));
        var cookie = cookies.Single(c => c.StartsWith("__Host-janus=js_", StringComparison.Ordinal));
        var attributes = cookie.Split(';').Skip(1).Select(a => a.Trim().ToLowerInvariant()).ToArray();
        Assert.Contains("secure", attributes);
        Assert.Contains("httponly", attributes);
        Assert.Contains("samesite=strict", attributes);
        Assert.Contains("path=/", attributes);
        Assert.DoesNotContain(attributes, a => a.StartsWith("domain", StringComparison.Ordinal) || a.StartsWith("expires", StringComparison.Ordinal));

        // La base ne garde que l'empreinte ; le corps ne contient jamais le jeton.
        var token = cookie.Split(';')[0]["__Host-janus=".Length..];
        Assert.DoesNotContain(token, await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        await using var db = factory.CreateDbContext();
        Assert.True(await db.AccountSessions.AnyAsync(s => s.TokenHash == SessionToken.ComputeHash(token)));
        Assert.False(await db.AccountSessions.AnyAsync(s => s.TokenHash == token));
    }

    [Fact]
    public async Task ACC03_Refusals_AreTheSameForAnUnknownADisabledOrAWrongAccount()
    {
        var known = await AccountSessionClient.CreateAccountAsync(factory, AccountRoles.Inspector);
        var disabled = await AccountSessionClient.CreateAccountAsync(factory, AccountRoles.Inspector);
        await using (var db = factory.CreateDbContext())
        {
            await db.Accounts.Where(a => a.Id == disabled.Id).ExecuteUpdateAsync(a => a.SetProperty(x => x.Status, AccountStatus.Disabled));
        }

        var browser = NewBrowser();
        var bodies = new List<string>();
        foreach (var (login, password) in new (string?, string?)[]
                 {
                     (known.Login, "une autre phrase de passe"), ("inconnu." + Guid.NewGuid().ToString("N")[..8], Password), (disabled.Login, Password),
                     (known.Login, null), (null, Password), ("", ""), ("' OR 1=1 --", Password), (new string('a', 100_000), Password), (known.Login, new string('b', 200))
                 })
        {
            var response = await LoginAsync(browser, login, password);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.False(response.Headers.Contains("Set-Cookie"));
            bodies.Add(await response.Content.ReadAsStringAsync());
        }
        Assert.Single(bodies.Distinct());
        Assert.Contains("invalid_credentials", bodies[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACC04_UnknownAccount_TakesAsLongAsAWrongPassword()
    {
        var known = await AccountSessionClient.CreateAccountAsync(factory, AccountRoles.Inspector);
        var browser = NewBrowser();
        await LoginAsync(browser, "prechauffage", Password);

        async Task<double> MedianAsync(Func<string> login)
        {
            var times = new List<double>();
            for (var i = 0; i < 4; i++)
            {
                var watch = Stopwatch.StartNew();
                await LoginAsync(browser, login(), "une autre phrase de passe");
                times.Add(watch.Elapsed.TotalMilliseconds);
            }
            return times.Order().ElementAt(1);
        }

        var wrong = await MedianAsync(() => known.Login);
        var unknown = await MedianAsync(() => "inconnu." + Guid.NewGuid().ToString("N")[..8]);
        // Sans le calcul de substitution, un compte inconnu répondrait en moins de 5 % du temps.
        Assert.True(unknown > wrong * 0.4, $"unknown={unknown:F0} ms, wrong={wrong:F0} ms");
    }

    [Fact]
    public async Task ACC05_MalformedBodies_NeverReachAServerError()
    {
        var browser = NewBrowser();
        foreach (var body in new[] { "", "null", "[]", "{", "\"x\"", "{\"login\":1,\"password\":{}}", "{\"login\":\"a\\u0000b\",\"password\":\"x\"}" })
        {
            using var content = new StringContent(body, new MediaTypeHeaderValue("application/json"));
            var response = await browser.PostAsync(new Uri("/api/session", UriKind.Relative), content);
            Assert.True((int)response.StatusCode is 400 or 401, $"{body} -> {(int)response.StatusCode}");
        }
    }

    // ------------------------------------------------------------------ force brute

    [Fact]
    public async Task ACC06_FiveFailures_MakeEvenTheRightPasswordWait_ThenWork()
    {
        var account = await AccountSessionClient.CreateAccountAsync(factory, AccountRoles.CounterClerk);
        var browser = NewBrowser();
        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(browser, account.Login, "mauvaise phrase numéro " + i)).StatusCode);
        Assert.Equal("invalid_credentials", await ErrorAsync(await LoginAsync(browser, account.Login, Password)));

        factory.SimulatedTime.Advance(TimeSpan.FromSeconds(61));
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(browser, account.Login, Password)).StatusCode);

        await using var db = factory.CreateDbContext();
        var stored = await db.Accounts.AsNoTracking().SingleAsync(a => a.Id == account.Id);
        Assert.Equal(0, stored.FailedAttempts);
        Assert.Null(stored.LockedUntil);
        Assert.Equal([AccountAuditActions.Locked, AccountAuditActions.LoggedIn],
            await db.AccountAuditLogs.Where(a => a.AccountId == account.Id).OrderBy(a => a.Id).Select(a => a.Action).ToArrayAsync());
    }

    [Fact]
    public async Task ACC07_ParallelGuesses_CannotOutrunTheWait()
    {
        var account = await AccountSessionClient.CreateAccountAsync(factory, AccountRoles.CounterClerk);
        // Quinze essais lancés ensemble, le bon en dernier : au plus quatre échecs comptent avant l'attente.
        var wrong = Enumerable.Range(0, 15).Select(i => LoginAsync(NewBrowser(), account.Login, "mauvaise phrase numéro " + i)).ToArray();
        await Task.WhenAll(wrong);
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(NewBrowser(), account.Login, Password)).StatusCode);

        await using var db = factory.CreateDbContext();
        var stored = await db.Accounts.AsNoTracking().SingleAsync(a => a.Id == account.Id);
        Assert.Equal(LoginThrottle.FailuresBeforeWait, stored.FailedAttempts);
        Assert.Equal(1, await db.AccountAuditLogs.CountAsync(a => a.AccountId == account.Id && a.Action == AccountAuditActions.Locked));
    }

    [Fact]
    public async Task ACC30_AStranger_CannotLockAPersonOutOfTheirOwnDevice()
    {
        var account = await AccountSessionClient.CreateAccountAsync(factory, AccountRoles.CounterClerk);
        // Le navigateur du guichet s'est déjà connecté ; le téléphone et le navigateur d'un inconnu, jamais.
        using var counter = await AccountSessionClient.SignInAsync(factory, account.Login);
        for (var i = 0; i < 12; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(NewBrowser(), account.Login, "mauvaise phrase numéro " + i)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(NewBrowser(), account.Login, Password)).StatusCode);
        await AccountSessionClient.UseCsrfTokenAsync(counter, (await LoginAsync(counter, account.Login, Password)).EnsureSuccessStatusCode());

        // Son propre compteur existe quand même : le vol du poste ne permet pas de chercher le mot de passe.
        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(counter, account.Login, "autre phrase numéro " + i)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(counter, account.Login, Password)).StatusCode);
        factory.SimulatedTime.Advance(TimeSpan.FromSeconds(61));
        await AccountSessionClient.UseCsrfTokenAsync(counter, (await LoginAsync(counter, account.Login, Password)).EnsureSuccessStatusCode());

        // Le cookie de l'appareil ne vaut que pour les comptes qui s'y sont connectés.
        var colleague = await AccountSessionClient.CreateAccountAsync(factory, AccountRoles.CounterClerk);
        for (var i = 0; i < 5; i++)
            await LoginAsync(counter, colleague.Login, "mauvaise phrase numéro " + i);
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(counter, colleague.Login, Password)).StatusCode);
        await AccountSessionClient.UseCsrfTokenAsync(counter, (await LoginAsync(counter, account.Login, Password)).EnsureSuccessStatusCode());
    }

    [Fact]
    public async Task ACC31_AHundredFailuresFromStrangers_SlowEveryStranger_NotTheKnownDevice()
    {
        var account = await AccountSessionClient.CreateAccountAsync(factory, AccountRoles.CounterClerk);
        using var known = await AccountSessionClient.SignInAsync(factory, account.Login);
        await using (var db = factory.CreateDbContext())
            await db.Accounts.Where(a => a.Id == account.Id).ExecuteUpdateAsync(s => s.SetProperty(a => a.FailedAttempts, LoginThrottle.StrangerFailureLimit - 1));
        await LoginAsync(NewBrowser(), account.Login, "la centième erreur de suite");
        // Une seule erreur depuis ce réseau : c'est bien le total du compte qui ferme.
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(NewBrowser(), account.Login, Password)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(known, account.Login, Password)).StatusCode);
        await using (var db = factory.CreateDbContext())
            Assert.Equal(0, await db.Accounts.Where(a => a.Id == account.Id).Select(a => a.FailedAttempts).SingleAsync());
    }

    [Fact]
    public async Task ACC32_ATemporaryPassword_StopsWorkingAfterThreeDays()
    {
        var account = await AccountSessionClient.CreateAccountAsync(factory, AccountRoles.CounterClerk);
        await using (var db = factory.CreateDbContext())
            await db.Accounts.Where(a => a.Id == account.Id).ExecuteUpdateAsync(s => s.SetProperty(a => a.MustChangePassword, true));
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(NewBrowser(), account.Login, Password)).StatusCode);
        factory.SimulatedTime.Advance(PasswordRules.TemporaryLifetime + TimeSpan.FromMinutes(1));
        Assert.Equal("temporary_password_expired", await ErrorAsync(await LoginAsync(NewBrowser(), account.Login, Password)));
        // Un mot de passe faux ne l'apprend pas.
        Assert.Equal("invalid_credentials", await ErrorAsync(await LoginAsync(NewBrowser(), account.Login, "une autre phrase de passe")));
    }

    [Fact]
    public async Task ACC33_TheCurrentPassword_IsAskedAFewTimesAMinute_AndNeverComputedWhileWaiting()
    {
        using var strict = new JanusApiFactory();
        strict.ExtraSettings["RateLimiting:PasswordPermitLimit"] = "7";
        var account = await AccountSessionClient.CreateAccountAsync(strict, AccountRoles.CounterClerk);
        using var browser = await AccountSessionClient.SignInAsync(strict, account.Login);
        var statuses = new List<HttpStatusCode>();
        HttpResponseMessage last = null!;
        for (var i = 0; i < 9; i++)
        {
            last = await browser.PostAsJsonAsync("/api/session/password", new { currentPassword = "mauvaise phrase " + i, newPassword = "le dernier métro quitte la gare" });
            statuses.Add(last.StatusCode);
        }
        Assert.Equal([.. Enumerable.Repeat(HttpStatusCode.Forbidden, 7), HttpStatusCode.TooManyRequests, HttpStatusCode.TooManyRequests], statuses);
        Assert.InRange(last.Headers.RetryAfter!.Delta!.Value.TotalSeconds, 1, 60);
        await using var db = strict.CreateDbContext();
        // Deux des sept demandes sont arrivées pendant l'attente : elles n'ont rien compté, ni rien calculé.
        Assert.Equal(LoginThrottle.FailuresBeforeWait, (await db.AccountDevices.SingleAsync(d => d.AccountId == account.Id)).FailedAttempts);
    }

    [Fact]
    public async Task ACC34_AnotherHostName_IsRefusedBeforeAnything()
    {
        using var strict = new JanusApiFactory();
        strict.ExtraSettings["ReverseProxy:PublicHosts"] = "janus.example, localhost";
        using var client = strict.CreateClient();
        foreach (var (host, expected) in new[] { ("janus.example", HttpStatusCode.OK), ("localhost", HttpStatusCode.OK), ("ailleurs.example", HttpStatusCode.BadRequest) })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/health");
            request.Headers.Host = host;
            Assert.Equal(expected, (await client.SendAsync(request)).StatusCode);
        }
    }

    [Fact]
    public async Task ACC08_LoginAttempts_AreLimitedPerOrigin()
    {
        using var strict = new JanusApiFactory();
        strict.ExtraSettings["RateLimiting:LoginPermitLimit"] = "3";
        var browser = AccountSessionClient.NewBrowser(strict);
        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 5; i++)
            statuses.Add((await LoginAsync(browser, "inconnu", "phrase " + i)).StatusCode);
        Assert.Equal([HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized, HttpStatusCode.TooManyRequests, HttpStatusCode.TooManyRequests], statuses);
    }

    // ------------------------------------------------------------------ vie d'une session

    [Fact]
    public async Task ACC09_Session_EndsAfterThirtyIdleMinutes_ButNotDuringWork()
    {
        var browser = await AccountSessionClient.SignInAsAsync(factory, AccountRoles.Manager);
        for (var i = 0; i < 3; i++)
        {
            factory.SimulatedTime.Advance(TimeSpan.FromMinutes(20));
            Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/api/dashboard/summary")).StatusCode);
        }
        factory.SimulatedTime.Advance(TimeSpan.FromMinutes(31));
        var response = await browser.GetAsync("/api/dashboard/summary");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("session_ended", await ErrorAsync(response));
        Assert.Equal(HttpStatusCode.NoContent, (await browser.GetAsync("/api/session")).StatusCode);
    }

    [Fact]
    public async Task ACC10_Session_NeverOutlivesTenHours()
    {
        var browser = await AccountSessionClient.SignInAsAsync(factory, AccountRoles.Manager);
        for (var i = 0; i < 24; i++)
        {
            factory.SimulatedTime.Advance(TimeSpan.FromMinutes(24.9));
            Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/api/dashboard/summary")).StatusCode);
        }
        factory.SimulatedTime.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/api/dashboard/summary")).StatusCode);
    }

    [Fact]
    public async Task ACC11_Logout_KillsTheTokenOnTheServer()
    {
        var account = await AccountSessionClient.CreateAccountAsync(factory, AccountRoles.Manager);
        var raw = factory.CreateClient();
        var login = await LoginAsync(raw, account.Login, Password);
        var cookie = AccountSessionClient.SessionCookieOf(login);
        var csrf = (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("csrfToken").GetString();

        using var logout = new HttpRequestMessage(HttpMethod.Post, "/api/session/end");
        logout.Headers.Add("Cookie", cookie);
        logout.Headers.Add("X-Janus-Csrf", csrf);
        Assert.Equal(HttpStatusCode.NoContent, (await raw.SendAsync(logout)).StatusCode);

        // Un cookie copié avant la déconnexion ne sert plus à rien.
        using var replay = new HttpRequestMessage(HttpMethod.Get, "/api/dashboard/summary");
        replay.Headers.Add("Cookie", cookie);
        Assert.Equal(HttpStatusCode.Unauthorized, (await raw.SendAsync(replay)).StatusCode);
    }

    [Fact]
    public async Task ACC12_NewLogin_NeverReusesATokenSuppliedByTheVisitor()
    {
        var account = await AccountSessionClient.CreateAccountAsync(factory, AccountRoles.Manager);
        var planted = SessionToken.Generate();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/session") { Content = JsonContent.Create(new { login = account.Login, password = Password }) };
        request.Headers.Add("Cookie", $"__Host-janus={planted}");
        var response = await factory.CreateClient().SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain(planted, AccountSessionClient.SessionCookieOf(response), StringComparison.Ordinal);

        using var replay = new HttpRequestMessage(HttpMethod.Get, "/api/dashboard/summary");
        replay.Headers.Add("Cookie", $"__Host-janus={planted}");
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().SendAsync(replay)).StatusCode);
    }

    [Fact]
    public async Task ACC13_SecondLoginOnTheSamePost_ClosesTheFirstSession()
    {
        var first = await AccountSessionClient.CreateAccountAsync(factory, AccountRoles.CounterClerk);
        var second = await AccountSessionClient.CreateAccountAsync(factory, AccountRoles.CounterClerk);
        var browser = await AccountSessionClient.SignInAsync(factory, first.Login);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(browser, second.Login, Password)).StatusCode);

        await using var db = factory.CreateDbContext();
        Assert.Equal(SessionEndReasons.LoggedOut, await db.AccountSessions.Where(s => s.AccountId == first.Id).Select(s => s.EndReason).SingleAsync());
        Assert.Null(await db.AccountSessions.Where(s => s.AccountId == second.Id).Select(s => s.EndReason).SingleAsync());
    }

    // ------------------------------------------------------------------ CSRF

    [Fact]
    public async Task ACC14_Write_WithoutTheSessionSecret_IsRejected()
    {
        var browser = await AccountSessionClient.SignInAsAsync(factory, AccountRoles.Manager);
        var valid = browser.DefaultRequestHeaders.GetValues("X-Janus-Csrf").Single();
        var other = await AccountSessionClient.SignInAsAsync(factory, AccountRoles.Manager);
        foreach (var forged in new[] { null, "", "x", valid.ToLowerInvariant(), other.DefaultRequestHeaders.GetValues("X-Janus-Csrf").Single() })
        {
            browser.DefaultRequestHeaders.Remove("X-Janus-Csrf");
            if (forged is not null)
                browser.DefaultRequestHeaders.Add("X-Janus-Csrf", forged);
            var response = await browser.PostAsJsonAsync("/api/organizations/DEMO-TRANSIT/holidays", new { day = "2027-01-01", name = "x", reason = "x" });
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.Equal("csrf_rejected", await ErrorAsync(response));
        }
    }

    [Theory]
    [InlineData("cross-site", false)]
    [InlineData("same-site", false)]
    [InlineData("none", false)]
    [InlineData("same-origin", true)]
    public async Task ACC15_Write_FromAnotherSite_IsRejectedEvenWithTheSecret(string site, bool accepted)
    {
        var browser = await AccountSessionClient.SignInAsAsync(factory, AccountRoles.Manager);
        browser.DefaultRequestHeaders.Add("Sec-Fetch-Site", site);
        var response = await browser.PostAsJsonAsync("/api/organizations/DEMO-TRANSIT/accounts", new { });
        Assert.Equal(accepted ? HttpStatusCode.BadRequest : HttpStatusCode.Forbidden, response.StatusCode);
    }

    // ------------------------------------------------------------------ mot de passe

    [Fact]
    public async Task ACC16_TemporaryPassword_OpensNothingUntilItIsReplaced()
    {
        var account = await AccountSessionClient.CreateAccountAsync(factory, AccountRoles.Manager);
        await using (var db = factory.CreateDbContext())
        {
            await db.Accounts.Where(a => a.Id == account.Id).ExecuteUpdateAsync(a => a.SetProperty(x => x.MustChangePassword, true));
        }
        var browser = await AccountSessionClient.SignInAsync(factory, account.Login);
        var session = await browser.GetFromJsonAsync<JsonElement>("/api/session");
        Assert.Equal("password_change_required", session.GetProperty("pendingStep").GetString());
        Assert.Equal([AccountPermissions.Self], session.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()));
        var blocked = await browser.GetAsync("/api/dashboard/summary");
        Assert.Equal(HttpStatusCode.Forbidden, blocked.StatusCode);
        Assert.Equal("password_change_required", await ErrorAsync(blocked));

        var changed = await browser.PostAsJsonAsync("/api/session/password", new { currentPassword = Password, newPassword = "la rame bleue passe à huit heures" });
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        await AccountSessionClient.UseCsrfTokenAsync(browser, changed);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/api/dashboard/summary")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(NewBrowser(), account.Login, Password)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(NewBrowser(), account.Login, "la rame bleue passe à huit heures")).StatusCode);
    }

    [Fact]
    public async Task ACC17_PasswordChange_ClosesEveryOtherSessionAndRenewsThisOne()
    {
        var account = await AccountSessionClient.CreateAccountAsync(factory, AccountRoles.Manager);
        var thief = await AccountSessionClient.SignInAsync(factory, account.Login);
        var browser = await AccountSessionClient.SignInAsync(factory, account.Login);
        var changed = await browser.PostAsJsonAsync("/api/session/password", new { currentPassword = Password, newPassword = "la rame bleue passe à huit heures" });
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.True(changed.Headers.Contains("Set-Cookie"));
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/api/dashboard/summary")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await thief.GetAsync("/api/dashboard/summary")).StatusCode);
    }

    [Theory]
    [InlineData("trop court", "password_too_short")]
    [InlineData("azertyuiopqsdfgh", "password_too_common")]
    [InlineData(Password, "password_unchanged")]
    [InlineData(null, "password_too_short")]
    public async Task ACC18_PasswordChange_RefusesAWeakOrUnchangedPassword(string? newPassword, string error)
    {
        var browser = await AccountSessionClient.SignInAsAsync(factory, AccountRoles.Inspector);
        var response = await browser.PostAsJsonAsync("/api/session/password", new { currentPassword = Password, newPassword });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(error, await ErrorAsync(response));
    }

    [Fact]
    public async Task ACC19_AnOpenSession_DoesNotHelpToGuessThePassword()
    {
        var browser = await AccountSessionClient.SignInAsAsync(factory, AccountRoles.Inspector);
        for (var i = 0; i < 5; i++)
        {
            var guess = await browser.PostAsJsonAsync("/api/session/password", new { currentPassword = "essai numéro " + i, newPassword = "la rame bleue passe à huit heures" });
            Assert.Equal("invalid_current_password", await ErrorAsync(guess));
        }
        var right = await browser.PostAsJsonAsync("/api/session/password", new { currentPassword = Password, newPassword = "la rame bleue passe à huit heures" });
        Assert.Equal(HttpStatusCode.Forbidden, right.StatusCode);
    }

    [Fact]
    public async Task ACC20_AnOldHash_IsStrengthenedAtTheNextLogin()
    {
        var account = await AccountSessionClient.CreateAccountAsync(factory, AccountRoles.Inspector);
        var salt = new byte[16];
        var weak = System.Security.Cryptography.Rfc2898DeriveBytes.Pbkdf2(PasswordRules.Canonical(Password), salt, 1000, System.Security.Cryptography.HashAlgorithmName.SHA512, 32);
        await using var db = factory.CreateDbContext();
        await db.Accounts.Where(a => a.Id == account.Id).ExecuteUpdateAsync(a => a.SetProperty(x => x.PasswordHash, $"v1$1000${Convert.ToBase64String(salt)}${Convert.ToBase64String(weak)}"));
        await AccountSessionClient.SignInAsync(factory, account.Login);
        Assert.StartsWith("v1$220000$", await db.Accounts.AsNoTracking().Where(a => a.Id == account.Id).Select(a => a.PasswordHash).SingleAsync(), StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ second facteur

    private static byte[] FromBase32(string text)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var bits = string.Concat(text.Select(c => Convert.ToString(alphabet.IndexOf(c, StringComparison.Ordinal), 2).PadLeft(5, '0')));
        return Enumerable.Range(0, bits.Length / 8).Select(i => Convert.ToByte(bits.Substring(i * 8, 8), 2)).ToArray();
    }

    private string CodeOf(byte[] secret, int steps = 0) => TimeBasedCode.Compute(secret, TimeBasedCode.StepOf(factory.SimulatedTime.GetUtcNow()) + steps);

    private async Task<(Account Account, HttpClient Browser, byte[] Secret)> EnrolledAsync()
    {
        var account = await AccountSessionClient.CreateAccountAsync(factory, AccountRoles.Accountant);
        var browser = await AccountSessionClient.SignInAsync(factory, account.Login);
        var enrollment = await browser.PostAsJsonAsync("/api/session/second-factor", new { currentPassword = Password });
        Assert.Equal(HttpStatusCode.OK, enrollment.StatusCode);
        var body = await enrollment.Content.ReadFromJsonAsync<JsonElement>();
        var secret = FromBase32(body.GetProperty("secret").GetString()!);
        Assert.Contains(body.GetProperty("secret").GetString()!, body.GetProperty("uri").GetString(), StringComparison.Ordinal);
        var activation = await browser.PostAsJsonAsync("/api/session/second-factor/activation", new { code = CodeOf(secret) });
        Assert.Equal(HttpStatusCode.OK, activation.StatusCode);
        return (account, browser, secret);
    }

    [Fact]
    public async Task ACC21_SecondFactor_IsAskedAfterTheRightPasswordOnly_AndServesOnce()
    {
        var (account, _, secret) = await EnrolledAsync();
        factory.SimulatedTime.Advance(TimeSpan.FromMinutes(2));
        var browser = NewBrowser();
        Assert.Equal("invalid_credentials", await ErrorAsync(await LoginAsync(browser, account.Login, "une autre phrase de passe")));
        Assert.Equal("second_factor_code_required", await ErrorAsync(await LoginAsync(browser, account.Login, Password)));
        Assert.Equal("invalid_second_factor_code", await ErrorAsync(await LoginAsync(browser, account.Login, Password, "000000")));

        var code = CodeOf(secret);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(browser, account.Login, Password, code)).StatusCode);
        // Lu par-dessus l'épaule, le même code ne ressert pas, même dans sa fenêtre de validité.
        Assert.Equal("invalid_second_factor_code", await ErrorAsync(await LoginAsync(NewBrowser(), account.Login, Password, code)));
        factory.SimulatedTime.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(NewBrowser(), account.Login, Password, CodeOf(secret))).StatusCode);
    }

    [Fact]
    public async Task ACC22_SecondFactor_CodesAreNotGuessable()
    {
        var (account, _, secret) = await EnrolledAsync();
        factory.SimulatedTime.Advance(TimeSpan.FromMinutes(2));
        var right = CodeOf(secret);
        for (var i = 0; i < 5; i++)
            Assert.Equal("invalid_second_factor_code", await ErrorAsync(await LoginAsync(NewBrowser(), account.Login, Password, right == "11111" + i ? "222222" : "11111" + i)));
        Assert.Equal("invalid_credentials", await ErrorAsync(await LoginAsync(NewBrowser(), account.Login, Password, right)));
    }

    [Fact]
    public async Task ACC23_SecondFactor_SecretIsEncryptedAndBoundToItsAccount()
    {
        var (account, browser, secret) = await EnrolledAsync();
        await using var db = factory.CreateDbContext();
        var stored = await db.Accounts.AsNoTracking().Where(a => a.Id == account.Id).Select(a => a.SecondFactorSecret).SingleAsync();
        Assert.StartsWith("v1.", stored, StringComparison.Ordinal);
        Assert.DoesNotContain(Convert.ToBase64String(secret), stored, StringComparison.Ordinal);

        var protector = factory.Services.GetRequiredService<SecondFactorProtector>();
        Assert.Equal(secret, protector.Unprotect(stored, account.Login));
        Assert.Null(protector.Unprotect(stored, "autre.compte"));
        Assert.Null(protector.Unprotect(stored![..^4] + "AAAA", account.Login));
        Assert.Null(protector.Unprotect("v1.pas du base64", account.Login));
        Assert.Null(protector.Unprotect("v1.AAAA", account.Login));
        Assert.Null(protector.Unprotect(null, account.Login));

        // Une fois activé, le secret ne se redemande pas : une session volée ne remplace pas le téléphone.
        Assert.Equal(HttpStatusCode.Conflict, (await browser.PostAsJsonAsync("/api/session/second-factor", new { currentPassword = Password })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await browser.PostAsJsonAsync("/api/session/second-factor/activation", new { code = "123456" })).StatusCode);
    }

    [Fact]
    public async Task ACC24_SecondFactor_ActivationNeedsASecretAndAValidCode()
    {
        var browser = await AccountSessionClient.SignInAsAsync(factory, AccountRoles.Manager);
        Assert.Equal("second_factor_not_requested", await ErrorAsync(await browser.PostAsJsonAsync("/api/session/second-factor/activation", new { code = "123456" })));
        Assert.Equal("invalid_current_password", await ErrorAsync(await browser.PostAsJsonAsync("/api/session/second-factor", new { currentPassword = "une autre phrase de passe" })));
        Assert.Equal(HttpStatusCode.OK, (await browser.PostAsJsonAsync("/api/session/second-factor", new { currentPassword = Password })).StatusCode);
        Assert.Equal("invalid_second_factor_code", await ErrorAsync(await browser.PostAsJsonAsync("/api/session/second-factor/activation", new { code = "abc" })));
    }

    [Fact]
    public async Task ACC25_WhenEnforced_SensitiveRolesMustEnrollFirst()
    {
        using var enforced = new JanusApiFactory();
        enforced.ExtraSettings["Accounts:SecondFactorRequired"] = "true";
        var manager = await AccountSessionClient.SignInAsAsync(enforced, AccountRoles.Manager);
        var blocked = await manager.GetAsync("/api/dashboard/summary");
        Assert.Equal("second_factor_required", await ErrorAsync(blocked));
        var enrollment = await (await manager.PostAsJsonAsync("/api/session/second-factor", new { currentPassword = Password })).Content.ReadFromJsonAsync<JsonElement>();
        var secret = FromBase32(enrollment.GetProperty("secret").GetString()!);
        var code = TimeBasedCode.Compute(secret, TimeBasedCode.StepOf(enforced.SimulatedTime.GetUtcNow()));
        var activated = await manager.PostAsJsonAsync("/api/session/second-factor/activation", new { code });
        Assert.Equal(JsonValueKind.Null, (await activated.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("pendingStep").ValueKind);
        Assert.Equal(HttpStatusCode.OK, (await manager.GetAsync("/api/dashboard/summary")).StatusCode);
        // Un agent de guichet n'y est pas tenu.
        var clerk = await AccountSessionClient.SignInAsAsync(enforced, AccountRoles.CounterClerk);
        Assert.Equal(HttpStatusCode.OK, (await clerk.GetAsync("/api/organizations/DEMO-TRANSIT/lines")).StatusCode);
    }

    // ------------------------------------------------------------------ base

    [Fact]
    public async Task ACC26_Database_RefusesToRewriteAccountsSessionsOrTheirJournal()
    {
        var account = await AccountSessionClient.CreateAccountAsync(factory, AccountRoles.Manager);
        await AccountSessionClient.SignInAsync(factory, account.Login);
        await using var owner = factory.CreateMigrationDbContext();
        await owner.Database.OpenConnectionAsync();
        await using var transaction = await owner.Database.BeginTransactionAsync();
        await ProvisioningLock.AcquireAsync(owner.Database);
        var id = account.Id;
        async Task RefusedAsync(string sql)
        {
            await transaction.CreateSavepointAsync("avant");
            var error = await Assert.ThrowsAsync<PostgresException>(() => owner.Database.ExecuteSqlRawAsync(sql));
            Assert.Equal("23000", error.SqlState);
            await transaction.RollbackToSavepointAsync("avant");
        }

        await RefusedAsync($"UPDATE \"Accounts\" SET \"Role\" = 'ACCOUNTANT' WHERE \"Id\" = {id}");
        await RefusedAsync($"UPDATE \"Accounts\" SET \"Login\" = 'autre' WHERE \"Id\" = {id}");
        await RefusedAsync($"DELETE FROM \"Accounts\" WHERE \"Id\" = {id}");
        await RefusedAsync("TRUNCATE \"Accounts\" CASCADE");
        await RefusedAsync($"UPDATE \"AccountSessions\" SET \"ExpiresAt\" = \"ExpiresAt\" + interval '1 year' WHERE \"AccountId\" = {id}");
        await RefusedAsync($"DELETE FROM \"AccountSessions\" WHERE \"AccountId\" = {id}");
        await RefusedAsync($"UPDATE \"AccountAuditLogs\" SET \"Actor\" = 'x' WHERE \"AccountId\" = {id}");
        await RefusedAsync($"DELETE FROM \"AccountAuditLogs\" WHERE \"AccountId\" = {id}");
        await owner.Database.ExecuteSqlAsync($"UPDATE \"AccountSessions\" SET \"RevokedAt\" = now(), \"EndReason\" = 'LOGGED_OUT' WHERE \"AccountId\" = {id}");
        await RefusedAsync($"UPDATE \"AccountSessions\" SET \"RevokedAt\" = NULL, \"EndReason\" = NULL WHERE \"AccountId\" = {id}");
        await transaction.RollbackAsync();
    }

    [Fact]
    public async Task ACC27_RuntimeRole_CannotChangeARoleACompanyOrAToken()
    {
        await using var connection = new NpgsqlConnection(factory.RuntimeConnectionString);
        await connection.OpenAsync();
        foreach (var sql in new[]
                 {
                     "UPDATE \"Accounts\" SET \"Role\" = 'PLATFORM'", "UPDATE \"Accounts\" SET \"OrganizationId\" = 1", "UPDATE \"Accounts\" SET \"Login\" = 'x'",
                     "UPDATE \"AccountSessions\" SET \"TokenHash\" = 'x'", "UPDATE \"AccountSessions\" SET \"ExpiresAt\" = now()", "UPDATE \"AccountAuditLogs\" SET \"Reason\" = 'x'",
                     "DELETE FROM \"Accounts\"", "DELETE FROM \"AccountSessions\"", "DELETE FROM \"AccountAuditLogs\""
                 })
        {
            await using var command = new NpgsqlCommand(sql, connection);
            var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
            Assert.Equal("42501", error.SqlState);
        }
    }
}
