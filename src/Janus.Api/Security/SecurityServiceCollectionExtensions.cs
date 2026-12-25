using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Threading.RateLimiting;
using Janus.Api.Configuration;
using Janus.Api.Features.Accounts;
using Janus.Domain.Accounts;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HostFiltering;
using Microsoft.AspNetCore.HttpOverrides;

namespace Janus.Api.Security;

/// <summary>Enregistrement et activation des services de sécurité (proxy de confiance, limitation de débit, authN/authZ).</summary>
public static class SecurityServiceCollectionExtensions
{
    /// <summary>Ajoute ForwardedHeaders strict, rate limiting, authentification Bearer et politiques d'autorisation.</summary>
    public static IServiceCollection AddJanusSecurity(this IServiceCollection services)
    {
        services.AddTrustedForwardedHeaders();
        services.AddPublicHosts();
        services.AddJanusRateLimiting();

        // SEC-02: Authentification et Autorisation centralisées ASP.NET Core
        services.AddAuthentication(JanusTokenAuthHandler.SchemeName)
            .AddScheme<AuthenticationSchemeOptions, JanusTokenAuthHandler>(JanusTokenAuthHandler.SchemeName, null);

        var policies = services.AddAuthorizationBuilder()
            .AddPolicy(JanusPolicies.TerminalOnly, p => p.RequireRole(JanusRoles.Terminal).RequireClaim(JanusClaims.Permission, "validations:create"))
            .AddPolicy(JanusPolicies.CounterOnly, p => p.RequireRole(JanusRoles.Counter).RequireClaim(JanusClaims.Permission, "sales:upload"))
            .AddPolicy(JanusPolicies.CardsRead, p => p.RequireClaim(JanusClaims.Permission, "cards:read", AccountPermissions.TerminalWorkshop))
            .AddPolicy(JanusPolicies.ListsRead, p => p.RequireRole(JanusRoles.Terminal).RequireClaim(JanusClaims.Permission, "lists:read"))
            .AddPolicy(JanusPolicies.EquipmentSelf, p => p.RequireRole(JanusRoles.Terminal, JanusRoles.Counter).RequireClaim(JanusClaims.Permission, JanusPolicies.EquipmentSelf))
            .AddPolicy(JanusPolicies.MetricsScrape, p => p.RequireClaim(JanusClaims.Permission, "metrics:scrape"));
        // ADR-011 : une politique par droit, du même nom. Une route exige un droit, jamais un rôle.
        foreach (var permission in AccountPermissions.All)
            policies.AddPolicy(permission, p => p.RequireClaim(JanusClaims.Permission, permission));

        services.AddSingleton(provider => AccountsConfiguration.Read(provider.GetRequiredService<IConfiguration>(), provider.GetRequiredService<IHostEnvironment>()));
        services.AddSingleton<SecondFactorProtector>();
        // ADR-012 : autorité des certificats d'équipement et clé des listes signées.
        services.AddSingleton(provider => EquipmentTlsConfiguration.Read(provider.GetRequiredService<IConfiguration>(), provider.GetRequiredService<IHostEnvironment>()));
        services.AddSingleton<EquipmentCertificateAuthority>();
        services.AddSingleton<ListSigner>();
        services.AddSingleton<DeviceProofGuard>();
        services.AddSingleton<PasswordVerifier>();
        services.AddSingleton<StrangerThrottle>();
        services.AddScoped<AccountSessionAuthenticator>();
        services.AddSingleton<IAuthorizationMiddlewareResultHandler, JanusAuthorizationMiddlewareResultHandler>();
        return services;
    }

    /// <summary>
    /// Active ForwardedHeaders uniquement si des proxies ou réseaux de confiance sont configurés (REV-03).
    /// À appeler après UseRouting et avant UseAuthentication.
    /// </summary>
    public static IApplicationBuilder UseJanusTrustedForwardedHeaders(this IApplicationBuilder app, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (!string.IsNullOrWhiteSpace(configuration["ReverseProxy:TrustedProxies"]) ||
            !string.IsNullOrWhiteSpace(configuration["ReverseProxy:TrustedNetworks"]))
        {
            app.UseWhen(ctx => ctx.Connection.RemoteIpAddress is not null, branch => branch.UseForwardedHeaders());
        }

        return app;
    }

