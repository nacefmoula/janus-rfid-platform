using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Janus.Api.Configuration;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Observability;
using Janus.Domain.Accounts;
using Janus.Domain.Terminals;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Janus.Api.Security;

/// <summary>
/// Authentification Bearer. Administrateur et collecteur de métriques : jetons de configuration comparés en temps constant.
/// Bornes (Lot 5A) : jeton opaque recherché par son empreinte SHA-256 dans <c>Terminals</c> (aucun cache : une révocation
/// est effective dès son COMMIT), puis règle <see cref="TerminalAccessPolicy"/> (révocation, expiration, organisation suspendue) et
/// règle <see cref="EquipmentCredentialPolicy"/> (ADR-012 : le certificat client qui va avec le jeton).
/// Comptes (ADR-011) : sans en-tête Authorization, la session du cookie est reconnue par <see cref="AccountSessionAuthenticator"/>.
/// Applications mobiles (ADR-014) : « DPoP » et une preuve signée par la clé du téléphone (<see cref="DeviceProofGuard"/>).
/// L'authentification a lieu avant la transaction financière : une requête authentifiée juste avant une révocation peut encore aboutir.
/// </summary>
public class JanusTokenAuthHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    public const string SchemeName = "JanusToken";
    public const string AuthFailureRecordedItemKey = "JanusAuthFailureRecorded";

    /// <summary>Schéma de l'en-tête Authorization d'une application mobile (RFC 9449).</summary>
    private const string DeviceScheme = "DPoP ";

    /// <summary>Droits du jeton d'administration : tous ceux des comptes, sauf ceux d'une personne sur son propre compte.</summary>
    private static readonly string[] AdminPermissions =
        [.. AccountPermissions.All.Except([AccountPermissions.Self], StringComparer.Ordinal), "cards:read", "metrics:scrape"];

    /// <summary>Droits d'une borne et d'un guichet ; jamais ceux de l'autre (lot 7.2a, G2, G14).</summary>
    private static readonly string[] TerminalPermissions = ["validations:create", "cards:read", "lists:read", JanusPolicies.EquipmentSelf];
    private static readonly string[] CounterPermissions = ["sales:upload", "catalog:read", "replacement-plan:read", "card-check:read", JanusPolicies.EquipmentSelf];

    private readonly IConfiguration _configuration;
    private readonly TimeProvider _timeProvider;

    public JanusTokenAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder,
        IConfiguration configuration,
        TimeProvider timeProvider)
        : base(options, logger, encoder)
    {
        _configuration = configuration;
        _timeProvider = timeProvider;
    }

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        // Un en-tête Authorization l'emporte toujours : un équipement ou un script n'utilise jamais le cookie d'une personne.
        if (string.IsNullOrWhiteSpace(Request.Headers.Authorization) && SessionCookie.Read(Request) is { } sessionToken)
        {
            return await AuthenticateSessionAsync(sessionToken, keyThumbprint: null);
        }
        if (Request.Headers.Authorization is [{ } deviceHeader] && deviceHeader.StartsWith(DeviceScheme, StringComparison.OrdinalIgnoreCase))
        {
            return await AuthenticateDeviceAsync(deviceHeader[DeviceScheme.Length..].Trim());
        }

        var staticResult = AuthenticateStaticOrRejectMalformed(out var suppliedToken);
        if (staticResult is not null)
        {
            return staticResult;
        }

        return await AuthenticateTerminalAsync(suppliedToken!);
    }

    private async Task<AuthenticateResult> AuthenticateSessionAsync(string sessionToken, string? keyThumbprint)
    {
        var authenticator = Context.RequestServices.GetRequiredService<AccountSessionAuthenticator>();
        var (principal, refusal) = await authenticator.AuthenticateAsync(sessionToken, keyThumbprint, SchemeName, Context.RequestAborted);
        return principal is not null ? AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName)) : RefuseSession(refusal!);
    }

    /// <summary>Session d'une application mobile (ADR-014) : le jeton, et la preuve signée par la clé du téléphone.</summary>
    private async Task<AuthenticateResult> AuthenticateDeviceAsync(string token)
    {
        var guard = Context.RequestServices.GetRequiredService<DeviceProofGuard>();
        if (!SessionToken.HasValidShape(token, SessionToken.MobilePrefix))
        {
            return RefuseSession("invalid_token");
        }
        var (proof, refusal) = guard.Check(Request, token);
        if (proof is null)
        {
            return RefuseSession(refusal!);
        }
        var result = await AuthenticateSessionAsync(token, proof.KeyThumbprint);
        return !result.Succeeded || guard.Accept(proof) ? result : RefuseSession(DeviceProofGuard.Replayed);
    }

    private AuthenticateResult RefuseSession(string reason)
    {
        RecordAuthFailure(SecurityPathHelper.NormalizeEndpoint(Request.Path), reason, "account session refused");
        return AuthenticateResult.Fail("Session refused.");
    }

    private AuthenticateResult? AuthenticateStaticOrRejectMalformed(out string? suppliedToken)
    {
        suppliedToken = null;

        if (!Request.Headers.TryGetValue("Authorization", out var authHeaderValues))
        {
            return AuthenticateResult.NoResult();
        }

        var rawHeader = authHeaderValues.ToString();
        if (string.IsNullOrWhiteSpace(rawHeader))
        {
            return AuthenticateResult.NoResult();
        }

        var trimmedHeader = rawHeader.Trim();
        var normalizedEndpoint = SecurityPathHelper.NormalizeEndpoint(Request.Path);

        // Cas 1 : "Bearer" seul sans jeton (en-tête malformé / Bearer vide)
        if (trimmedHeader.Equals("Bearer", StringComparison.OrdinalIgnoreCase))
        {
            RecordAuthFailure(normalizedEndpoint, "malformed_header", "empty Bearer token");
            return AuthenticateResult.Fail("Malformed Authorization header: empty Bearer token.");
        }

        // Cas 2 : Schéma d'authentification autre que Bearer (ex: Basic, Digest...)
        if (!trimmedHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            RecordAuthFailure(normalizedEndpoint, "non_bearer", "unsupported authentication scheme");
            return AuthenticateResult.Fail("Unsupported authentication scheme. Bearer token required.");
        }

        // Cas 3 : Préfixe "Bearer " présent mais jeton vide ou contenant des espaces internes
        suppliedToken = trimmedHeader[7..].Trim();
        if (string.IsNullOrEmpty(suppliedToken) || suppliedToken.Any(char.IsWhiteSpace))
        {
            RecordAuthFailure(normalizedEndpoint, "malformed_header", "malformed or empty Bearer token value");
            return AuthenticateResult.Fail("Malformed Bearer token.");
        }

        var adminExpected = _configuration["AdminAuth:DemoToken"];
        var scrapeExpected = _configuration["MetricsAuth:ScrapeToken"];

        // 3. Admin
        if (AccountsConfiguration.IsAdminTokenEnabled(_configuration) && CheckToken(suppliedToken, adminExpected))
        {
            var principal = CreatePrincipal("ADMIN", JanusRoles.Admin, AdminPermissions);
            var ticket = new AuthenticationTicket(principal, SchemeName);
            return AuthenticateResult.Success(ticket);
        }

        // 4. Prometheus Scraper dédié (droits minimaux strictement limités à metrics:scrape)
        if (!string.IsNullOrEmpty(scrapeExpected) && CheckToken(suppliedToken, scrapeExpected))
        {
            var principal = CreatePrincipal("PROMETHEUS-SCRAPER", "Scraper", ["metrics:scrape"]);
            var ticket = new AuthenticationTicket(principal, SchemeName);
            return AuthenticateResult.Success(ticket);
        }

        // Bornes : résolution en base (voir AuthenticateTerminalAsync)
        return null;
    }

    private async Task<AuthenticateResult> AuthenticateTerminalAsync(string suppliedToken)
    {
        var normalizedEndpoint = SecurityPathHelper.NormalizeEndpoint(Request.Path);
        var tokenHash = TerminalToken.ComputeHash(suppliedToken);
        var db = Context.RequestServices.GetRequiredService<JanusDbContext>();

        // ADR-012 : le jeton de l'enrôlement, ou un jeton remis depuis.
        var used = await db.EquipmentCredentials.AsNoTracking().SingleOrDefaultAsync(c => c.TokenHash == tokenHash, Context.RequestAborted);
        var terminal = await db.Terminals.AsNoTracking()
            .Where(t => used == null ? t.TokenHash == tokenHash : t.Id == used.TerminalId)
            .Join(db.Organizations, t => t.OrganizationId, o => o.Id, (t, o) => new
            {
                t.Id,
                t.Code,
                t.OrganizationId,
                OrganizationCode = o.Code,
                t.Status,
                t.ExpiresAt,
                t.EquipmentType,
                OrganizationStatus = o.Status
            })
            .SingleOrDefaultAsync(Context.RequestAborted);

        // Cas 4 : Jeton Bearer inconnu / invalide
        if (terminal is null)
        {
            RecordAuthFailure(normalizedEndpoint, "invalid_token", "invalid token");
            return AuthenticateResult.Fail("Invalid authentication token.");
        }

        var now = _timeProvider.GetUtcNow();
        var access = TerminalAccessPolicy.Evaluate(terminal.Status, used?.ExpiresAt ?? terminal.ExpiresAt, terminal.OrganizationStatus, now);
        var certificateRequired = Context.RequestServices.GetRequiredService<EquipmentTlsSettings>().Required;
        var later = access == TerminalAccessDecision.Allowed ? await LaterCredentialsAsync(db, terminal.Id, used?.Id ?? 0) : [];
        var decision = EquipmentCredentialPolicy.Evaluate(used, later, ClientCertificate.ThumbprintOf(Context), certificateRequired, now);
        if ((TerminalAccessPolicy.ToFailureReason(access) ?? EquipmentCredentialPolicy.ToFailureReason(decision)) is { } reason)
        {
            // Raison bornée (liste fermée) ; le code de la borne n'apparaît que dans le journal, jamais dans les métriques.
            RecordAuthFailure(normalizedEndpoint, reason, $"terminal access refused ({terminal.Code})");
            return AuthenticateResult.Fail("Terminal access refused.");
        }

        var isCounter = terminal.EquipmentType == EquipmentTypes.Counter;
        // Un jeton encore sans certificat, là où il en faut un, ne permet que de le demander.
        string[] permissions = decision == EquipmentCredentialDecision.CertificateRequestOnly
            ? [JanusPolicies.EquipmentSelf]
            : isCounter ? CounterPermissions : TerminalPermissions;
        var principal = CreatePrincipal(terminal.Code, isCounter ? JanusRoles.Counter : JanusRoles.Terminal, permissions);
        var identity = (ClaimsIdentity)principal.Identity!;
        identity.AddClaim(new Claim(JanusClaims.OrganizationId, terminal.OrganizationId.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        identity.AddClaim(new Claim(JanusClaims.OrganizationCode, terminal.OrganizationCode));
        return AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName));
    }

    /// <summary>
    /// Ce qui a remplacé ces identifiants : le premier suivant, et une remise à zéro s'il y en a une. La règle n'a besoin de rien
    /// d'autre : un équipement renouvelé mille fois ne coûte pas plus cher qu'un neuf.
    /// </summary>
    private async Task<IReadOnlyCollection<EquipmentCredential>> LaterCredentialsAsync(JanusDbContext db, int terminalId, long usedId)
    {
        var later = db.EquipmentCredentials.AsNoTracking().Where(c => c.TerminalId == terminalId && c.Id > usedId).OrderBy(c => c.Id);
        if (await later.FirstOrDefaultAsync(Context.RequestAborted) is not { } first)
            return [];
        var reset = await later.FirstOrDefaultAsync(c => c.Kind == EquipmentCredentialKinds.Reset, Context.RequestAborted);
        return reset is null || reset.Id == first.Id ? [first] : [first, reset];
    }

    private void RecordAuthFailure(string normalizedEndpoint, string reason, string logDetail)
    {
        Context.Items[AuthFailureRecordedItemKey] = reason;
        JanusMetrics.SecurityAuthFailuresTotal.Add(1,
            new KeyValuePair<string, object?>("endpoint", normalizedEndpoint),
            new KeyValuePair<string, object?>("reason", reason));

        Logger.LogWarning("Authentication failure ({Reason} - {Detail}) for endpoint {Endpoint}",
            reason, logDetail, normalizedEndpoint);
    }

    private static ClaimsPrincipal CreatePrincipal(string name, string role, string[] permissions)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, name),
            new(ClaimTypes.Name, name),
            new(ClaimTypes.Role, role)
        };
        foreach (var perm in permissions)
        {
            claims.Add(new Claim(JanusClaims.Permission, perm));
        }

        var identity = new ClaimsIdentity(claims, SchemeName);
        return new ClaimsPrincipal(identity);
    }

    private static bool CheckToken(string? supplied, string? expected)
    {
        if (string.IsNullOrEmpty(supplied) || string.IsNullOrEmpty(expected)) return false;
        return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(supplied), Encoding.UTF8.GetBytes(expected));
    }
}
