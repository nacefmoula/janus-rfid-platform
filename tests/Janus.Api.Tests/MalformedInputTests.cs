using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Janus.Domain.Accounts;
using Janus.Domain.Cards;
using Janus.Domain.Organizations;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Janus.Api.Tests;

/// <summary>
/// Valeurs aberrantes envoyées à toutes les routes montées : dates extrêmes, nombres hors bornes, textes trop longs ou avec des
/// caractères nuls, mauvais types, corps illisibles. La faute est à l'appelant : aucune réponse ne doit être une panne du serveur.
/// Les routes et leurs champs sont lus dans l'application : une route ajoutée est essayée sans rien écrire ici.
/// </summary>
public sealed partial class MalformedInputTests : IClassFixture<MalformedInputTests.Factory>
{
    public sealed class Factory : JanusApiFactory
    {
        public Factory()
        {
            foreach (var limit in new[] { "AdminPermitLimit", "CardsReadPermitLimit", "AnonymousPermitLimit", "SessionPermitLimit" })
                ExtraSettings[$"RateLimiting:{limit}"] = "1000000";
        }
    }

    private static readonly string[] AberrantTexts =
    [
        "", "   ", "\0", "a\0b", "\u202Eabc\u200B", "😀 é ñ ش", "'; DROP TABLE \"Cards\"; --", "<script>alert(1)</script>", "=cmd|' /C calc'!A0", "../../etc/passwd", "%00",
        new string('x', 5000), "0001-01-01", "0001-01", "9999-12-31", "9999-12", "2026-02-30", "-1", "0", "2147483648", "9223372036854775808", "1e400", "NaN", "null"
    ];

    private static readonly string[] AberrantJson =
        ["null", "true", "0", "-1", "2147483647", "-2147483648", "9223372036854775807", "9223372036854775808", "1.5", "1e400", "[]", "[null]", "[[]]", "{}", """{"a":{"b":[1]}}"""];

    private static readonly string[] AberrantBodies =
        ["", "null", "[]", "{", "\"text\"", "0", "{}", """{"a":1,"a":2}""", "\u0000", "<xml/>", "[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[["];

    private readonly Factory _factory;

    public MalformedInputTests(Factory factory) => _factory = factory;

    [Theory]
    [InlineData("GET", 0)]
    [InlineData("GET", 1)]
    [InlineData("WRITE", 0)]
    [InlineData("WRITE", 1)]
    [InlineData("WRITE", 2)]
    public async Task NoRoute_BreaksOnAberrantInput(string kind, int part)
    {
        var world = await World.CreateAsync(_factory);
        var parts = kind == "GET" ? 2 : 3;
        var routes = _factory.Services.GetServices<EndpointDataSource>().SelectMany(s => s.Endpoints).OfType<RouteEndpoint>()
            .SelectMany(e => (e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["GET"]).Select(m => (Method: m, Endpoint: e)))
            .Where(r => (r.Method == "GET") == (kind == "GET") && !r.Endpoint.RoutePattern.RawText!.Contains("test-fault", StringComparison.Ordinal)
                        && !r.Endpoint.RoutePattern.RawText!.EndsWith("session/end", StringComparison.Ordinal))
            .Where((_, i) => i % parts == part).ToList();
        Assert.NotEmpty(routes);

        var failures = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var sent = 0;
        foreach (var (method, endpoint) in routes)
        {
            var client = world.ClientFor(endpoint);
            foreach (var (label, path, body) in Attempts(method, endpoint, world))
            {
                using var request = new HttpRequestMessage(new HttpMethod(method), path);
                if (body is not null)
                    request.Content = new StringContent(body, Encoding.UTF8, "application/json");
                using var response = await client.SendAsync(request);
                sent++;
                if ((int)response.StatusCode < 500)
                    continue;
                // Le guichet simulé dit lui-même, avec un code prévu, qu'il ne joint pas la plateforme : ce n'est pas une panne.
                var answer = await response.Content.ReadAsStringAsync();
                if (response.StatusCode != HttpStatusCode.ServiceUnavailable || answer.Length == 0 || answer.Contains("internal_error", StringComparison.Ordinal))
                    failures.TryAdd($"{method} {endpoint.RoutePattern.RawText} [{label}]", $"{(int)response.StatusCode} {answer}");
            }
        }
        Assert.True(sent > routes.Count, "Nothing was tried.");
        Assert.True(failures.Count == 0, $"{failures.Count} of {sent} answers are server errors:\n" + string.Join("\n", failures.Take(60).Select(f => $"{f.Key}: {f.Value}")));
    }