    /// <summary>
    /// Noms publics du serveur (<c>ReverseProxy:PublicHosts</c>, séparés par des virgules). Une demande pour un autre nom est refusée avant
    /// tout traitement : l'adresse signée par un téléphone est alors toujours celle d'ici. Vide en développement : tous les noms.
    /// </summary>
    private static void AddPublicHosts(this IServiceCollection services) =>
        services.AddOptions<HostFilteringOptions>().Configure<IConfiguration>((options, configuration) =>
        {
            var hosts = (configuration["ReverseProxy:PublicHosts"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (hosts.Length > 0)
                options.AllowedHosts = [.. hosts.Distinct(StringComparer.OrdinalIgnoreCase)];
        });

    // REV-03: Configuration stricte de ForwardedHeaders (uniquement proxies et réseaux explicitement approuvés)
    private static void AddTrustedForwardedHeaders(this IServiceCollection services)
    {
        services.AddOptions<ForwardedHeadersOptions>().Configure<IConfiguration>((options, config) =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.ForwardLimit = 1;
            options.KnownProxies.Clear();
            options.KnownIPNetworks.Clear();

            var trustedProxies = config["ReverseProxy:TrustedProxies"];
            if (!string.IsNullOrWhiteSpace(trustedProxies))
            {
                foreach (var ipStr in trustedProxies.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (IPAddress.TryParse(ipStr, out var ip))
                        options.KnownProxies.Add(ip);
                }
            }

            var trustedNetworks = config["ReverseProxy:TrustedNetworks"];
            if (!string.IsNullOrWhiteSpace(trustedNetworks))
            {
                foreach (var cidr in trustedNetworks.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    var parts = cidr.Split('/');
                    if (parts.Length == 2 && IPAddress.TryParse(parts[0], out var prefix) && int.TryParse(parts[1], out var prefixLen))
                        options.KnownIPNetworks.Add(new System.Net.IPNetwork(prefix, prefixLen));
                }
            }
        });
    }

    // SEC-07 / REV-03 / REV-04: Rate Limiting à deux niveaux (pré-auth par source réseau fiable pour anonymes + post-auth par identité authentifiée)
    // Paramètres initiaux calibrés vis-à-vis du pool Npgsql par défaut (MaxPoolSize=100) :
    // - Admin : 15 req/s par identité administrative
    // - Lectures / observation : 60 req/s par identité authentifiée
    private static void AddJanusRateLimiting(this IServiceCollection services)
    {
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = async (context, token) =>
            {
                context.HttpContext.Response.ContentType = "application/json";
                var delay = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter) ? retryAfter : TimeSpan.FromSeconds(1);
                context.HttpContext.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(delay.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
                await context.HttpContext.Response.WriteAsync(
                    JsonSerializer.Serialize(new { error = "rate_limit_exceeded", message = "Too many requests. Please retry later." }),
                    token);
            };

            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
            {
                // Les requêtes authentifiées sont gouvernées par leurs politiques dédiées par identité (ne partagent jamais le quota anonyme)
                if (httpContext.User.Identity?.IsAuthenticated == true)
                {
                    return RateLimitPartition.GetNoLimiter("authenticated");
                }

                var remoteIp = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown_ip";
                return RateLimitPartition.GetSlidingWindowLimiter($"anon:{remoteIp}", _ =>
                    SlidingWindowPerSecond(ConfigurationReader.GetPositiveInt(
                        httpContext.RequestServices.GetRequiredService<IConfiguration>(),
                        "RateLimiting:AnonymousPermitLimit", "ANONYMOUS_PERMIT_LIMIT", 30)));
            });

            options.AddPolicy(JanusRateLimitPolicies.Admin, httpContext =>
                PerIdentitySlidingWindow(httpContext, "admin", "unknown_admin", "RateLimiting:AdminPermitLimit", "ADMIN_PERMIT_LIMIT", 15));

            options.AddPolicy(JanusRateLimitPolicies.CardsRead, httpContext =>
                PerIdentitySlidingWindow(httpContext, "read", "unknown_reader", "RateLimiting:CardsReadPermitLimit", "CARDS_READ_PERMIT_LIMIT", 60));

            // ADR-011 : essais de connexion par adresse d'origine, en plus de l'attente propre à chaque compte.
            // Le site et les téléphones ont chacun leur compte : une rafale de l'un ne ferme pas la porte à l'autre.
            options.AddPolicy(JanusRateLimitPolicies.Login, httpContext =>
                PerMinute(httpContext, $"login:{SignInOrigin.NetworkOf(httpContext)}", "RateLimiting:LoginPermitLimit", "LOGIN_PERMIT_LIMIT", 60));
            // Inscription en ligne : comptée par heure et à part, pour qu'un robot ne remplisse pas le fichier des clients et ne ferme pas la
            // connexion aux autres. Un opérateur mobile met beaucoup d'abonnés derrière une même adresse : la limite reste large.
            options.AddPolicy(JanusRateLimitPolicies.SignUp, httpContext =>
                PerMinute(httpContext, $"sign-up:{SignInOrigin.NetworkOf(httpContext)}", "RateLimiting:SignUpPermitLimit", "SIGN_UP_PERMIT_LIMIT", 30, minutes: 60));
            options.AddPolicy(JanusRateLimitPolicies.MobileLogin, httpContext =>
                PerMinute(httpContext, $"mobile-login:{SignInOrigin.NetworkOf(httpContext)}", "RateLimiting:MobileLoginPermitLimit", "MOBILE_LOGIN_PERMIT_LIMIT", 120));
            options.AddPolicy(JanusRateLimitPolicies.Password, httpContext =>
                PerMinute(httpContext, $"password:{httpContext.User.Identity?.Name ?? SignInOrigin.NetworkOf(httpContext)}", "RateLimiting:PasswordPermitLimit", "PASSWORD_PERMIT_LIMIT", 10));
        });
    }

    private static RateLimitPartition<string> PerMinute(HttpContext httpContext, string partition, string configKey, string envKey, int defaultLimit, int minutes = 1) =>
        RateLimitPartition.GetSlidingWindowLimiter(partition, _ => new SlidingWindowRateLimiterOptions
        {
            PermitLimit = ConfigurationReader.GetPositiveInt(httpContext.RequestServices.GetRequiredService<IConfiguration>(), configKey, envKey, defaultLimit),
            Window = TimeSpan.FromMinutes(minutes),
            SegmentsPerWindow = 6,
            QueueLimit = 0,
            AutoReplenishment = true
        });

    private static RateLimitPartition<string> PerIdentitySlidingWindow(HttpContext httpContext, string prefix, string unknownName, string configKey, string envKey, int defaultLimit)
    {
        if (httpContext.User.Identity?.IsAuthenticated != true)
        {
            return RateLimitPartition.GetNoLimiter("unauth_pass_to_authz");
        }

        var partitionKey = $"{prefix}:{httpContext.User.Identity.Name ?? unknownName}";
        return RateLimitPartition.GetSlidingWindowLimiter(partitionKey, _ =>
            SlidingWindowPerSecond(ConfigurationReader.GetPositiveInt(
                httpContext.RequestServices.GetRequiredService<IConfiguration>(), configKey, envKey, defaultLimit)));
    }

    private static SlidingWindowRateLimiterOptions SlidingWindowPerSecond(int permitLimit) => new()
    {
        PermitLimit = permitLimit,
        Window = TimeSpan.FromSeconds(1),
        SegmentsPerWindow = 2,
        QueueLimit = 0,
        AutoReplenishment = true
    };
}
