using System.Net.Http.Json;
using System.Text.Json;
using Janus.Domain.Accounts;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Tests;

/// <summary>
/// Navigateur d'une personne connectée : cookie de session gardé, jeton anti-CSRF joint à chaque écriture. L'adresse est en
/// HTTPS, sinon le cookie <c>Secure</c> n'est jamais renvoyé.
/// </summary>
internal static class AccountSessionClient
{
    public const string Password = "le tramway vert part à midi";

    /// <summary>Client sans session, avec un pot à cookies neuf.</summary>
    public static HttpClient NewBrowser(WebApplicationFactory<Program> factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = true, AllowAutoRedirect = false });

    /// <summary>Crée un compte directement en base et ouvre sa session.</summary>
    public static async Task<HttpClient> SignInAsAsync(JanusApiFactory factory, string role, int organizationId = 1)
    {
        var account = await CreateAccountAsync(factory, role, organizationId);
        return await SignInAsync(factory, account.Login);
    }

    /// <summary>Compte prêt à l'emploi : mot de passe choisi, aucune étape en attente.</summary>
    public static async Task<Account> CreateAccountAsync(JanusApiFactory factory, string role, int organizationId = 1)
    {
        await using var db = factory.CreateDbContext();
        var now = factory.SimulatedTime.GetUtcNow();
        long? holderId = null;
        if (role == AccountRoles.Traveller)
        {
            var holder = new Janus.Domain.Holders.Holder
            {
                OrganizationId = organizationId, RequestId = Guid.NewGuid(), LastName = "Trabelsi", FirstName = "Amira",
                BirthDate = new DateOnly(2004, 3, 14), IdentityRevision = 1, CreatedAt = now, CreatedBy = "TEST"
            };
            db.Holders.Add(holder);
            await db.SaveChangesAsync();
            holderId = holder.Id;
        }
        var account = new Account
        {
            OrganizationId = role == AccountRoles.Platform ? null : organizationId,
            Login = $"{role.ToLowerInvariant().Replace('_', '-')}.{Guid.NewGuid():N}",
            DisplayName = role == AccountRoles.Traveller ? null : "Personne de test",
            Role = role,
            HolderId = holderId,
            PasswordHash = Hash.Value,
            PasswordChangedAt = now,
            CreatedAt = now,
            CreatedBy = "TEST"
        };
        db.Accounts.Add(account);
        await db.SaveChangesAsync();
        return account;
    }

    /// <summary>Connexion par la vraie route.</summary>
    public static async Task<HttpClient> SignInAsync(WebApplicationFactory<Program> factory, string login, string password = Password, string? code = null)
    {
        var browser = NewBrowser(factory);
        var response = await browser.PostAsJsonAsync("/api/session", new { login, password, code });
        response.EnsureSuccessStatusCode();
        await UseCsrfTokenAsync(browser, response);
        return browser;
    }

    /// <summary>Cookie de session posé par une réponse, sans ses attributs ; le cookie de l'appareil, posé avec lui, n'ouvre rien.</summary>
    public static string SessionCookieOf(HttpResponseMessage response) =>
        response.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("__Host-janus=", StringComparison.Ordinal)).Split(';')[0];

    /// <summary>Retient le jeton anti-CSRF rendu par la connexion ou un changement de mot de passe.</summary>
    public static async Task<JsonElement> UseCsrfTokenAsync(HttpClient browser, HttpResponseMessage response)
    {
        var session = await response.Content.ReadFromJsonAsync<JsonElement>();
        browser.DefaultRequestHeaders.Remove("X-Janus-Csrf");
        browser.DefaultRequestHeaders.Add("X-Janus-Csrf", session.GetProperty("csrfToken").GetString());
        return session;
    }

    // Une seule empreinte pour tous les comptes de test : le calcul est volontairement lent.
    private static readonly Lazy<string> Hash = new(() => PasswordHash.Create(Password));
}