    private static IEnumerable<(string Label, string Path, string? Body)> Attempts(string method, RouteEndpoint endpoint, World world)
    {
        var pattern = "/" + endpoint.RoutePattern.RawText!.Trim('/');
        var names = PathParameter().Matches(pattern).Select(m => m.Groups[1].Value).ToList();
        string Path(string? changed = null, string? value = null) => PathParameter().Replace(pattern, m =>
            Uri.EscapeDataString(m.Groups[1].Value == changed ? value! : world.PathValue(m.Groups[1].Value)));

        var bodyType = endpoint.Metadata.GetMetadata<IAcceptsMetadata>()?.RequestType;
        var valid = bodyType is null ? null : Sample(bodyType, world);
        var validBody = method == "GET" ? null : valid?.ToJsonString() ?? "{}";

        yield return ("sample", Path(), validBody);
        foreach (var name in names)
            foreach (var value in AberrantTexts.Where(v => v.Trim().Length > 0 && !v.Contains('\0', StringComparison.Ordinal))) // Kestrel refuse lui-même un chemin avec un caractère nul.
                yield return ($"{name}={Short(value)}", Path(name, value), validBody);

        foreach (var name in QueryNames(endpoint, names))
            foreach (var value in AberrantTexts)
                yield return ($"?{name}={Short(value)}", $"{Path()}?{name}={Uri.EscapeDataString(value)}", validBody);

        if (method == "GET")
            yield break;
        foreach (var body in AberrantBodies)
            yield return ($"body {Short(body)}", Path(), body);
        if (valid is not JsonObject fields)
            yield break;
        foreach (var field in fields.Select(f => f.Key).ToList())
        {
            foreach (var value in AberrantTexts.Select(t => JsonSerializer.Serialize(t)).Concat(AberrantJson))
            {
                // Le corps est écrit à la main : une valeur hors bornes doit partir telle quelle.
                var members = fields.Select(f => $"{JsonSerializer.Serialize(f.Key)}:{(f.Key == field ? value : f.Value?.ToJsonString() ?? "null")}");
                yield return ($"{field}={Short(value)}", Path(), "{" + string.Join(",", members) + "}");
            }
        }
    }

    private static string Short(string value) => JsonSerializer.Serialize(value.Length > 24 ? value[..24] + "…" : value);

    // Paramètres d'adresse d'une route : ses paramètres simples qui ne sont pas dans le chemin, y compris ceux regroupés dans un type.
    private static IEnumerable<string> QueryNames(RouteEndpoint endpoint, List<string> pathNames)
    {
        var parameters = endpoint.Metadata.GetMetadata<MethodInfo>()?.GetParameters() ?? [];
        return parameters.SelectMany(p => p.GetCustomAttribute<Microsoft.AspNetCore.Http.AsParametersAttribute>() is null
                ? [(p.Name!, p.ParameterType)]
                : p.ParameterType.GetProperties().Select(x => (x.Name, x.PropertyType)))
            .Where(p => IsSimple(p.Item2) && !pathNames.Contains(p.Item1, StringComparer.OrdinalIgnoreCase)).Select(p => p.Item1);
    }

    private static bool IsSimple(Type type)
    {
        var actual = Nullable.GetUnderlyingType(type) ?? type;
        return actual == typeof(string) || actual.IsPrimitive || actual.IsEnum || actual == typeof(Guid) || actual == typeof(DateOnly) || actual == typeof(DateTimeOffset);
    }

