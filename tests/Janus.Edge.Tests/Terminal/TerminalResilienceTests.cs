using System.Net;
using System.Security.Cryptography;
using Janus.Domain.Subscriptions;
using Janus.Edge.Hardware;
using Janus.Edge.Processing;
using Janus.Edge.Terminal;
using Janus.Edge.Upload;
using static Janus.Edge.Storage.SqliteEdgeStore;

namespace Janus.Edge.Tests.Terminal;

/// <summary>
/// Ce qui a fait tomber la borne pendant sa relecture par une personne extérieure à son écriture : chaque situation reste ici.
/// </summary>
public sealed class TerminalResilienceTests : IDisposable
{
    private readonly TerminalBench _bench = new();

    public void Dispose() => _bench.Dispose();

    private static CancellationToken None => CancellationToken.None;

    private Task<bool> Exchange() => _bench.Sync.StepAsync(None);

    // ------------------------------------------------------------------ réponses inattendues

    [Theory]
    [InlineData("<html>maintenance</html>")]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("""{"results":null}""")]
    [InlineData("""{"results":[null]}""")]
    [InlineData("""{"results":"none"}""")]
    public async Task AnUnexpectedAnswer_StopsNothing_AndLosesNothing(string answer)
    {
        await _bench.InServiceAsync();
        Assert.True(_bench.Tap(_bench.Sold()).Accepted);
        _bench.Platform.OddBatchAnswer = answer;

        Assert.False(await Exchange());

        Assert.Equal(1, _bench.Journal.UnsentCount);
        Assert.Contains("illisible", _bench.Snapshot().Problem, StringComparison.Ordinal);
        _bench.Platform.OddBatchAnswer = null;
        Assert.True(await Exchange());
        Assert.Equal(0, _bench.Journal.UnsentCount);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("\"\"")]
    [InlineData("\"PERDU\"")]
    public async Task AResultOutsideTheContract_IsNotAnAnswer(string result)
    {
        await _bench.InServiceAsync();
        _bench.Tap(_bench.Sold());
        var id = _bench.Journal.Unsent(1)[0].EventId;
        _bench.Platform.OddBatchAnswer = $$"""{"results":[{"eventId":"{{id}}","sequence":1,"result":{{result}}}]}""";
        Assert.False(await Exchange().WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal((1, Problem.IncompleteAnswer), (_bench.Journal.UnsentCount, _bench.Snapshot().Problem));
    }

    [Fact]
    public async Task AnEmptyKeyFile_IsNotAKey()
    {
        var key = Path.Combine(_bench.Folder, "enrollment");
        await File.WriteAllTextAsync(key, "\n \n");
        _bench.Start($"--Terminal:EnrollmentKeyFile={key}");
        Assert.False(await Exchange());
        Assert.Equal((TerminalState.NotEnrolled, Problem.NotEnrolled), (_bench.Snapshot().State, _bench.Snapshot().Problem));
    }

    // ------------------------------------------------------------------ listes refusées

    [Fact]
    public async Task WithALateClock_TheListsAreRefused_ButThePassagesLeave()
    {
        await _bench.InServiceAsync();
        _bench.Tap(_bench.Sold());
        _bench.Clock.Advance(TimeSpan.FromMinutes(1));
        _bench.Platform.ForgedLists = _bench.Platform.Lists();
        _bench.Clock.Correct(TimeSpan.FromMinutes(-6));

        Assert.False(await Exchange());

        Assert.Single(_bench.Platform.Received);
        Assert.Equal("L'horloge de la borne retarde : réglez l'heure.", _bench.Snapshot().Problem);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task ListsThatDoNotArrive_HoldNoPassageBack(HttpStatusCode status)
    {
        await _bench.InServiceAsync();
        var uid = _bench.Sold();
        _bench.Platform.ListsStatus = status;
        for (var i = 1; i <= 3; i++)
        {
            _bench.Clock.Advance(TimeSpan.FromMinutes(5));
            _bench.Tap(uid);
            Assert.False(await Exchange());
            Assert.Equal((i, 0), (_bench.Platform.Received.Count, _bench.Journal.UnsentCount));
            Assert.NotEqual(Problem.Unreachable, _bench.Snapshot().Problem);
        }
        // Rien à envoyer : les listes ne sont pas redemandées à chaque tour, puis elles reviennent.
        _bench.Platform.ListsStatus = null;
        _bench.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.True(await Exchange());
        Assert.Null(_bench.Snapshot().Problem);
    }

    [Fact]
    public async Task WhenThePlatformChangesItsKey_ARenewalBringsTheNewOne_Once()
    {
        await _bench.InServiceAsync();
        _bench.Tap(_bench.Sold());
        _bench.Platform.ChangeListsKey();
        _bench.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.False(await Exchange());
        Assert.Single(_bench.Platform.Received);

        Assert.True(await Exchange());
        Assert.Null(_bench.Snapshot().Problem);

        // Une clé qui ne vient jamais ne fait pas redemander des identifiants sans fin.
        using var elsewhere = new StubPlatform(_bench.Clock);
        for (var i = 0; i < 20; i++)
        {
            _bench.Clock.Advance(TimeSpan.FromMinutes(1));
            _bench.Platform.ForgedLists = elsewhere.Lists();
            Assert.False(await Exchange());
        }
        Assert.InRange(_bench.Platform.Requests.Count(r => r.EndsWith("/credentials", StringComparison.Ordinal)), 2, 3);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(480)]
    public async Task AClockCorrectedBackwards_DoesNotDelayTheLists(int hours)
    {
        _bench.Clock.Correct(TimeSpan.FromHours(hours));
        await _bench.InServiceAsync();
        var uid = _bench.Sold();
        _bench.Clock.Correct(TimeSpan.FromHours(-hours));
        _bench.Start(); // les listes datées du futur sont refusées à la reprise
        _bench.Platform.Opposed.Add(uid);
        _bench.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.True(await Exchange());
        Assert.Equal(SubscriptionValidationReasons.CardOpposed, _bench.Tap(uid).Reason);
    }

    [Fact]
    public async Task ListsAskedOnTime_WhateverTheClockDoes()
    {
        await _bench.InServiceAsync();
        int Asked() => _bench.Platform.Requests.Count(r => r.EndsWith("/lists", StringComparison.Ordinal));
        var before = Asked();
        _bench.Clock.Correct(TimeSpan.FromHours(-3));
        _bench.Clock.Advance(TimeSpan.FromMinutes(1));
        await Exchange();
        Assert.Equal(before + 1, Asked());
    }

    [Fact]
    public async Task RestartedOfflineWithALateClock_TheTerminalServes_AsSoonAsTheTimeIsRight()
    {
        await _bench.InServiceAsync();
        var uid = _bench.Sold();
        Assert.True(_bench.Tap(uid).Accepted);
        _bench.Clock.Advance(TimeSpan.FromMinutes(2));
        _bench.Platform.Offline = true;
        _bench.Clock.Correct(TimeSpan.FromMinutes(-20));
        _bench.Start();
        Assert.Equal(EdgeSignalReasons.TerminalNotReady, _bench.Tap(uid).Reason);
        Assert.Equal((TerminalState.NotReady, "L'horloge de la borne retarde : réglez l'heure."), (_bench.Snapshot().State, _bench.Snapshot().Problem));

        _bench.Clock.Correct(TimeSpan.FromMinutes(20));
        Assert.True(_bench.Tap(uid).Accepted);
    }

    // ------------------------------------------------------------------ disque

    // SQLite refuse toute écriture, comme sur un disque plein ou en lecture seule ; les lectures marchent encore.
    private void DiskRefuses(bool refuses) => _bench.Store.Run(connection => Execute(connection, $"PRAGMA query_only = {(refuses ? "ON" : "OFF")}"));

    [Fact]
    public async Task ADiskThatRefusesToWrite_StaysAFault_UntilItAcceptsAgain()
    {
        await _bench.InServiceAsync();
        var uid = _bench.Sold();
        Assert.True(_bench.Tap(uid).Accepted);
        _bench.Clock.Advance(TimeSpan.FromMinutes(2));
        DiskRefuses(true);
        Assert.Equal(EdgeSignalReasons.JournalUnavailable, _bench.Tap(uid).Reason);

        for (var i = 0; i < 10; i++)
        {
            _bench.Clock.Advance(TimeSpan.FromSeconds(10));
            await Exchange();
            Assert.True(_bench.Passages.Step());
            Assert.Equal((TerminalState.Fault, Problem.DiskRefuses), (_bench.Snapshot().State, _bench.Snapshot().Problem));
        }

        DiskRefuses(false);
        _bench.Clock.Advance(TimeSpan.FromSeconds(10));
        Assert.True(_bench.Passages.Step());
        Assert.True(await Exchange());
        Assert.Equal(TerminalState.InService, _bench.Snapshot().State);
    }

    [Fact]
    public async Task AFullDisk_IsFoundBeforeTheNextTraveller()
    {
        await _bench.InServiceAsync();
        Assert.True(_bench.Passages.Step());
        Assert.Equal(TerminalState.InService, _bench.Snapshot().State);
        DiskRefuses(true);
        _bench.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.True(_bench.Passages.Step());
        Assert.Equal(TerminalState.Fault, _bench.Snapshot().State);
    }

    [Fact]
    public async Task ARenewal_IsNotAskedWithoutAPlaceToKeepIt_AndIsNotLostIfTheDiskFailsLater()
    {
        await _bench.InServiceAsync();
        int Asked() => _bench.Platform.Requests.Count(r => r.EndsWith("/credentials", StringComparison.Ordinal));
        _bench.Clock.Advance(TimeSpan.FromDays(61));
        // Un dossier à la place d'un fichier : l'écriture échoue, même pour l'administrateur qui lance ces essais.
        var probe = Directory.CreateDirectory(Path.Combine(_bench.Folder, "check"));
        Assert.True(await Exchange());
        Assert.Equal(1, Asked());
        probe.Delete();

        File.Delete(_bench.Files.Identity);
        var blocked = Directory.CreateDirectory(_bench.Files.Identity);
        _bench.Clock.Advance(TimeSpan.FromHours(2));
        Assert.True(await Exchange());
        Assert.Equal(2, Asked());
        Assert.Equal(_bench.Platform.Token, _bench.Connection.Identity!.Token); // la nouvelle sert déjà

        blocked.Delete();
        Assert.True(await Exchange());
        Assert.Contains(_bench.Platform.Token, await File.ReadAllTextAsync(_bench.Files.Identity), StringComparison.Ordinal);
        Assert.Equal(2, Asked());
    }

    [Fact]
    public void AFileIsReplaced_WithoutFollowingALink_AndLeavesNothingBehind()
    {
        if (OperatingSystem.IsWindows())
            return;
        var precious = Path.Combine(_bench.Folder, "precious");
        var target = Path.Combine(_bench.Folder, "status.json");
        File.WriteAllText(precious, "precious");
        File.CreateSymbolicLink(target, precious);
        File.CreateSymbolicLink(target + ".new", precious);
        TerminalFiles.Replace(target, "status", durable: false);
        Assert.Equal(("precious", "status"), (File.ReadAllText(precious), File.ReadAllText(target)));

        var left = Path.Combine(_bench.Folder, "identity.json.0123.new");
        File.WriteAllText(left, "half");
        var beingWritten = Path.Combine(_bench.Folder, "identity.json.4567.new");
        File.WriteAllText(beingWritten, "« enroll » est en train de l'écrire");
        File.SetLastWriteTimeUtc(left, DateTime.UtcNow.AddMinutes(-2));
        File.Delete(target + ".new");
        _bench.Start();
        Assert.Equal([beingWritten], Directory.GetFiles(_bench.Folder, "*.new"));
        Assert.Equal("precious", File.ReadAllText(precious));
    }

    // ------------------------------------------------------------------ identité

    [Fact]
    public async Task AnIdentityWrittenBesideARunningTerminal_IsPickedUp()
    {
        _bench.Start();
        Assert.False(await Exchange());
        await EnrollBesideAsync(StubPlatform.EnrollmentKey);

        Assert.True(await Exchange());
        Assert.True(_bench.Tap(_bench.Sold()).Accepted);
    }

    [Fact]
    public async Task AfterANewKey_TheTerminalSaysSo_AndRecoversWithoutARestart()
    {
        await _bench.InServiceAsync();
        _bench.Tap(_bench.Sold());
        var key = _bench.Platform.GiveNewKey();
        Assert.False(await Exchange());
        Assert.Contains("enroll --replace", _bench.Snapshot().Problem, StringComparison.Ordinal);
        Assert.Equal(1, _bench.Journal.UnsentCount);

        await EnrollBesideAsync(key);
        Assert.True(await Exchange());
        Assert.Equal(0, _bench.Journal.UnsentCount);
        Assert.Null(_bench.Snapshot().Problem);
    }

    // Ce que fait « janus-terminal enroll » : un autre programme, sur les mêmes fichiers.
    private async Task EnrollBesideAsync(string key)
    {
        using var beside = new PlatformConnection(Microsoft.Extensions.Options.Options.Create(new TerminalOptions
        {
            Code = TerminalBench.Code, Organization = "DEMO", Platform = "https://janus.example:8444", DataDirectory = _bench.Folder, Hardware = HardwareKind.Simulated
        }), _bench.Files, new TerminalHealth(_bench.Clock), _ => _bench.Platform.Handler());
        await beside.EnrollAsync(key, None);
    }

    [Fact]
    public async Task TheKeyOfAnotherTerminal_NeverReplacesAWorkingIdentity()
    {
        await _bench.InServiceAsync();
        var mine = await File.ReadAllTextAsync(_bench.Files.Identity);
        var key = _bench.Platform.GiveNewKey();
        _bench.Platform.KeyOwner = "BUS-DEMO-02";

        var refused = await Assert.ThrowsAsync<WrongKeyException>(() => EnrollBesideAsync(key));

        Assert.Contains("BUS-DEMO-02", Problem.Of(refused), StringComparison.Ordinal);
        Assert.Equal(mine, await File.ReadAllTextAsync(_bench.Files.Identity));
    }

    [Fact]
    public async Task ASequenceThatCouldNotBeResumed_IsResumedLater()
    {
        _bench.Start();
        _bench.Platform.LastSequence = 500;
        await EnrollBesideAsync(StubPlatform.EnrollmentKey);
        DiskRefuses(true);
        Assert.False(await Exchange());
        Assert.Equal(TerminalState.Fault, _bench.Snapshot().State);

        DiskRefuses(false);
        Assert.True(await Exchange());
        _bench.Tap(_bench.Sold());
        Assert.True(await Exchange());
        Assert.Equal(502, Assert.Single(_bench.Platform.Received).GetProperty("sequence").GetInt64());
    }

    [Fact]
    public async Task WithANewDisk_TheSequenceResumes_AfterTheLastPassageReceived()
    {
        _bench.Platform.LastSequence = 40_005;
        await _bench.InServiceAsync();
        _bench.Start(); // « enroll », puis « run »
        _bench.Tap(_bench.Sold());
        Assert.True(await Exchange());
        Assert.Equal(40_007, Assert.Single(_bench.Platform.Received).GetProperty("sequence").GetInt64());
    }

    // ------------------------------------------------------------------ carte illisible

    [Fact]
    public async Task ACardThatCannotBeRead_GetsARedLight_AndTheNextOneIsServed()
    {
        await _bench.InServiceAsync();
        _bench.NextCardIsUnreadable = true;
        Assert.True(_bench.Passages.Step());
        Assert.Equal(new PassengerSignal(false, SubscriptionValidationReasons.CardDataInvalid), Assert.Single(_bench.Signal.Signals));
        Assert.Equal((TerminalState.InService, 0), (_bench.Snapshot().State, _bench.Journal.UnsentCount));
        Assert.True(_bench.Tap(_bench.Sold()).Accepted);
    }

    // ------------------------------------------------------------------ état

    [Fact]
    public async Task ACleanStop_IsNotTakenForAService()
    {
        await _bench.InServiceAsync();
        Assert.True(_bench.Passages.Step());
        Assert.Equal((TerminalState.InService, "Simulated"), (_bench.Snapshot().State, _bench.Snapshot().Hardware));
        await _bench.Status.StopAsync(None);
        Assert.Equal(TerminalState.Stopped, TerminalSnapshot.Read(_bench.Files.Status)!.State);
    }

    [Theory]
    [InlineData("superseded_token", 401, "enroll --replace")]
    [InlineData("revoked_token", 401, "révoquée")]
    [InlineData("not_found", 404, "vérifiez le port")]
    [InlineData("client_certificate_missing", 403, "certificat de cette borne")]
    [InlineData("something_new", 400, "something_new")]
    [InlineData(null, 418, "418")]
    public void ARefusalOfThePlatform_IsExplained(string? error, int status, string expected) =>
        Assert.Contains(expected, Problem.Of(new EdgePlatformException(status, error)), StringComparison.Ordinal);

    [Fact]
    public void AWrongServerCertificate_IsNotTakenForAMissingNetwork()
    {
        var refused = new EdgePlatformUnavailableException("The platform is unreachable.", new HttpRequestException("The SSL connection could not be established, see inner exception.",
            new System.Security.Authentication.AuthenticationException("The remote certificate is invalid because of errors in the certificate chain: UntrustedRoot")));
        Assert.Contains("Terminal:ServerAuthority", Problem.Of(refused), StringComparison.Ordinal);
        Assert.Equal(Problem.Unreachable, Problem.Of(new EdgePlatformUnavailableException()));
        Assert.Contains("--replace", Problem.Of(new CryptographicException("The equipment identity cannot be read.")), StringComparison.Ordinal);
    }

    [Fact]
    public void EveryReasonOfTheRule_HasAName()
    {
        var reasons = typeof(SubscriptionValidationReasons).GetFields().Concat(typeof(EdgeSignalReasons).GetFields()).Where(f => f.IsLiteral).Select(f => (string)f.GetRawConstantValue()!).ToList();
        Assert.NotEmpty(reasons);
        Assert.All(reasons.Where(r => r != EdgeSignalReasons.TerminalFault), r => Assert.NotEqual("Panne de la borne", Problem.ReasonName(r)));
    }
}
