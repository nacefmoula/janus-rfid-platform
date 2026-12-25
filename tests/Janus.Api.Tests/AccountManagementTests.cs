using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Janus.Api.Security;
using Janus.Domain.Accounts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Janus.Api.Tests;

/// <summary>Gestion des comptes, frontières entre sociétés, et droits de chaque rôle sur chaque route (ADR-011).</summary>
[Collection(ProfilesAndHoldersCollection.Name)]
public sealed partial class AccountManagementTests(AccountManagementTests.Factory factory) : IClassFixture<AccountManagementTests.Factory>
{
    private const string Accounts = "/api/organizations/DEMO-TRANSIT/accounts";

    /// <summary>Plateforme avec son guichet de démonstration ; débits relevés, car un test parcourt toutes les routes à la suite.</summary>
    public sealed class Factory : JanusApiFactory
    {
        public Factory()
        {
            ExtraSettings["CounterAuth:DemoToken"] = Environment.GetEnvironmentVariable("COUNTER_DEMO_TOKEN") ?? "dev-counter-token-change-me";
            foreach (var limit in new[] { "AdminPermitLimit", "CardsReadPermitLimit", "AnonymousPermitLimit" })
                ExtraSettings["RateLimiting:" + limit] = "10000";
        }
    }

    private static async Task<string?> ErrorAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString();