    // Un corps plausible, pour que chaque valeur aberrante arrive jusqu'aux règles et à la base.
    private static JsonNode? Sample(Type type, World world, string name = "", int depth = 0)
    {
        var actual = Nullable.GetUnderlyingType(type) ?? type;
        if (actual == typeof(string))
            return world.TextValue(name);
        if (actual == typeof(Guid))
            return Guid.NewGuid().ToString();
        if (actual == typeof(bool))
            return true;
        if (actual == typeof(DateOnly))
            return world.Today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        if (actual == typeof(DateTimeOffset))
            return world.Now.ToString("O");
        if (actual.IsPrimitive)
            return 1;
        if (depth > 4 || actual == typeof(JsonElement))
            return null;
        var item = actual.IsArray ? actual.GetElementType()
            : actual.GetInterfaces().Prepend(actual).FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>))?.GetGenericArguments()[0];
        if (item is not null)
            return new JsonArray(Sample(item, world, name, depth + 1));
        var node = new JsonObject();
        foreach (var property in actual.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.GetIndexParameters().Length == 0))
            node[JsonNamingPolicy.CamelCase.ConvertName(property.Name)] = Sample(property.PropertyType, world, property.Name, depth + 1);
        return node;
    }

    [GeneratedRegex(@"\{(\w+)[^}]*\}")]
    private static partial Regex PathParameter();

    /// <summary>Une société à part, avec de quoi répondre : les autres tests gardent la leur.</summary>
    private sealed class World
    {
        private readonly Dictionary<string, HttpClient> _clients = [];
        private readonly Dictionary<string, string> _path = new(StringComparer.OrdinalIgnoreCase);

        public DateTimeOffset Now { get; private init; }
        public DateOnly Today => DateOnly.FromDateTime(Now.UtcDateTime);

        public static async Task<World> CreateAsync(Factory factory)
        {
            var world = new World { Now = factory.SimulatedTime.GetUtcNow() };
            var admin = factory.CreateClient();
            admin.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", JanusApiFactory.AdminToken);
            var code = $"ABER-{Guid.NewGuid():N}"[..16].ToUpperInvariant();
            (await admin.PostAsJsonAsync("/api/organizations", new { code, name = "Valeurs aberrantes" })).EnsureSuccessStatusCode();

            int organizationId;
            await using (var db = factory.CreateDbContext())
            {
                organizationId = db.Organizations.Single(o => o.Code == code).Id;
                var card = new TransitCard { Uid = $"0A{Guid.NewGuid():N}"[..14].ToUpperInvariant(), Label = "Carte", OrganizationId = organizationId };
                db.Cards.Add(card);
                await db.SaveChangesAsync();
                world._path["uid"] = card.Uid;
            }
            foreach (var role in AccountRoles.All)
                world._clients[role] = await AccountSessionClient.SignInAsAsync(factory, role, organizationId);
            world._clients["demo"] = await AccountSessionClient.SignInAsAsync(factory, AccountRoles.Manager);
            world._clients["admin"] = admin;
            world._clients["anonymous"] = AccountSessionClient.NewBrowser(factory);
            foreach (var (name, token) in new[] { ("terminal", JanusApiFactory.TerminalToken), ("scraper", JanusApiFactory.ScrapeToken) })
            {
                world._clients[name] = factory.CreateClient();
                world._clients[name].DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            var terminal = $"{code}-T1";
            (await admin.PostAsJsonAsync($"/api/organizations/{code}/terminals", new { code = terminal, label = "Borne" })).EnsureSuccessStatusCode();
            using var journal = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
            var counter = await admin.PostAsJsonAsync($"/api/organizations/{code}/terminals",
                new { code = $"{code}-C1", label = "Guichet", type = "COUNTER", journalPublicKey = Convert.ToBase64String(journal.ExportSubjectPublicKeyInfo()) });
            Assert.True(counter.StatusCode == HttpStatusCode.Created, await counter.Content.ReadAsStringAsync());
            world._clients["counter"] = factory.CreateClient();
            world._clients["counter"].DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Bearer", (await counter.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString());
            world._path["organizationCode"] = code;
            world._path["code"] = world._path["terminalCode"] = terminal;
            world._path["counterCode"] = $"{code}-C1";
            world._path["month"] = world.Now.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture);
            return world;
        }

        public string PathValue(string name) => _path.GetValueOrDefault(name, "1");

        public string TextValue(string name) => name.ToUpperInvariant() switch
        {
            var n when n.Contains("UID", StringComparison.Ordinal) => _path["uid"],
            var n when n.Contains("ORGANIZATION", StringComparison.Ordinal) => _path["organizationCode"],
            var n when n.Contains("COUNTER", StringComparison.Ordinal) => _path["counterCode"],
            var n when n.Contains("TERMINAL", StringComparison.Ordinal) => _path["code"],
            var n when n.Contains("MONTH", StringComparison.Ordinal) => _path["month"],
            var n when n.EndsWith("DAY", StringComparison.Ordinal) || n.EndsWith("DATE", StringComparison.Ordinal) || n.EndsWith("FROM", StringComparison.Ordinal)
                       || n is "TO" or "UNTIL" or "START" or "END" => Today.AddDays(1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            _ => "ESSAI"
        };

        // Le compte qui a le droit d'appeler la route, pour passer les contrôles d'accès et atteindre la lecture des valeurs.
        public HttpClient ClientFor(RouteEndpoint endpoint)
        {
            var pattern = endpoint.RoutePattern.RawText!;
            var policies = endpoint.Metadata.GetOrderedMetadata<Microsoft.AspNetCore.Authorization.IAuthorizeData>().Select(a => a.Policy).Where(p => p is not null).ToList();
            if (pattern.Contains("/simulator/", StringComparison.Ordinal))
                return _clients["demo"];
            if (pattern.Contains("counters/me", StringComparison.Ordinal))
                return _clients["counter"];
            if (pattern.Contains("/me/", StringComparison.Ordinal))
                return _clients["terminal"];
            if (pattern.Contains("metrics", StringComparison.Ordinal))
                return _clients["scraper"];
            if (policies.Count == 0)
                return _clients[endpoint.Metadata.GetMetadata<Microsoft.AspNetCore.Authorization.AuthorizationPolicy>() is null ? "anonymous" : "admin"];
            var role = AccountRoles.All.FirstOrDefault(r => policies.All(p => AccountPermissions.Of(r).Contains(p!)));
            return _clients[role ?? "admin"];
        }
    }
}
