using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Janus.Domain.Catalog;
using Janus.Domain.Subscriptions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Janus.Api.Tests;

/// <summary>
/// Lot 7.1c — Porteurs et justificatifs : accès administrateur seul, idempotence, rectification avec révision, justificatifs
/// en références (jamais en copies), retrait, effacement irréversible, isolation, droits de colonne et triggers,
/// concurrence, et aucune valeur personnelle dans les journaux applicatifs ni dans l'audit.
/// </summary>
[Collection(ProfilesAndHoldersCollection.Name)]
public class HolderApiTests : IAsyncLifetime
{
    private static readonly ServiceDayClock Clock = ServiceDayClock.Default();
    private static readonly string[] HolderTables = ["Holders", "HolderProofs", "HolderProofWithdrawals", "HolderAuditLogs"];

    private readonly JanusApiFactory _factory = new();
    private readonly CapturingLoggerProvider _logs = new();
    private WebApplicationFactory<Program> _app = null!;
    private HttpClient _client = null!;

    public Task InitializeAsync()
    {
        _app = _factory.WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["RateLimiting:AdminPermitLimit"] = "10000",
                ["RateLimiting:AnonymousPermitLimit"] = "10000"
            }));
            b.ConfigureLogging(l => l.SetMinimumLevel(LogLevel.Trace).AddProvider(_logs));
        });
        _client = _app.CreateClient();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _app.DisposeAsync();
        await _factory.DisposeAsync();
        _logs.Dispose();
    }

    // ---------------------------------------------------------------- helpers

    private static string Suffix() => Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();

    private DateOnly Today => Clock.ServiceDayOf(_factory.SimulatedTime.GetUtcNow());

    private static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static HttpRequestMessage Authed(HttpMethod method, string url, string? token, object? body = null)
    {
        var req = new HttpRequestMessage(method, url);
        if (body is not null) req.Content = JsonContent.Create(body);
        if (token is not null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return req;
    }

    private Task<HttpResponseMessage> AdminAsync(HttpMethod method, string url, object? body = null) => SendAsync(method, url, JanusApiFactory.AdminToken, body);

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, string? token, object? body = null)
    {
        using var request = Authed(method, url, token, body);
        return await _client.SendAsync(request);
    }

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage resp)
    {
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    private static async Task<string?> ErrorAsync(HttpResponseMessage resp) =>
        (await JsonAsync(resp)).TryGetProperty("error", out var e) ? e.GetString() : null;

    // SQL de test écrit dans ce fichier, à partir de constantes et d'identifiants renvoyés par l'API : aucune entrée externe.
#pragma warning disable CA2100
    private static async Task<object?> ScalarAsync(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        return await cmd.ExecuteScalarAsync();
    }

    private static async Task<PostgresException> SqlFailsAsync(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await ProvisioningLock.AcquireAsync(conn, tx); // TRUNCATE … CASCADE du propriétaire : voir ProvisioningLock.
        await using var cmd = new NpgsqlCommand(sql, conn, tx);
        var ex = await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
        await tx.RollbackAsync();
        return ex;
    }
#pragma warning restore CA2100

    /// <summary>Organisation avec des profils SCOLAIRE (fin 30/06), GRAT (gratuité) et CIVIL, en vigueur aujourd'hui.</summary>
    private async Task<string> HolderOrganizationAsync(bool advanceToTomorrow = true)
    {
        var org = "HLD-" + Suffix();
        using (var resp = await AdminAsync(HttpMethod.Post, "/api/organizations", new { code = org, name = "Porteurs " + org }))
            Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        foreach (var (code, nature, endOfYear) in new[] { ("SCOLAIRE", "SCHOOL", (string?)"06-30"), ("GRAT", "FREE", null), ("CIVIL", "CIVIL", null) })
        {
            using var resp = await AdminAsync(HttpMethod.Post, $"/api/organizations/{org}/profiles",
                new { code, nature, name = "Profil " + code, endOfYear, effectiveFrom = Iso(Today.AddDays(1)), reason = "Ouverture" });
            Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        }
        if (advanceToTomorrow)
            _factory.SimulatedTime.SetUtcNow(Clock.StartOf(Today.AddDays(1)).AddHours(9).ToUniversalTime());
        return org;
    }

    private Task<HttpResponseMessage> CreateHolderAsync(string org, Guid requestId, string lastName = "Ben Salah", string firstName = "Amira", string birthDate = "2010-05-04") =>
        AdminAsync(HttpMethod.Post, $"/api/organizations/{org}/holders", new { requestId, lastName, firstName, birthDate });

    private async Task<long> NewHolderAsync(string org, string lastName = "Ben Salah", string firstName = "Amira", string birthDate = "2010-05-04")
    {
        using var resp = await CreateHolderAsync(org, Guid.NewGuid(), lastName, firstName, birthDate);
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        return (await JsonAsync(resp)).GetProperty("id").GetInt64();
    }

    private Task<HttpResponseMessage> AddProofAsync(string org, long holderId, string profileCode, string reference, string? validUntil = null, string? issuer = null, Guid? requestId = null) =>
        AdminAsync(HttpMethod.Post, $"/api/organizations/{org}/holders/{holderId}/proofs",
            new { requestId = requestId ?? Guid.NewGuid(), profileCode, documentReference = reference, issuer, validUntil });

    private async Task<long> NewProofAsync(string org, long holderId, string profileCode = "SCOLAIRE", string reference = "CERT-1", string? validUntil = null)
    {
        using var resp = await AddProofAsync(org, holderId, profileCode, reference, validUntil);
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        return (await JsonAsync(resp)).GetProperty("id").GetInt64();
    }

    private Task<HttpResponseMessage> RectifyAsync(string org, long holderId, int expectedRevision, string lastName, string firstName = "Amira", string birthDate = "2010-05-04", string reasonCode = "DATA_ENTRY_ERROR") =>
        AdminAsync(HttpMethod.Put, $"/api/organizations/{org}/holders/{holderId}/identity", new { expectedRevision, lastName, firstName, birthDate, reasonCode });

    private Task<HttpResponseMessage> SearchAsync(string org, string? lastName, string? birthDate = null, string query = "") =>
        AdminAsync(HttpMethod.Post, $"/api/organizations/{org}/holders/search{query}", new { lastName, birthDate });

    private Task<HttpResponseMessage> EraseAsync(string org, long holderId, string reasonCode = "HOLDER_REQUEST") =>
        AdminAsync(HttpMethod.Post, $"/api/organizations/{org}/holders/{holderId}/erasure", new { reasonCode });

    // ---------------------------------------------------------------- accès

    [Fact]
    public async Task Hld01_Holders_AreForAdministratorsOnly()
    {
        var org = await HolderOrganizationAsync();
        var id = await NewHolderAsync(org);
        foreach (var url in new[] { $"/api/organizations/{org}/holders/{id}", $"/api/organizations/{org}/holders/{id}/audit" })
        {
            using var anonymous = await SendAsync(HttpMethod.Get, url, null);
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
            using var terminal = await SendAsync(HttpMethod.Get, url, JanusApiFactory.TerminalToken);
            Assert.Equal(HttpStatusCode.Forbidden, terminal.StatusCode);
            using var admin = await AdminAsync(HttpMethod.Get, url);
            Assert.Equal(HttpStatusCode.OK, admin.StatusCode);
        }
        using var terminalWrite = await SendAsync(HttpMethod.Post, $"/api/organizations/{org}/holders", JanusApiFactory.TerminalToken,
            new { requestId = Guid.NewGuid(), lastName = "X", firstName = "Y", birthDate = "2000-01-01" });
        Assert.Equal(HttpStatusCode.Forbidden, terminalWrite.StatusCode);
        using (var terminalSearch = await SendAsync(HttpMethod.Post, $"/api/organizations/{org}/holders/search", JanusApiFactory.TerminalToken, new { lastName = "Ben" }))
            Assert.Equal(HttpStatusCode.Forbidden, terminalSearch.StatusCode);
        using (var anonymousSearch = await SendAsync(HttpMethod.Post, $"/api/organizations/{org}/holders/search", null, new { lastName = "Ben" }))
            Assert.Equal(HttpStatusCode.Unauthorized, anonymousSearch.StatusCode);
        using (var adminSearch = await SearchAsync(org, "Ben"))
            Assert.Equal(HttpStatusCode.OK, adminSearch.StatusCode);
        using var terminalErase = await SendAsync(HttpMethod.Post, $"/api/organizations/{org}/holders/{id}/erasure", JanusApiFactory.TerminalToken, new { reasonCode = "HOLDER_REQUEST" });
        Assert.Equal(HttpStatusCode.Forbidden, terminalErase.StatusCode);
    }

    // ---------------------------------------------------------------- création (D2, D6)

    [Fact]
    public async Task Hld02_Creation_IsIdempotentByRequestId()
    {
        var org = await HolderOrganizationAsync();
        var requestId = Guid.NewGuid();
        long id;
        using (var created = await CreateHolderAsync(org, requestId, "  Ben   Salah "))
        {
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            var body = await JsonAsync(created);
            id = body.GetProperty("id").GetInt64();
            Assert.Equal("Ben Salah", body.GetProperty("lastName").GetString());
            Assert.Equal(1, body.GetProperty("revision").GetInt32());
            Assert.False(body.GetProperty("erased").GetBoolean());
            Assert.Equal(0, body.GetProperty("proofs").GetArrayLength());
        }
        using (var replay = await CreateHolderAsync(org, requestId))
        {
            Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
            Assert.Equal(id, (await JsonAsync(replay)).GetProperty("id").GetInt64());
        }
        using (var conflict = await CreateHolderAsync(org, requestId, "Ben Ali"))
        {
            Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
            Assert.Equal("request_id_conflict", await ErrorAsync(conflict));
        }
        // Le même requestId dans une autre organisation crée un autre porteur.
        var other = await HolderOrganizationAsync(advanceToTomorrow: false);
        using (var elsewhere = await CreateHolderAsync(other, requestId))
            Assert.Equal(HttpStatusCode.Created, elsewhere.StatusCode);
        Assert.Equal(1L, Convert.ToInt64(await ScalarAsync(_factory.MigrationConnectionString,
            $"SELECT count(*) FROM \"HolderAuditLogs\" WHERE \"HolderId\" = {id} AND \"Action\" = 'CREATED'"), CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task Hld03_InvalidCreations_AreRefused_WithoutEchoingValues()
    {
        var org = await HolderOrganizationAsync();
        using (var noRequest = await AdminAsync(HttpMethod.Post, $"/api/organizations/{org}/holders", new { lastName = "A", firstName = "B", birthDate = "2000-01-01" }))
            Assert.Equal("invalid_request_id", await ErrorAsync(noRequest));
        using (var emptyRequest = await CreateHolderAsync(org, Guid.Empty))
            Assert.Equal("invalid_request_id", await ErrorAsync(emptyRequest));
        using (var badName = await CreateHolderAsync(org, Guid.NewGuid(), "Secret_Value42"))
        {
            Assert.Equal(HttpStatusCode.BadRequest, badName.StatusCode);
            Assert.Equal("invalid_name", await ErrorAsync(badName));
            Assert.DoesNotContain("Secret_Value42", await badName.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }
        using (var longName = await CreateHolderAsync(org, Guid.NewGuid(), new string('a', 65)))
            Assert.Equal("invalid_name", await ErrorAsync(longName));
        using (var future = await CreateHolderAsync(org, Guid.NewGuid(), birthDate: Iso(Today.AddDays(1))))
            Assert.Equal("invalid_birth_date", await ErrorAsync(future));
        using (var unknownOrg = await CreateHolderAsync("NOPE-" + Suffix(), Guid.NewGuid()))
            Assert.Equal(HttpStatusCode.NotFound, unknownOrg.StatusCode);
    }

    // ---------------------------------------------------------------- recherche et lecture

    [Fact]
    public async Task Hld04_Search_ByNamePrefixAndBirthDate_IsPaginated_AndIsolated()
    {
        var org = await HolderOrganizationAsync();
        var a = await NewHolderAsync(org, "Trabelsi", "Amira", "2010-05-04");
        var b = await NewHolderAsync(org, "TRABELSI", "Bilel", "2011-01-02");
        await NewHolderAsync(org, "Ben Salah", "Amira");
        var other = await HolderOrganizationAsync(advanceToTomorrow: false);
        await NewHolderAsync(other, "Trabelsi", "Zied");

        using (var all = await SearchAsync(org, "trab", query: "?pageSize=1"))
        {
            Assert.Equal(HttpStatusCode.OK, all.StatusCode);
            var page = await JsonAsync(all);
            Assert.Equal(2, page.GetProperty("totalCount").GetInt32());
            Assert.Equal(2, page.GetProperty("totalPages").GetInt32());
            Assert.Equal(1, page.GetProperty("items").GetArrayLength());
        }
        using (var byBirth = await SearchAsync(org, "TRAB", "2011-01-02"))
        {
            var items = (await JsonAsync(byBirth)).GetProperty("items");
            Assert.Equal(b, Assert.Single(items.EnumerateArray()).GetProperty("id").GetInt64());
        }
        using (var tooShort = await SearchAsync(org, "T"))
            Assert.Equal("invalid_search", await ErrorAsync(tooShort));
        using (var wildcard = await SearchAsync(org, "%%"))
            Assert.Equal("invalid_search", await ErrorAsync(wildcard));
        using (var badDate = await SearchAsync(org, "Trab", "04/05/2010"))
            Assert.Equal("invalid_birth_date", await ErrorAsync(badDate));

        // Un porteur d'une autre organisation n'existe pas pour cette route, en lecture comme en écriture.
        using (var cross = await AdminAsync(HttpMethod.Get, $"/api/organizations/{other}/holders/{a}"))
            Assert.Equal(HttpStatusCode.NotFound, cross.StatusCode);
        using (var crossWrite = await RectifyAsync(other, a, 1, "Autre"))
            Assert.Equal(HttpStatusCode.NotFound, crossWrite.StatusCode);
        using (var crossProof = await AddProofAsync(other, a, "SCOLAIRE", "X1"))
            Assert.Equal(HttpStatusCode.NotFound, crossProof.StatusCode);
        using (var unknown = await AdminAsync(HttpMethod.Get, $"/api/organizations/{org}/holders/999999999"))
            Assert.Equal("holder_not_found", await ErrorAsync(unknown));
    }

    // ---------------------------------------------------------------- rectification (D1, D4)

    [Fact]
    public async Task Hld05_Rectification_NeedsTheCurrentRevision_AndAClosedReason()
    {
        var org = await HolderOrganizationAsync();
        var id = await NewHolderAsync(org);

        using (var ok = await RectifyAsync(org, id, 1, "Ben Saleh", birthDate: "2010-05-05"))
        {
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
            var body = await JsonAsync(ok);
            Assert.Equal("Ben Saleh", body.GetProperty("lastName").GetString());
            Assert.Equal(2, body.GetProperty("revision").GetInt32());
        }
        using (var stale = await RectifyAsync(org, id, 1, "Autre"))
        {
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
            var body = await JsonAsync(stale);
            Assert.Equal("stale_holder", body.GetProperty("error").GetString());
            Assert.Equal(2, body.GetProperty("currentRevision").GetInt32());
        }
        using (var same = await RectifyAsync(org, id, 2, "Ben Saleh", birthDate: "2010-05-05"))
            Assert.Equal("no_change", await ErrorAsync(same));
        using (var freeText = await RectifyAsync(org, id, 2, "Autre", reasonCode: "Il s'est trompé"))
            Assert.Equal("invalid_reason_code", await ErrorAsync(freeText));
        using (var noRevision = await AdminAsync(HttpMethod.Put, $"/api/organizations/{org}/holders/{id}/identity",
                   new { lastName = "A", firstName = "B", birthDate = "2000-01-01", reasonCode = "DATA_ENTRY_ERROR" }))
            Assert.Equal("invalid_expected_revision", await ErrorAsync(noRevision));

        // L'audit garde le nom des champs, jamais leurs valeurs.
        using var audit = await AdminAsync(HttpMethod.Get, $"/api/organizations/{org}/holders/{id}/audit");
        var auditText = await audit.Content.ReadAsStringAsync();
        var items = (await JsonAsync(audit)).GetProperty("items");
        Assert.Equal(2, items.GetArrayLength());
        var rectified = items[0];
        Assert.Equal("RECTIFIED", rectified.GetProperty("action").GetString());
        Assert.Equal("DATA_ENTRY_ERROR", rectified.GetProperty("reasonCode").GetString());
        Assert.Equal(["lastName", "birthDate"], rectified.GetProperty("changedFields").EnumerateArray().Select(f => f.GetString()!).ToArray());
        Assert.Equal("CREATED", items[1].GetProperty("action").GetString());
        Assert.DoesNotContain("Ben Sal", auditText, StringComparison.Ordinal);
        Assert.DoesNotContain("2010-05-0", auditText, StringComparison.Ordinal);
    }

    // ---------------------------------------------------------------- justificatifs (D3, D7)

    [Fact]
    public async Task Hld06_ASchoolProof_IsAReference_ValidUntilTheFirstEndOfYearAfterTheCheck()
    {
        var org = await HolderOrganizationAsync();
        var id = await NewHolderAsync(org);

        using (var created = await AddProofAsync(org, id, "scolaire", "cert-2027/15", issuer: "Lycée  Ibn Rachiq"))
        {
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            var proof = await JsonAsync(created);
            Assert.Equal("SCOLAIRE", proof.GetProperty("profileCode").GetString());
            Assert.Equal("SCHOOL", proof.GetProperty("profileNature").GetString());
            Assert.Equal("CERT-2027/15", proof.GetProperty("documentReference").GetString());
            Assert.Equal("Lycée Ibn Rachiq", proof.GetProperty("issuer").GetString());
            Assert.Equal(Iso(Today), proof.GetProperty("verifiedOn").GetString());
            Assert.Equal(Iso(ProfileEndRule.EndOfYearAfter(Today, new EndOfYear(6, 30))), proof.GetProperty("lastValidDay").GetString());
            Assert.Equal("VALID", proof.GetProperty("status").GetString());
        }
        using (var withEnd = await AddProofAsync(org, id, "SCOLAIRE", "CERT-2", validUntil: Iso(Today.AddDays(10))))
            Assert.Equal("invalid_valid_until", await ErrorAsync(withEnd));
        using (var civil = await AddProofAsync(org, id, "CIVIL", "CERT-3"))
            Assert.Equal("proof_not_required", await ErrorAsync(civil));
        using (var unknown = await AddProofAsync(org, id, "INCONNU", "CERT-4"))
            Assert.Equal("profile_not_found", await ErrorAsync(unknown));
        using (var badReference = await AddProofAsync(org, id, "SCOLAIRE", "cert 5"))
            Assert.Equal("invalid_document_reference", await ErrorAsync(badReference));
        using (var noRequest = await AdminAsync(HttpMethod.Post, $"/api/organizations/{org}/holders/{id}/proofs", new { profileCode = "SCOLAIRE", documentReference = "C6" }))
            Assert.Equal("invalid_request_id", await ErrorAsync(noRequest));

        // Un profil publié aujourd'hui pour demain n'est pas encore actif.
        using (var tomorrow = await AdminAsync(HttpMethod.Post, $"/api/organizations/{org}/profiles",
                   new { code = "UNIV", nature = "UNIVERSITY", name = "Universitaire", endOfYear = "07-31", effectiveFrom = Iso(Today.AddDays(1)), reason = "Ouverture" }))
            Assert.Equal(HttpStatusCode.Created, tomorrow.StatusCode);
        using (var inactive = await AddProofAsync(org, id, "UNIV", "CARTE-ETU-1"))
            Assert.Equal("profile_inactive", await ErrorAsync(inactive));

        using var holder = await AdminAsync(HttpMethod.Get, $"/api/organizations/{org}/holders/{id}");
        Assert.Equal(1, (await JsonAsync(holder)).GetProperty("proofs").GetArrayLength());
    }

    [Fact]
    public async Task Hld07_AFreeProof_NeedsItsLastDay_AndIsIdempotentByRequestId()
    {
        var org = await HolderOrganizationAsync();
        var id = await NewHolderAsync(org);
        using (var noEnd = await AddProofAsync(org, id, "GRAT", "CM-1"))
            Assert.Equal("invalid_valid_until", await ErrorAsync(noEnd));
        using (var expired = await AddProofAsync(org, id, "GRAT", "CM-1", validUntil: Iso(Today.AddDays(-1))))
            Assert.Equal("proof_expired", await ErrorAsync(expired));

        var requestId = Guid.NewGuid();
        var until = Iso(Today.AddDays(200));
        long proofId;
        using (var created = await AddProofAsync(org, id, "GRAT", "CM-1", until, requestId: requestId))
        {
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            var proof = await JsonAsync(created);
            proofId = proof.GetProperty("id").GetInt64();
            Assert.Equal(until, proof.GetProperty("lastValidDay").GetString());
        }
        using (var replay = await AddProofAsync(org, id, "grat", " cm-1 ", until, requestId: requestId))
        {
            Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
            Assert.Equal(proofId, (await JsonAsync(replay)).GetProperty("id").GetInt64());
        }
        using (var conflict = await AddProofAsync(org, id, "GRAT", "CM-1", Iso(Today.AddDays(100)), requestId: requestId))
            Assert.Equal("request_id_conflict", await ErrorAsync(conflict));
        var otherHolder = await NewHolderAsync(org, "Autre");
        using (var otherConflict = await AddProofAsync(org, otherHolder, "GRAT", "CM-1", until, requestId: requestId))
            Assert.Equal("request_id_conflict", await ErrorAsync(otherConflict));
    }

    [Fact]
    public async Task Hld08_AWithdrawnProof_StaysListed_AsWithdrawn_Once()
    {
        var org = await HolderOrganizationAsync();
        var id = await NewHolderAsync(org);
        var proofId = await NewProofAsync(org, id);
        var otherHolder = await NewHolderAsync(org, "Autre");
        var url = $"/api/organizations/{org}/holders/{id}/proofs/{proofId}/withdrawal";

        using (var badReason = await AdminAsync(HttpMethod.Post, url, new { reasonCode = "faux" }))
            Assert.Equal("invalid_reason_code", await ErrorAsync(badReason));
        using (var wrongHolder = await AdminAsync(HttpMethod.Post, $"/api/organizations/{org}/holders/{otherHolder}/proofs/{proofId}/withdrawal", new { reasonCode = "DOCUMENT_INVALID" }))
            Assert.Equal("proof_not_found", await ErrorAsync(wrongHolder));
        using (var withdrawn = await AdminAsync(HttpMethod.Post, url, new { reasonCode = "document_invalid" }))
        {
            Assert.Equal(HttpStatusCode.Created, withdrawn.StatusCode);
            var proof = await JsonAsync(withdrawn);
            Assert.Equal("WITHDRAWN", proof.GetProperty("status").GetString());
            Assert.Equal(Iso(Today), proof.GetProperty("withdrawnOn").GetString());
            Assert.Equal("DOCUMENT_INVALID", proof.GetProperty("withdrawalReasonCode").GetString());
        }
        using (var again = await AdminAsync(HttpMethod.Post, url, new { reasonCode = "DOCUMENT_INVALID" }))
            Assert.Equal("already_withdrawn", await ErrorAsync(again));

        using var holder = await AdminAsync(HttpMethod.Get, $"/api/organizations/{org}/holders/{id}");
        Assert.Equal("WITHDRAWN", (await JsonAsync(holder)).GetProperty("proofs")[0].GetProperty("status").GetString());
    }

    // ---------------------------------------------------------------- effacement (D5)

    [Fact]
    public async Task Hld09_Erasure_ClearsTheIdentityAndReferences_KeepsTheProfile_AndIsFinal()
    {
        var org = await HolderOrganizationAsync();
        var id = await NewHolderAsync(org, "Zarrouk", "Yasmine", "2009-02-03");
        var proofId = await NewProofAsync(org, id, "SCOLAIRE", "CERT-ZARROUK");
        await NewProofAsync(org, id, "GRAT", "CM-ZARROUK", Iso(Today.AddDays(30)));
        using (var rectified = await RectifyAsync(org, id, 1, "Zarrouki")) Assert.Equal(HttpStatusCode.OK, rectified.StatusCode);

        using (var badReason = await EraseAsync(org, id, "parce que"))
            Assert.Equal("invalid_reason_code", await ErrorAsync(badReason));
        using (var erased = await EraseAsync(org, id))
        {
            Assert.Equal(HttpStatusCode.OK, erased.StatusCode);
            var body = await JsonAsync(erased);
            Assert.True(body.GetProperty("erased").GetBoolean());
            Assert.Equal(JsonValueKind.Null, body.GetProperty("lastName").ValueKind);
            Assert.Equal(JsonValueKind.Null, body.GetProperty("birthDate").ValueKind);
            Assert.Equal(3, body.GetProperty("revision").GetInt32());
            var proofs = body.GetProperty("proofs");
            Assert.Equal(2, proofs.GetArrayLength());
            // Le profil reste sur le justificatif, sans identité ni référence associée.
            Assert.Equal("SCOLAIRE", proofs[0].GetProperty("profileCode").GetString());
            Assert.Equal(JsonValueKind.Null, proofs[0].GetProperty("documentReference").ValueKind);
            Assert.Equal(JsonValueKind.Null, proofs[1].GetProperty("issuer").ValueKind);
        }

        // En base : plus aucune valeur personnelle, ni dans les porteurs, ni dans les justificatifs, ni dans l'audit.
        var mig = _factory.MigrationConnectionString;
        Assert.Equal(1L, Convert.ToInt64(await ScalarAsync(mig,
            $"SELECT count(*) FROM \"Holders\" WHERE \"Id\" = {id} AND \"LastName\" IS NULL AND \"FirstName\" IS NULL AND \"BirthDate\" IS NULL AND \"ErasedAt\" IS NOT NULL"), CultureInfo.InvariantCulture));
        Assert.Equal(2L, Convert.ToInt64(await ScalarAsync(mig,
            $"SELECT count(*) FROM \"HolderProofs\" WHERE \"HolderId\" = {id} AND \"DocumentReference\" IS NULL AND \"Issuer\" IS NULL AND \"ProfileId\" IS NOT NULL"), CultureInfo.InvariantCulture));
        var everything = (string)(await ScalarAsync(mig,
            $"SELECT concat_ws('|', (SELECT string_agg(h::text, '|') FROM \"Holders\" h WHERE h.\"Id\" = {id}), (SELECT string_agg(p::text, '|') FROM \"HolderProofs\" p WHERE p.\"HolderId\" = {id}), (SELECT string_agg(a::text, '|') FROM \"HolderAuditLogs\" a WHERE a.\"HolderId\" = {id}))"))!;
        foreach (var secret in new[] { "Zarrouk", "Yasmine", "2009-02-03", "CERT-ZARROUK", "CM-ZARROUK" })
            Assert.DoesNotContain(secret, everything, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("lastName,firstName,birthDate,documentReference,issuer", (string)(await ScalarAsync(mig,
            $"SELECT \"ChangedFields\" FROM \"HolderAuditLogs\" WHERE \"HolderId\" = {id} AND \"Action\" = 'ERASED'"))!);

        // Irréversible : plus de rectification, de justificatif, de retrait ni de second effacement.
        using (var rectify = await RectifyAsync(org, id, 3, "Retour"))
            Assert.Equal("holder_erased", await ErrorAsync(rectify));
        using (var proof = await AddProofAsync(org, id, "SCOLAIRE", "CERT-9"))
            Assert.Equal("holder_erased", await ErrorAsync(proof));
        using (var withdraw = await AdminAsync(HttpMethod.Post, $"/api/organizations/{org}/holders/{id}/proofs/{proofId}/withdrawal", new { reasonCode = "PURPOSE_ENDED" }))
            Assert.Equal("holder_erased", await ErrorAsync(withdraw));
        using (var again = await EraseAsync(org, id))
            Assert.Equal("holder_erased", await ErrorAsync(again));
        using (var search = await SearchAsync(org, "Zarr"))
            Assert.Equal(0, (await JsonAsync(search)).GetProperty("totalCount").GetInt32());
        using (var get = await AdminAsync(HttpMethod.Get, $"/api/organizations/{org}/holders/{id}"))
            Assert.Equal(HttpStatusCode.OK, get.StatusCode);
    }

    [Fact]
    public async Task Hld10_ReplayingTheCreationOfAnErasedHolder_IsRefused()
    {
        var org = await HolderOrganizationAsync();
        var requestId = Guid.NewGuid();
        long id;
        using (var created = await CreateHolderAsync(org, requestId)) id = (await JsonAsync(created)).GetProperty("id").GetInt64();
        using (var erased = await EraseAsync(org, id, "PURPOSE_ENDED")) Assert.Equal(HttpStatusCode.OK, erased.StatusCode);
        using var replay = await CreateHolderAsync(org, requestId);
        Assert.Equal("holder_erased", await ErrorAsync(replay));
    }

    // ---------------------------------------------------------------- base de données

    [Fact]
    public async Task Hld11_RuntimeMayUpdateOnlyTheListedColumns_AndNeverDelete()
    {
        var mig = _factory.MigrationConnectionString;
        var runtimeUser = new NpgsqlConnectionStringBuilder(_factory.RuntimeConnectionString).Username;
        foreach (var column in new[] { "LastName", "FirstName", "BirthDate", "IdentityRevision", "ErasedAt", "ErasedBy" })
            Assert.True((bool)(await ScalarAsync(mig, $"SELECT has_column_privilege('{runtimeUser}', 'public.\"Holders\"', '{column}', 'UPDATE')"))!, column);
        foreach (var column in new[] { "Id", "OrganizationId", "RequestId", "CreatedAt", "CreatedBy" })
            Assert.False((bool)(await ScalarAsync(mig, $"SELECT has_column_privilege('{runtimeUser}', 'public.\"Holders\"', '{column}', 'UPDATE')"))!, column);
        foreach (var column in new[] { "DocumentReference", "Issuer" })
            Assert.True((bool)(await ScalarAsync(mig, $"SELECT has_column_privilege('{runtimeUser}', 'public.\"HolderProofs\"', '{column}', 'UPDATE')"))!, column);
        foreach (var column in new[] { "HolderId", "ProfileId", "VerifiedOn", "LastValidDay", "OrganizationId" })
            Assert.False((bool)(await ScalarAsync(mig, $"SELECT has_column_privilege('{runtimeUser}', 'public.\"HolderProofs\"', '{column}', 'UPDATE')"))!, column);

        var tableList = string.Join(", ", HolderTables.Select(t => "'" + t + "'"));
        Assert.Equal(8L, Convert.ToInt64(await ScalarAsync(mig,
            $"SELECT count(*) FROM information_schema.column_privileges WHERE privilege_type = 'UPDATE' AND grantee = '{runtimeUser}' AND table_name IN ({tableList})"), CultureInfo.InvariantCulture));
        foreach (var table in HolderTables)
        {
            Assert.False((bool)(await ScalarAsync(mig, $"SELECT has_table_privilege('{runtimeUser}', 'public.\"{table}\"', 'UPDATE')"))!, table);
            Assert.False((bool)(await ScalarAsync(mig, $"SELECT has_table_privilege('{runtimeUser}', 'public.\"{table}\"', 'DELETE')"))!, table);
            Assert.False((bool)(await ScalarAsync(mig, $"SELECT has_table_privilege('{runtimeUser}', 'public.\"{table}\"', 'TRUNCATE')"))!, table);
        }
        Assert.Equal(8L, Convert.ToInt64(await ScalarAsync(mig,
            $"SELECT count(*) FROM pg_trigger t JOIN pg_class c ON c.oid = t.tgrelid WHERE NOT t.tgisinternal AND t.tgenabled = 'O' AND c.relname IN ({tableList})"), CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task Hld12_Triggers_ProtectHoldersProofsAndJournals_EvenForTheOwner()
    {
        var org = await HolderOrganizationAsync();
        var id = await NewHolderAsync(org);
        var proofId = await NewProofAsync(org, id);
        using (var w = await AdminAsync(HttpMethod.Post, $"/api/organizations/{org}/holders/{id}/proofs/{proofId}/withdrawal", new { reasonCode = "DOCUMENT_INVALID" }))
            Assert.Equal(HttpStatusCode.Created, w.StatusCode);
        var rt = _factory.RuntimeConnectionString;
        var mig = _factory.MigrationConnectionString;

        // Runtime : refus par les droits (42501).
        Assert.Equal("42501", (await SqlFailsAsync(rt, $"DELETE FROM \"Holders\" WHERE \"Id\" = {id}")).SqlState);
        Assert.Equal("42501", (await SqlFailsAsync(rt, $"UPDATE \"Holders\" SET \"RequestId\" = gen_random_uuid() WHERE \"Id\" = {id}")).SqlState);
        Assert.Equal("42501", (await SqlFailsAsync(rt, $"UPDATE \"HolderProofs\" SET \"LastValidDay\" = DATE '2099-01-01' WHERE \"Id\" = {proofId}")).SqlState);
        Assert.Equal("42501", (await SqlFailsAsync(rt, $"UPDATE \"HolderAuditLogs\" SET \"ReasonCode\" = 'FRAUD_SUSPECTED' WHERE \"HolderId\" = {id}")).SqlState);

        // Runtime, colonnes permises : le trigger encadre la modification (23000).
        Assert.Equal("23000", (await SqlFailsAsync(rt, $"UPDATE \"Holders\" SET \"LastName\" = 'Saut' , \"IdentityRevision\" = \"IdentityRevision\" + 2 WHERE \"Id\" = {id}")).SqlState);
        Assert.Equal("23000", (await SqlFailsAsync(rt, $"UPDATE \"Holders\" SET \"LastName\" = 'Sans revision' WHERE \"Id\" = {id}")).SqlState);
        Assert.Equal("23000", (await SqlFailsAsync(rt, $"UPDATE \"HolderProofs\" SET \"DocumentReference\" = 'AUTRE' WHERE \"Id\" = {proofId}")).SqlState);
        Assert.Equal("23000", (await SqlFailsAsync(rt, $"UPDATE \"HolderProofs\" SET \"DocumentReference\" = NULL, \"Issuer\" = NULL WHERE \"Id\" = {proofId}")).SqlState);

        // Propriétaire : DELETE, TRUNCATE et modification des journaux refusés par les triggers.
        foreach (var table in HolderTables)
        {
            Assert.Equal("23000", (await SqlFailsAsync(mig, $"DELETE FROM \"{table}\"")).SqlState);
            Assert.Equal("23000", (await SqlFailsAsync(mig, $"TRUNCATE \"{table}\" CASCADE")).SqlState);
        }
        Assert.Equal("23000", (await SqlFailsAsync(mig, $"UPDATE \"HolderProofWithdrawals\" SET \"ReasonCode\" = 'FRAUD_SUSPECTED' WHERE \"ProofId\" = {proofId}")).SqlState);
        Assert.Equal("23000", (await SqlFailsAsync(mig, $"UPDATE \"Holders\" SET \"OrganizationId\" = 1, \"IdentityRevision\" = \"IdentityRevision\" + 1 WHERE \"Id\" = {id}")).SqlState);

        // Un porteur effacé ne redevient jamais identifiable, et ne reçoit plus de justificatif.
        using (var erased = await EraseAsync(org, id)) Assert.Equal(HttpStatusCode.OK, erased.StatusCode);
        Assert.Equal("23000", (await SqlFailsAsync(rt,
            $"UPDATE \"Holders\" SET \"LastName\" = 'Retour', \"FirstName\" = 'X', \"BirthDate\" = DATE '2000-01-01', \"ErasedAt\" = NULL, \"ErasedBy\" = NULL, \"IdentityRevision\" = \"IdentityRevision\" + 1 WHERE \"Id\" = {id}")).SqlState);
        Assert.Equal("23000", (await SqlFailsAsync(rt, $"UPDATE \"HolderProofs\" SET \"DocumentReference\" = 'RETOUR' WHERE \"Id\" = {proofId}")).SqlState);
        Assert.Equal("23000", (await SqlFailsAsync(rt,
            $"INSERT INTO \"HolderProofs\" (\"OrganizationId\", \"HolderId\", \"RequestId\", \"ProfileId\", \"DocumentReference\", \"VerifiedOn\", \"LastValidDay\", \"CreatedBy\", \"CreatedAt\") SELECT \"OrganizationId\", \"HolderId\", gen_random_uuid(), \"ProfileId\", 'NOUVEAU', \"VerifiedOn\", \"LastValidDay\", 'x', now() FROM \"HolderProofs\" WHERE \"Id\" = {proofId}")).SqlState);
    }

    [Fact]
    public async Task Hld13_Constraints_KeepProofsInTheirOrganization_AndErasureConsistent()
    {
        var orgA = await HolderOrganizationAsync();
        var orgB = await HolderOrganizationAsync(advanceToTomorrow: false);
        var holderA = await NewHolderAsync(orgA);
        var rt = _factory.RuntimeConnectionString;

        // Justificatif d'un porteur de A sur un profil de B : refusé par la clé étrangère composite.
        Assert.Equal("23503", (await SqlFailsAsync(rt, $"""
            INSERT INTO "HolderProofs" ("OrganizationId", "HolderId", "RequestId", "ProfileId", "DocumentReference", "VerifiedOn", "LastValidDay", "CreatedBy", "CreatedAt")
            SELECT h."OrganizationId", h."Id", gen_random_uuid(), p."Id", 'X1', DATE '2027-01-01', DATE '2027-06-30', 'x', now()
            FROM "Holders" h, "Profiles" p JOIN "Organizations" o ON o."Id" = p."OrganizationId" AND o."Code" = '{orgB}'
            WHERE h."Id" = {holderA} AND p."Code" = 'SCOLAIRE'
            """)).SqlState);

        // Effacement partiel (identité restante) ou identité sans effacement : refusés par CK_Holders_Erasure.
        Assert.Equal("23514", (await SqlFailsAsync(rt,
            $"UPDATE \"Holders\" SET \"ErasedAt\" = now(), \"ErasedBy\" = 'x', \"IdentityRevision\" = \"IdentityRevision\" + 1 WHERE \"Id\" = {holderA}")).SqlState);
        Assert.Equal("23514", (await SqlFailsAsync(rt,
            $"UPDATE \"Holders\" SET \"LastName\" = NULL, \"IdentityRevision\" = \"IdentityRevision\" + 1 WHERE \"Id\" = {holderA}")).SqlState);
        // Motif libre dans l'audit, valeurs dans ChangedFields : refusés.
        Assert.Equal("23514", (await SqlFailsAsync(rt,
            $"INSERT INTO \"HolderAuditLogs\" (\"OrganizationId\", \"HolderId\", \"Action\", \"ReasonCode\", \"CreatedBy\", \"CreatedAt\") SELECT \"OrganizationId\", \"Id\", 'RECTIFIED', 'il a demandé', 'x', now() FROM \"Holders\" WHERE \"Id\" = {holderA}")).SqlState);
        Assert.Equal("23514", (await SqlFailsAsync(rt,
            $"INSERT INTO \"HolderAuditLogs\" (\"OrganizationId\", \"HolderId\", \"Action\", \"ReasonCode\", \"ChangedFields\", \"CreatedBy\", \"CreatedAt\") SELECT \"OrganizationId\", \"Id\", 'RECTIFIED', 'HOLDER_REQUEST', 'lastName=Ben', 'x', now() FROM \"Holders\" WHERE \"Id\" = {holderA}")).SqlState);
        Assert.Equal("23514", (await SqlFailsAsync(rt,
            $"INSERT INTO \"HolderAuditLogs\" (\"OrganizationId\", \"HolderId\", \"Action\", \"CreatedBy\", \"CreatedAt\") SELECT \"OrganizationId\", \"Id\", 'ERASED', 'x', now() FROM \"Holders\" WHERE \"Id\" = {holderA}")).SqlState);
    }

    // ---------------------------------------------------------------- concurrence

    [Fact]
    public async Task Hld14_ErasureRacingAProofAddition_NeverLeavesAReferenceOnAnErasedHolder()
    {
        var org = await HolderOrganizationAsync();
        for (var round = 0; round < 8; round++)
        {
            var id = await NewHolderAsync(org, "Course");
            var proofs = Enumerable.Range(0, 4).Select(i => AddProofAsync(org, id, "SCOLAIRE", $"C{round}-{i}")).ToList();
            var erasure = EraseAsync(org, id);
            var responses = await Task.WhenAll(proofs.Append(erasure));
            try
            {
                Assert.Equal(HttpStatusCode.OK, responses[^1].StatusCode);
                foreach (var proof in responses[..^1])
                    Assert.True(proof.StatusCode == HttpStatusCode.Created || await ErrorAsync(proof) == "holder_erased", proof.StatusCode.ToString());
            }
            finally
            {
                foreach (var r in responses) r.Dispose();
            }
            Assert.Equal(0L, Convert.ToInt64(await ScalarAsync(_factory.MigrationConnectionString,
                $"SELECT count(*) FROM \"HolderProofs\" WHERE \"HolderId\" = {id} AND \"DocumentReference\" IS NOT NULL"), CultureInfo.InvariantCulture));
        }
    }

    [Fact]
    public async Task Hld15_TwoRectificationsOfTheSameRevision_OnlyOneWins()
    {
        var org = await HolderOrganizationAsync();
        for (var round = 0; round < 5; round++)
        {
            var id = await NewHolderAsync(org, "Course");
            var responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(i => RectifyAsync(org, id, 1, "Nom" + (char)('a' + i))));
            try
            {
                Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
                foreach (var loser in responses.Where(r => r.StatusCode != HttpStatusCode.OK))
                    Assert.Equal("stale_holder", await ErrorAsync(loser));
            }
            finally
            {
                foreach (var r in responses) r.Dispose();
            }
            Assert.Equal(2, Convert.ToInt32(await ScalarAsync(_factory.MigrationConnectionString,
                $"SELECT \"IdentityRevision\" FROM \"Holders\" WHERE \"Id\" = {id}"), CultureInfo.InvariantCulture));
        }
    }

    // ---------------------------------------------------------------- journaux applicatifs

    [Fact]
    public async Task Hld16_ApplicationLogs_NeverContainPersonalValues()
    {
        var org = await HolderOrganizationAsync();
        const string LastName = "Kharroubiqq";
        const string Reference = "REF-KHARROUBIQQ";
        var id = await NewHolderAsync(org, LastName, "Yosraqq", "2008-08-08");
        await NewProofAsync(org, id, "SCOLAIRE", Reference);
        using (var bad = await CreateHolderAsync(org, Guid.NewGuid(), LastName + "_9")) Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        using (var stale = await RectifyAsync(org, id, 9, LastName + "x")) Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        using (var search = await SearchAsync(org, LastName)) Assert.Equal(HttpStatusCode.OK, search.StatusCode);
        using (var erased = await EraseAsync(org, id)) Assert.Equal(HttpStatusCode.OK, erased.StatusCode);

        Assert.NotEmpty(_logs.Messages);
        foreach (var secret in new[] { "Kharroubiqq", "kharroubiqq", "Yosraqq", "2008-08-08", "KHARROUBIQQ" })
            Assert.DoesNotContain(_logs.Messages, m => m.Contains(secret, StringComparison.OrdinalIgnoreCase));
    }

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public ConcurrentQueue<string> Messages { get; } = new();

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(this);

        public void Dispose()
        {
        }

        private sealed class CapturingLogger(CapturingLoggerProvider owner) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
                owner.Messages.Enqueue(formatter(state, exception) + (exception is null ? "" : " " + exception));
        }
    }
}