    private HttpClient Admin()
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", JanusApiFactory.AdminToken);
        return client;
    }

    private Task<HttpClient> SignInAsAsync(string role, int organizationId = 1) => AccountSessionClient.SignInAsAsync(factory, role, organizationId);

    private static string NewLogin() => "agent." + Guid.NewGuid().ToString("N")[..12];

    private async Task<(string Code, int Id)> NewOrganizationAsync()
    {
        var code = "ORG-" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
        (await Admin().PostAsJsonAsync("/api/organizations", new { code, name = "Autre société" })).EnsureSuccessStatusCode();
        await using var db = factory.CreateDbContext();
        return (code, await db.Organizations.Where(o => o.Code == code).Select(o => o.Id).SingleAsync());
    }

    // ------------------------------------------------------------------ création et vie d'un compte

    [Fact]
    public async Task ADM01_Manager_CreatesAnAgent_WhoReplacesTheTemporaryPassword()
    {
        var manager = await SignInAsAsync(AccountRoles.Manager);
        var login = NewLogin();
        var created = await manager.PostAsJsonAsync(Accounts, new { login = login.ToUpperInvariant(), displayName = " Moez Ferjani ", role = "counter_clerk", counterCode = "counter-demo-01" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal("no-store", created.Headers.CacheControl?.ToString());
        var body = await created.Content.ReadFromJsonAsync<JsonElement>();
        var temporary = body.GetProperty("temporaryPassword").GetString()!;
        Assert.Equal(login, body.GetProperty("account").GetProperty("login").GetString());
        Assert.Equal("Moez Ferjani", body.GetProperty("account").GetProperty("displayName").GetString());
        Assert.Equal("COUNTER-DEMO-01", body.GetProperty("account").GetProperty("counterCode").GetString());

        var agent = await AccountSessionClient.SignInAsync(factory, login, temporary);
        Assert.Equal("password_change_required", (await agent.GetFromJsonAsync<JsonElement>("/api/session")).GetProperty("pendingStep").GetString());

        // Le mot de passe provisoire n'est écrit nulle part en clair, et la liste ne montre ni empreinte ni secret.
        var list = await manager.GetStringAsync(Accounts);
        Assert.Contains(login, list, StringComparison.Ordinal);
        Assert.DoesNotContain("v1$", list, StringComparison.Ordinal);
        Assert.DoesNotContain(temporary, list, StringComparison.Ordinal);
        await using var db = factory.CreateDbContext();
        var audit = await db.AccountAuditLogs.AsNoTracking().Where(a => a.Action == AccountAuditActions.Created && db.Accounts.Any(x => x.Id == a.AccountId && x.Login == login)).SingleAsync();
        Assert.StartsWith("manager.", audit.Actor, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, "Nom", "INSPECTOR", null, "invalid_login")]
    [InlineData("ab", "Nom", "INSPECTOR", null, "invalid_login")]
    [InlineData("leïla", "Nom", "INSPECTOR", null, "invalid_login")]
    [InlineData("voyageur-505", "Nom", "INSPECTOR", null, "reserved_login")]
    [InlineData("SYSTEM", "Nom", "INSPECTOR", null, "reserved_login")]
    [InlineData("agent.ok", " ", "INSPECTOR", null, "invalid_display_name")]
    [InlineData("agent.ok", "Nom\u202Ecaché", "INSPECTOR", null, "invalid_display_name")]
    [InlineData("agent.ok", "Nom", "TRAVELLER", null, "invalid_role")]
    [InlineData("agent.ok", "Nom", "PLATFORM", null, "invalid_role")]
    [InlineData("agent.ok", "Nom", "ADMIN", null, "invalid_role")]
    [InlineData("agent.ok", "Nom", null, null, "invalid_role")]
    [InlineData("agent.ok", "Nom", "INSPECTOR", "COUNTER-DEMO-01", "counter_not_allowed")]
    [InlineData("agent.ok", "Nom", "COUNTER_CLERK", "TERMINAL-DEMO-01", "counter_not_found")]
    [InlineData("agent.ok", "Nom", "COUNTER_CLERK", "INCONNU", "counter_not_found")]
    public async Task ADM02_Creation_RefusesInvalidInput(string? login, string? displayName, string? role, string? counterCode, string error)
    {
        var response = await (await SignInAsAsync(AccountRoles.Manager)).PostAsJsonAsync(Accounts, new { login, displayName, role, counterCode });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(error, await ErrorAsync(response));
    }

    [Fact]
    public async Task ADM03_Login_IsNeverGivenTwice_EvenInAnotherCompanyOrAfterDisabling()
    {
        var other = await NewOrganizationAsync();
        var login = NewLogin();
        var admin = Admin();
        var created = await admin.PostAsJsonAsync(Accounts, new { login, displayName = "Premier", role = "INSPECTOR" });
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("account").GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync($"{Accounts}/{id}/disablement", new { reason = "Départ" })).StatusCode);
        foreach (var target in new[] { Accounts, $"/api/organizations/{other.Code}/accounts" })
        {
            var again = await admin.PostAsJsonAsync(target, new { login, displayName = "Second", role = "INSPECTOR" });
            Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
            Assert.Equal("login_taken", await ErrorAsync(again));
        }
    }

    [Fact]
    public async Task ADM04_Disabling_ClosesSessionsAtOnce_AndEnablingDoesNotReopenThem()
    {
        var manager = await SignInAsAsync(AccountRoles.Manager);
        var account = await AccountSessionClient.CreateAccountAsync(factory, AccountRoles.Inspector);
        var agent = await AccountSessionClient.SignInAsync(factory, account.Login);
        Assert.Equal(HttpStatusCode.OK, (await agent.GetAsync("/api/organizations/DEMO-TRANSIT/lines")).StatusCode);

        Assert.Equal("invalid_reason", await ErrorAsync(await manager.PostAsJsonAsync($"{Accounts}/{account.Id}/disablement", new { reason = " " })));
        Assert.Equal(HttpStatusCode.OK, (await manager.PostAsJsonAsync($"{Accounts}/{account.Id}/disablement", new { reason = "Congé long" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await agent.GetAsync("/api/organizations/DEMO-TRANSIT/lines")).StatusCode);
        Assert.Equal("account_already_disabled", await ErrorAsync(await manager.PostAsJsonAsync($"{Accounts}/{account.Id}/disablement", new { reason = "Encore" })));

        Assert.Equal(HttpStatusCode.OK, (await manager.PostAsJsonAsync($"{Accounts}/{account.Id}/enablement", new { reason = "Retour" })).StatusCode);
        Assert.Equal("account_already_active", await ErrorAsync(await manager.PostAsJsonAsync($"{Accounts}/{account.Id}/enablement", new { reason = "Encore" })));
        Assert.Equal(HttpStatusCode.Unauthorized, (await agent.GetAsync("/api/organizations/DEMO-TRANSIT/lines")).StatusCode);
        await AccountSessionClient.SignInAsync(factory, account.Login);
    }

    [Fact]
    public async Task ADM05_AccessReset_GivesANewTemporaryPasswordAndRemovesTheSecondFactor()
    {
        var manager = await SignInAsAsync(AccountRoles.Manager);
        var account = await AccountSessionClient.CreateAccountAsync(factory, AccountRoles.Accountant);
        await using (var db = factory.CreateDbContext())
        {
            var now = factory.SimulatedTime.GetUtcNow();
            await db.Accounts.Where(a => a.Id == account.Id).ExecuteUpdateAsync(a => a
                .SetProperty(x => x.SecondFactorSecret, "v1.x").SetProperty(x => x.SecondFactorEnabledAt, now).SetProperty(x => x.SecondFactorLastStep, 1L)
                .SetProperty(x => x.FailedAttempts, 7).SetProperty(x => x.LockedUntil, now.AddMinutes(4)));
        }
        var reset = await manager.PostAsJsonAsync($"{Accounts}/{account.Id}/access-reset", new { reason = "Téléphone perdu" });
        Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
        var temporary = (await reset.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("temporaryPassword").GetString()!;
        var agent = await AccountSessionClient.SignInAsync(factory, account.Login, temporary);
        Assert.Equal("password_change_required", (await agent.GetFromJsonAsync<JsonElement>("/api/session")).GetProperty("pendingStep").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await AccountSessionClient.NewBrowser(factory).PostAsJsonAsync("/api/session", new { login = account.Login, password = AccountSessionClient.Password })).StatusCode);
    }

    [Fact]
    public async Task ADM06_Counter_IsAssignedAndRemoved()
    {
        var manager = await SignInAsAsync(AccountRoles.Manager);
        var clerk = await AccountSessionClient.CreateAccountAsync(factory, AccountRoles.CounterClerk);
        var inspector = await AccountSessionClient.CreateAccountAsync(factory, AccountRoles.Inspector);
        Assert.Equal(HttpStatusCode.OK, (await manager.PutAsJsonAsync($"{Accounts}/{clerk.Id}/counter", new { counterCode = "COUNTER-DEMO-01" })).StatusCode);
        var session = await (await AccountSessionClient.SignInAsync(factory, clerk.Login)).GetFromJsonAsync<JsonElement>("/api/session");
        Assert.Equal("COUNTER-DEMO-01", session.GetProperty("counterCode").GetString());
        Assert.Equal(HttpStatusCode.OK, (await manager.PutAsJsonAsync($"{Accounts}/{clerk.Id}/counter", new { counterCode = (string?)null })).StatusCode);
        Assert.Equal("counter_not_allowed", await ErrorAsync(await manager.PutAsJsonAsync($"{Accounts}/{inspector.Id}/counter", new { counterCode = "COUNTER-DEMO-01" })));
    }

    [Fact]
    public async Task ADM07_Manager_CannotActOnTheirOwnAccount()
    {
        var account = await AccountSessionClient.CreateAccountAsync(factory, AccountRoles.Manager);
        var manager = await AccountSessionClient.SignInAsync(factory, account.Login);
        foreach (var action in new[] { "access-reset", "disablement", "enablement" })
            Assert.Equal("own_account", await ErrorAsync(await manager.PostAsJsonAsync($"{Accounts}/{account.Id}/{action}", new { reason = "Moi" })));
    }

    [Fact]
    public async Task ADM08_List_IsPagedByIdentifier()
    {
        var admin = Admin();
        for (var i = 0; i < 3; i++)
            await AccountSessionClient.CreateAccountAsync(factory, AccountRoles.Inspector);
        var seen = new List<long>();
        long? after = null;
        do
        {
            var page = await admin.GetFromJsonAsync<JsonElement>($"{Accounts}?limit=2{(after is null ? "" : $"&afterId={after}")}");
            seen.AddRange(page.GetProperty("items").EnumerateArray().Select(a => a.GetProperty("id").GetInt64()));
            after = page.GetProperty("nextAfterId").ValueKind == JsonValueKind.Null ? null : page.GetProperty("nextAfterId").GetInt64();
        } while (after is not null);
        Assert.Equal(seen.Order().Distinct(), seen);
        Assert.True(seen.Count >= 3);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync(Accounts + "?limit=0")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync(Accounts + "?limit=201")).StatusCode);
    }

    // ------------------------------------------------------------------ plateforme

    [Fact]
    public async Task ADM09_Platform_CreatesCompaniesAndTheirManagers_ButSeesNothingElse()
    {
        var platform = await SignInAsAsync(AccountRoles.Platform);
        var code = "ORG-" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
        Assert.Equal(HttpStatusCode.Created, (await platform.PostAsJsonAsync("/api/organizations", new { code, name = "Nouvelle société" })).StatusCode);
        var accounts = $"/api/organizations/{code}/accounts";
        Assert.Equal(HttpStatusCode.Created, (await platform.PostAsJsonAsync(accounts, new { login = NewLogin(), displayName = "Premier responsable", role = "MANAGER" })).StatusCode);
        Assert.Equal("invalid_role", await ErrorAsync(await platform.PostAsJsonAsync(accounts, new { login = NewLogin(), displayName = "Comptable", role = "ACCOUNTANT" })));

        await AccountSessionClient.CreateAccountAsync(factory, AccountRoles.Inspector);
        var list = await platform.GetFromJsonAsync<JsonElement>(Accounts);
        Assert.All(list.GetProperty("items").EnumerateArray(), a => Assert.Equal(AccountRoles.Manager, a.GetProperty("role").GetString()));
        var inspector = await AccountSessionClient.CreateAccountAsync(factory, AccountRoles.Inspector);
        Assert.Equal("account_not_found", await ErrorAsync(await platform.PostAsJsonAsync($"{Accounts}/{inspector.Id}/access-reset", new { reason = "Curiosité" })));
        Assert.Equal(HttpStatusCode.Forbidden, (await platform.GetAsync("/api/organizations/DEMO-TRANSIT/sales?limit=1")).StatusCode);
    }

    [Fact]
    public async Task ADM10_PlatformAccounts_ComeOnlyFromTheConfigurationToken()
    {
        var login = NewLogin();
        var created = await Admin().PostAsJsonAsync("/api/platform/accounts", new { login, displayName = "Plateforme" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(AccountRoles.Platform, (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("account").GetProperty("role").GetString());
        foreach (var role in new[] { AccountRoles.Platform, AccountRoles.Manager })
            Assert.Equal(HttpStatusCode.Forbidden, (await (await SignInAsAsync(role)).PostAsJsonAsync("/api/platform/accounts", new { login = NewLogin(), displayName = "x" })).StatusCode);
    }

    // ------------------------------------------------------------------ frontières entre sociétés

    [Fact]
    public async Task ADM11_Manager_NeverReachesAnotherCompany()
    {
        var other = await NewOrganizationAsync();
        var target = await AccountSessionClient.CreateAccountAsync(factory, AccountRoles.Inspector, other.Id);
        var manager = await SignInAsAsync(AccountRoles.Manager);
        foreach (var path in new[] { "accounts", "lines", "sales?limit=1", "terminals", "holidays", "profiles", "products", "price-grids", "sale-anomalies", "holders/1" })
        {
            foreach (var code in new[] { other.Code, other.Code.ToLowerInvariant(), "%20" + other.Code, "INCONNUE" })
            {
                var response = await manager.GetAsync($"/api/organizations/{code}/{path}");
                Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
                Assert.Equal("organization_not_found", await ErrorAsync(response));
            }
        }
        // Sa propre société en minuscules reste la sienne ; le compte d'une autre n'existe pas pour lui.
        Assert.Equal(HttpStatusCode.OK, (await manager.GetAsync("/api/organizations/demo-transit/terminals")).StatusCode);
        Assert.Equal("account_not_found", await ErrorAsync(await manager.PostAsJsonAsync($"{Accounts}/{target.Id}/disablement", new { reason = "Attaque" })));
        Assert.Equal("organization_not_found", await ErrorAsync(await manager.PostAsJsonAsync($"/api/organizations/{other.Code}/accounts/{target.Id}/disablement", new { reason = "Attaque" })));
    }

    [Fact]
    public async Task ADM12_CardsEquipmentAndLists_WithoutACompanyInTheAddress_StayInTheCompany()
    {
        var other = await NewOrganizationAsync();
        var uid = "04" + Guid.NewGuid().ToString("N")[..12].ToUpperInvariant();
        var terminal = "BORNE-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        await using (var db = factory.CreateDbContext())
        {
            db.Cards.Add(new TransitCard { OrganizationId = other.Id, Uid = uid, Label = "Carte d'ailleurs", Status = CardStatus.Active });
            db.EdgeAnomalies.Add(new Janus.Domain.EdgeSync.EdgeAnomaly { OrganizationId = other.Id, Type = Janus.Domain.EdgeSync.EdgeAnomalyTypes.All[0], TerminalId = terminal, DetectedAt = factory.SimulatedTime.GetUtcNow() });
            await db.SaveChangesAsync();
        }
        (await Admin().PostAsJsonAsync($"/api/organizations/{other.Code}/terminals", new { code = terminal, label = "Borne d'ailleurs" })).EnsureSuccessStatusCode();

        var manager = await SignInAsAsync(AccountRoles.Manager);
        foreach (var path in new[] { $"/api/cards/{uid}", $"/api/cards/{uid}/audit", $"/api/cards/{uid}/ledger", $"/api/cards/{uid}/holder", $"/api/cards/{uid}/replacement-plan", $"/api/simulator/cards/{uid}/presence" })
            Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.PutAsJsonAsync($"/api/cards/{uid}", new { status = "Revoked", reason = "Attaque" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.PostAsJsonAsync($"/api/cards/{uid}/loss-declarations", new { requestId = Guid.NewGuid(), reason = "LOST" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.PostAsJsonAsync($"/api/terminals/{terminal}/revocation", new { reason = "Attaque" })).StatusCode);
        Assert.Equal(0, (await manager.GetFromJsonAsync<JsonElement>($"/api/cards?q={uid}")).GetProperty("totalCount").GetInt32());
        Assert.Equal(0, (await manager.GetFromJsonAsync<JsonElement>($"/api/edge-anomalies?terminal={terminal}")).GetProperty("items").GetArrayLength());

        // Contrôle de la preuve : l'administrateur, lui, voit la carte, active et intacte, et l'anomalie.
        Assert.Equal("Active", (await Admin().GetFromJsonAsync<JsonElement>($"/api/cards/{uid}")).GetProperty("status").GetString());
        Assert.Equal(1, (await Admin().GetFromJsonAsync<JsonElement>($"/api/edge-anomalies?terminal={terminal}")).GetProperty("items").GetArrayLength());

        // La synthèse ne compte pas les cartes des autres sociétés.
        var stranger = await SignInAsAsync(AccountRoles.Manager, other.Id);
        Assert.Equal(1, (await stranger.GetFromJsonAsync<JsonElement>("/api/dashboard/summary")).GetProperty("totalCardsCount").GetInt32());
        Assert.Equal(HttpStatusCode.OK, (await stranger.GetAsync($"/api/cards/{uid}")).StatusCode);
    }

    [Fact]
    public async Task ADM13_SuspendedCompany_LosesItsSessionsAndItsLogins()
    {
        var other = await NewOrganizationAsync();
        var account = await AccountSessionClient.CreateAccountAsync(factory, AccountRoles.Manager, other.Id);
        var manager = await AccountSessionClient.SignInAsync(factory, account.Login);
        await using (var owner = factory.CreateMigrationDbContext())
        {
            await owner.Organizations.Where(o => o.Id == other.Id).ExecuteUpdateAsync(o => o.SetProperty(x => x.Status, OrganizationStatus.Suspended));
        }
        Assert.Equal("organization_suspended", await ErrorAsync(await manager.GetAsync("/api/dashboard/summary")));
        Assert.Equal("organization_suspended", await ErrorAsync(await AccountSessionClient.NewBrowser(factory).PostAsJsonAsync("/api/session", new { login = account.Login, password = AccountSessionClient.Password })));
        Assert.Equal("organization_suspended", await ErrorAsync(await Admin().PostAsJsonAsync($"/api/organizations/{other.Code}/accounts", new { login = NewLogin(), displayName = "x", role = "MANAGER" })));
    }

    // ------------------------------------------------------------------ droits de chaque rôle sur chaque route

    /// <summary>Routes ouvertes sans identité : la liste est fermée, une route ajoutée sans droit fait échouer le test.</summary>
    private static readonly string[] AnonymousRoutes =
        ["GET /health", "GET /health/live", "GET /health/ready", "GET /api/session", "POST /api/session", "GET /api/session/demo-accounts", "POST /api/mobile/session",
         "GET /api/online/catalog", "POST /api/online/accounts", "GET /api/simulated-payments/{paymentId}", "POST /api/simulated-payments/{paymentId}"];

    private static readonly string[] EquipmentPolicies = [JanusPolicies.TerminalOnly, JanusPolicies.CounterOnly, JanusPolicies.CardsRead, JanusPolicies.ListsRead, JanusPolicies.EquipmentSelf, JanusPolicies.MetricsScrape];

    private IEnumerable<(string Method, string Pattern, RouteEndpoint Endpoint)> Routes() =>
        factory.Services.GetServices<EndpointDataSource>().SelectMany(s => s.Endpoints).OfType<RouteEndpoint>()
            .SelectMany(e => (e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["GET"]).Select(m => (m, "/" + e.RoutePattern.RawText!.Trim('/'), e)));

    [Fact]
    public void ADM14_EveryRoute_AsksForAnExplicitRight()
    {
        _ = factory.CreateClient();
        var routes = Routes().ToList();
        Assert.True(routes.Count > 50);
        foreach (var (method, pattern, endpoint) in routes)
        {
            var name = $"{method} {pattern}";
            // Route de panne volontaire, montée en Development seulement (SecurityHardeningTests).
            if (pattern == "/test-fault/unhandled-exception")
                continue;
            if (endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null || endpoint.Metadata.GetMetadata<IAuthorizeData>() is null && endpoint.Metadata.GetMetadata<AuthorizationPolicy>() is null)
            {
                Assert.True(AnonymousRoutes.Contains(name), $"{name} is open to everyone.");
                continue;
            }
            foreach (var policy in endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Select(a => a.Policy).Where(p => p is not null))
                Assert.True(AccountPermissions.All.Contains(policy) || EquipmentPolicies.Contains(policy), $"{name} uses an unknown policy {policy}.");
        }
    }

    [Theory]
    [InlineData(AccountRoles.Manager)]
    [InlineData(AccountRoles.CounterClerk)]
    [InlineData(AccountRoles.Inspector)]
    [InlineData(AccountRoles.Accountant)]
    [InlineData(AccountRoles.Traveller)]
    [InlineData(AccountRoles.Platform)]
    public async Task ADM15_EachRole_ReachesItsRoutesAndOnlyThem(string role) => await CheckRightsAsync(await SignInAsAsync(role), role);

    /// <summary>Un téléphone a exactement les droits du rôle, ni plus ni moins (ADR-014).</summary>
    [Theory]
    [InlineData(AccountRoles.Inspector)]
    [InlineData(AccountRoles.Traveller)]
    public async Task ADM15b_APhone_HasTheRightsOfItsRoleAndNoOthers(string role)
    {
        using var phone = await TestPhone.OfAsync(factory, role);
        await CheckRightsAsync(phone.Http, role);
    }

    private async Task CheckRightsAsync(HttpClient browser, string role)
    {
        var rights = AccountPermissions.Of(role);
        var checkedRoutes = 0;
        foreach (var (method, pattern, endpoint) in Routes().ToList())
        {
            var policies = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Select(a => a.Policy).Where(p => p is not null).ToList();
            // La déconnexion fermerait la session du test ; elle a son propre test (ACC11).
            if (policies.Count == 0 || pattern is "/api/session/end" or "/api/mobile/session/end")
                continue;
            var allowed = policies.All(p => rights.Contains(p!) || p == JanusPolicies.CardsRead && rights.Contains(AccountPermissions.TerminalWorkshop));
            var path = pattern.Replace("{organizationCode}", "DEMO-TRANSIT", StringComparison.Ordinal);
            path = NumericParameter().Replace(path, "987654321");
            path = TextParameter().Replace(path, "INCONNU-0");
            using var request = new HttpRequestMessage(new HttpMethod(method), path);
            if (method is not "GET")
                request.Content = new StringContent("{}", Encoding.UTF8, "application/json");
            var response = await browser.SendAsync(request);
            var forbidden = response.StatusCode == HttpStatusCode.Forbidden && await ErrorAsync(response) == "forbidden";
            Assert.True(allowed != forbidden, $"{role} {method} {pattern}: {(int)response.StatusCode}, expected {(allowed ? "allowed" : "forbidden")}");
            Assert.NotEqual(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.True((int)response.StatusCode < 500 || response.StatusCode == HttpStatusCode.ServiceUnavailable, $"{role} {method} {pattern}: {(int)response.StatusCode}");
            checkedRoutes++;
        }
        Assert.True(checkedRoutes > 45, checkedRoutes.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    // ------------------------------------------------------------------ jetons de configuration et démarrage

    [Fact]
    public async Task ADM16_AdministrationToken_CanBeSwitchedOff()
    {
        using var off = new JanusApiFactory();
        off.ExtraSettings["AdminAuth:Enabled"] = "false";
        var client = off.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", JanusApiFactory.AdminToken);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/organizations")).StatusCode);
        var manager = await AccountSessionClient.SignInAsAsync(off, AccountRoles.Manager);
        Assert.Equal(HttpStatusCode.OK, (await manager.GetAsync("/api/dashboard/summary")).StatusCode);
    }

    [Fact]
    public async Task ADM17_DemoAccounts_ExistOnlyWhenAPasswordIsConfigured()
    {
        Assert.Equal("[]", await factory.CreateClient().GetStringAsync("/api/session/demo-accounts"));

        using var demo = new JanusApiFactory();
        demo.ExtraSettings["Accounts:DemoPassword"] = "demo-grand-tunis-2026";
        var accounts = await demo.CreateClient().GetFromJsonAsync<JsonElement>("/api/session/demo-accounts");
        Assert.Equal(5, accounts.GetArrayLength());
        foreach (var account in accounts.EnumerateArray())
        {
            var browser = await AccountSessionClient.SignInAsync(demo, account.GetProperty("login").GetString()!, account.GetProperty("password").GetString()!);
            Assert.Equal(account.GetProperty("role").GetString(), (await browser.GetFromJsonAsync<JsonElement>("/api/session")).GetProperty("role").GetString());
        }
        // Un second démarrage ne recrée rien.
        using var again = new JanusApiFactory();
        again.ExtraSettings["Accounts:DemoPassword"] = "demo-grand-tunis-2026";
        _ = again.CreateClient();
        await using var db = again.CreateDbContext();
        Assert.Equal(1, await db.Accounts.CountAsync(a => a.Login == "leila.hamdi"));
    }

    [GeneratedRegex(@"\{\w+:(?:long|int)\}")]
    private static partial Regex NumericParameter();

    [GeneratedRegex(@"\{\w+\}")]
    private static partial Regex TextParameter();
}
