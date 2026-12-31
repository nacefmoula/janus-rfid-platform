using System.Security.Cryptography;
using System.Text.Json;
using Janus.CardSecurity;
using Janus.Domain.Subscriptions;
using Janus.Edge.Hardware;
using Janus.Edge.Processing;
using Janus.Edge.Simulated;
using Janus.Edge.Terminal;
using Janus.Edge.Terminal.Hardware;
using Janus.Edge.Terminal.Services;
using Janus.Edge.Upload;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Systemd;
using Microsoft.Extensions.Options;

namespace Janus.Edge.Tests.Terminal;

/// <summary>Programme de la borne (ADR-016), monté comme en service : mise en service, passages, pannes et reprises.</summary>
public sealed class TerminalProgramTests : IDisposable
{
    private readonly TerminalBench _bench = new();

    public void Dispose() => _bench.Dispose();

    private static CancellationToken None => CancellationToken.None;

    // ------------------------------------------------------------------ réglages

    private static string[] Mistakes(string folder, params string[] settings)
    {
        using var host = TerminalBench.Build(folder, null, settings);
        return [.. Assert.Throws<OptionsValidationException>(() => host.Services.GetRequiredService<IOptions<TerminalOptions>>().Value).Failures];
    }

    [Theory]
    [InlineData("--Terminal:Code=", "Terminal:Code")]
    [InlineData("--Terminal:Code=bus-demo-01", "Terminal:Code")]
    [InlineData("--Terminal:Organization=", "Terminal:Organization")]
    [InlineData("--Terminal:Platform=http://janus.example", "Terminal:Platform")]
    [InlineData("--Terminal:Platform=http://localhost:5080", "Terminal:Platform")]
    [InlineData("--Terminal:Platform=https://user:secret@janus.example", "Terminal:Platform")]
    [InlineData("--Terminal:ServerAuthority=/nowhere/ca.crt", "Terminal:ServerAuthority : le fichier /nowhere/ca.crt n'existe pas")]
    [InlineData("--Terminal:DataDirectory=relative", "Terminal:DataDirectory")]
    [InlineData("--Terminal:RuntimeDirectory=relative", "Terminal:RuntimeDirectory")]
    [InlineData("--Terminal:BoardingFile=relative", "Terminal:BoardingFile")]
    [InlineData("--Terminal:Line=", "Terminal:Line")]
    [InlineData("--Terminal:Hardware=", "Terminal:Hardware manque")]
    [InlineData("--Terminal:Hardware=None", "Terminal:Hardware : « None » n'existe pas")]
    [InlineData("--Terminal:Hardware=1", "Terminal:Hardware : « 1 » n'existe pas")]
    [InlineData("--Terminal:Hardware=Vrai", "Terminal:Hardware : « Vrai » n'existe pas")]
    [InlineData("--Terminal:SyncInterval=bientôt", "Terminal:SyncInterval : « bientôt » n'est pas une durée")]
    [InlineData("--Terminal:SyncInterval=00:00:01", "Terminal:SyncInterval")]
    [InlineData("--Terminal:SentRetention=00:00:00", "Terminal:SentRetention")]
    [InlineData("--Terminal:Platfrom=https://elsewhere.example", "Terminal:Platfrom n'existe pas")]
    public void AWrongSetting_StopsTheTerminal_AndIsNamed(string setting, string named)
    {
        // Un réglage effacé garde sa valeur du banc ; vide, il est donné vide.
        Assert.StartsWith(named, Assert.Single(Mistakes(_bench.Folder, setting)), StringComparison.Ordinal);
    }

    [Fact]
    public void EveryMistake_IsSaidAtOnce()
    {
        var notACertificate = Path.Combine(_bench.Folder, "ca.crt");
        File.WriteAllText(notACertificate, "hello");
        var mistakes = Mistakes(_bench.Folder, "--Terminal:Code=", "--Terminal:Organisation=DEMO", "--Terminal:Hardware=Vrai", $"--Terminal:ServerAuthority={notACertificate}");
        Assert.Equal(4, mistakes.Length);
        Assert.Contains(mistakes, m => m.Contains("n'est pas un certificat", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Production", "Simulated")]
    [InlineData("Production", "SimulatedCards")]
    [InlineData("Staging", "Simulated")]
    public void ASimulatedTerminal_StartsOnlyInDevelopment(string environment, string hardware) =>
        Assert.Contains("ne démarre pas en production", Assert.Single(Mistakes(_bench.Folder, $"--environment={environment}", $"--Terminal:Hardware={hardware}")), StringComparison.Ordinal);

    // ------------------------------------------------------------------ identité

    [Fact]
    public async Task TheIdentity_SurvivesARestart_AndOnlyTheTerminalCanReadIt()
    {
        await _bench.InServiceAsync();
        var file = _bench.Files.Identity;
        if (!OperatingSystem.IsWindows())
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(file));
        var thumbprint = _bench.Services.GetRequiredService<PlatformConnection>().Identity!.Certificate.Thumbprint;

        _bench.Start();

        var identity = _bench.Services.GetRequiredService<PlatformConnection>().Identity!;
        Assert.Equal((thumbprint, _bench.Platform.Token), (identity.Certificate.Thumbprint, identity.Token));
        Assert.True(identity.Certificate.HasPrivateKey);
    }

    [Fact]
    public async Task TheIdentityOfAnotherTerminal_OrADamagedOne_IsRefused()
    {
        await _bench.InServiceAsync();
        Assert.Contains("another equipment", Assert.Throws<CryptographicException>(() => _bench.Start("--Terminal:Code=BUS-DEMO-02")).Message, StringComparison.Ordinal);
        foreach (var damaged in new[] { "", "{", "{}", "null", """{"token":"t","tokenExpiresAt":"2027-01-01T00:00:00Z","certificate":"x","privateKey":"y","listsPublicKey":"z"}""" })
        {
            File.WriteAllText(Path.Combine(_bench.Folder, "identity.json"), damaged);
            Assert.ThrowsAny<Exception>(() => _bench.Start());
        }
    }

    [Fact]
    public async Task ATerminalWithAKeyFile_EnrollsAlone_OnceThePlatformAnswers()
    {
        var key = Path.Combine(_bench.Folder, "enrollment");
        await File.WriteAllTextAsync(key, "\n  \n" + StubPlatform.EnrollmentKey + "\nune ligne de trop\n");
        _bench.Start($"--Terminal:EnrollmentKeyFile={key}");
        _bench.Platform.Offline = true;
        Assert.False(await _bench.Sync.StepAsync(None));
        Assert.Equal(TerminalState.NotEnrolled, _bench.Snapshot().State);

        _bench.Platform.Offline = false;
        Assert.True(await _bench.Sync.StepAsync(None));
        Assert.True(_bench.Passages.Step());
        Assert.Equal(TerminalState.InService, _bench.Snapshot().State);
    }

    [Fact]
    public async Task CredentialsAreRenewed_AtTwoThirdsOfTheirLife_AndKeptBeforeUse()
    {
        await _bench.InServiceAsync();
        var first = _bench.Platform.Token;
        _bench.Clock.Advance(TimeSpan.FromDays(59));
        Assert.True(await _bench.Sync.StepAsync(None));
        Assert.Equal(first, _bench.Platform.Token);

        _bench.Clock.Advance(TimeSpan.FromDays(2));
        Assert.True(await _bench.Sync.StepAsync(None));

        Assert.NotEqual(first, _bench.Platform.Token);
        Assert.Contains(_bench.Platform.Token, await File.ReadAllTextAsync(_bench.Files.Identity), StringComparison.Ordinal);
        _bench.Start();
        Assert.True(await _bench.Sync.StepAsync(None));
    }

    [Fact]
    public async Task ARefusedRenewal_DoesNotStopTheUploads_AndIsNotRetriedAtOnce()
    {
        await _bench.InServiceAsync();
        _bench.Platform.RefuseCredentials = true;
        _bench.Clock.Advance(TimeSpan.FromDays(61));
        Assert.True(await _bench.Sync.StepAsync(None));
        _bench.Tap(_bench.Sold());
        Assert.True(await _bench.Sync.StepAsync(None));

        Assert.Equal(0, _bench.Journal.UnsentCount);
        Assert.Equal(2, _bench.Platform.Requests.Count(r => r.EndsWith("/credentials", StringComparison.Ordinal)));
    }

    // ------------------------------------------------------------------ passages

    [Fact]
    public async Task ATappedCard_IsAccepted_Journaled_Written_AndSent()
    {
        await _bench.InServiceAsync();

        var signal = _bench.Tap(_bench.Sold());

        Assert.True(signal.Accepted, signal.Reason);
        Assert.Equal(1, _bench.Journal.UnsentCount);
        Assert.True(await _bench.Sync.StepAsync(None));
        var received = Assert.Single(_bench.Platform.Received);
        Assert.Equal(("ACCEPTED", 1, "LINE_DEFAULT"), (received.GetProperty("decision").GetString(), received.GetProperty("cardTransactionCounter").GetInt32(), received.GetProperty("sectionSource").GetString()));
        Assert.Equal(0, _bench.Journal.UnsentCount);

        // La carte a bien été écrite : une minute après, elle porte déjà ce passage.
        _bench.Clock.Advance(TimeSpan.FromMinutes(2));
        Assert.True(_bench.Tap(EdgeTestRig.Uid).Accepted);
        Assert.True(await _bench.Sync.StepAsync(None));
        Assert.Equal(2, _bench.Platform.Received[1].GetProperty("cardTransactionCounter").GetInt32());
    }

    [Fact]
    public async Task OnePresentation_IsOnePassage_EvenWithAShakyHand()
    {
        await _bench.InServiceAsync();
        _bench.Put(_bench.Sold());
        for (var i = 0; i < 20; i++)
        {
            Assert.True(_bench.Passages.Step());
            _bench.Clock.Advance(TimeSpan.FromMilliseconds(50));
        }
        File.Delete(_bench.Files.Field);
        Assert.True(_bench.Passages.Step());
        _bench.Clock.Advance(TimeSpan.FromMilliseconds(200));
        _bench.Put(EdgeTestRig.Uid);
        Assert.True(_bench.Passages.Step());
        Assert.Single(_bench.Signal.Signals);

        _bench.Lift();
        var second = _bench.Tap(EdgeTestRig.Uid);
        Assert.Equal((false, SubscriptionValidationReasons.AlreadyValidated), (second.Accepted, second.Reason));
    }

    [Fact]
    public async Task WithoutNetwork_PassagesContinue_ThroughAPowerCut_AndLeaveInOrderLater()
    {
        await _bench.InServiceAsync();
        var uids = new[] { "04A1B2C3D4E501", "04A1B2C3D4E502", "04A1B2C3D4E503" };
        foreach (var uid in uids)
            _bench.Tap(_bench.Sold(uid)); // vues une fois avec le réseau
        Assert.True(await _bench.Sync.StepAsync(None));

        _bench.Platform.Offline = true;
        Assert.True(await _bench.Sync.StepAsync(None)); // rien à échanger : la coupure n'est pas encore connue
        _bench.Clock.Advance(TimeSpan.FromMinutes(5));
        Assert.False(await _bench.Sync.StepAsync(None));
        Assert.True(_bench.Tap(uids[0]).Accepted);
        _bench.Start(); // le bus coupe le contact, puis repart, toujours sans réseau
        Assert.True(_bench.Tap(uids[1]).Accepted);
        Assert.False(await _bench.Sync.StepAsync(None));
        var status = _bench.Snapshot();
        Assert.Equal((TerminalState.InService, 2, Problem.Unreachable), (status.State, status.Unsent, status.Problem));

        _bench.Platform.Offline = false;
        Assert.True(await _bench.Sync.StepAsync(None));
        Assert.Equal([1, 2, 3, 4, 5], _bench.Platform.Received.Select(e => e.GetProperty("sequence").GetInt32()));
        Assert.Null(_bench.Snapshot().Problem);
    }

    [Fact]
    public async Task ACardBlockedByThePlatform_IsRefused_AtTheNextExchange()
    {
        await _bench.InServiceAsync();
        var uid = _bench.Sold();
        _bench.Platform.Opposed.Add(uid);
        _bench.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.True(await _bench.Sync.StepAsync(None));
        Assert.False(_bench.Tap(uid).Accepted);
    }

    [Fact]
    public async Task ForeignCards_AreRefused_WithoutHarm()
    {
        await _bench.InServiceAsync();
        foreach (var uid in new[] { "08123456", "04FFFFFFFFFFFF", "../../etc/passwd", "ZZ" })
            Assert.False(_bench.Tap(uid).Accepted);
        Assert.True(_bench.Tap(_bench.Sold()).Accepted);
        Assert.Equal([$"{EdgeTestRig.Uid}.json"], Directory.GetFiles(_bench.Files.Cards).Select(Path.GetFileName));
    }

    [Fact]
    public void BeforeItsFirstLists_TheTerminalSaysItIsNotReady_AndWritesNothing()
    {
        _bench.Start();
        var signal = _bench.Tap(EdgeTestRig.Uid);
        Assert.Equal((false, EdgeSignalReasons.TerminalNotReady), (signal.Accepted, signal.Reason));
        Assert.Equal(0, _bench.Journal.UnsentCount);
    }

    [Fact]
    public async Task ForgedLists_AreRefused_AndTheOldOnesStayInService()
    {
        await _bench.InServiceAsync();
        Assert.True(_bench.Tap(_bench.Sold()).Accepted);
        using var elsewhere = new StubPlatform(_bench.Clock);
        foreach (var forged in new[] { elsewhere.Lists(), _bench.Platform.Lists("OTHER"), "rubbish" })
        {
            _bench.Platform.ForgedLists = forged;
            _bench.Clock.Advance(TimeSpan.FromMinutes(1));
            Assert.False(await _bench.Sync.StepAsync(None));
        }
        Assert.True(_bench.Tap(EdgeTestRig.Uid).Accepted);
        Assert.Equal("Les listes reçues sont illisibles.", _bench.Snapshot().Problem);
    }

    [Fact]
    public async Task AfterADayWithoutLists_TheTerminalIsDegraded_ButStillWorks()
    {
        await _bench.InServiceAsync();
        var uid = _bench.Sold();
        Assert.True(_bench.Tap(uid).Accepted);
        _bench.Platform.Offline = true;
        _bench.Clock.Advance(TimeSpan.FromHours(25));
        Assert.True(_bench.Tap(uid).Accepted);
        Assert.Equal(TerminalState.Degraded, _bench.Snapshot().State);
    }

    // ------------------------------------------------------------------ position

    [Fact]
    public async Task ThePositionOfTheVehicle_IsUsedWhileFresh_AndNeverStopsAPassage()
    {
        await _bench.InServiceAsync();
        var vehicle = _bench.Vehicle;
        var expected = new BoardingRequest("L1", "S1", SectionSource.LineDefault);
        Assert.Equal(expected, vehicle.Current());

        Position(new { line = "20", section = "S4", source = "GPS", at = _bench.Clock.GetUtcNow() }, 1);
        Assert.Equal(new BoardingRequest("20", "S4", SectionSource.Gps), vehicle.Current());
        _bench.Clock.Advance(TimeSpan.FromMinutes(16));
        Assert.Equal(expected, vehicle.Current());

        Position(new { line = "20", section = "S4", source = "GPS", at = _bench.Clock.GetUtcNow().AddHours(2) }, 2);
        Assert.Equal(expected, vehicle.Current());
        Position(new { line = "20", section = "bad code", source = "GPS", at = _bench.Clock.GetUtcNow() }, 3);
        Assert.Equal(expected, vehicle.Current());
        await File.WriteAllTextAsync(Boarding, "{");
        _bench.Vehicle.Refresh();
        Assert.Equal(expected, vehicle.Current());
    }

    private string Boarding => Path.Combine(_bench.Folder, "vehicle.json");

    private void Position(object position, int version)
    {
        File.WriteAllText(Boarding, JsonSerializer.Serialize(position));
        File.SetLastWriteTimeUtc(Boarding, DateTime.UnixEpoch.AddDays(version));
        _bench.Vehicle.Refresh();
    }

    [Fact]
    public async Task WhateverTheVehiclePutsThere_IsNeverFollowed_AndNeverBlocks()
    {
        if (OperatingSystem.IsWindows())
            return;
        await _bench.InServiceAsync();
        var expected = new BoardingRequest("L1", "S1", SectionSource.LineDefault);
        var genuine = Path.Combine(_bench.Folder, "genuine.json");
        await File.WriteAllTextAsync(genuine, JsonSerializer.Serialize(new { line = "20", section = "S4", source = "GPS", at = _bench.Clock.GetUtcNow() }));

        File.CreateSymbolicLink(Boarding, genuine);
        _bench.Vehicle.Refresh();
        Assert.Equal(expected, _bench.Vehicle.Current());
        File.Delete(Boarding);

        await File.WriteAllTextAsync(Boarding, (await File.ReadAllTextAsync(genuine)).PadRight(5000));
        _bench.Vehicle.Refresh();
        Assert.Equal(expected, _bench.Vehicle.Current());
        File.Delete(Boarding);

        using (var mkfifo = System.Diagnostics.Process.Start("mkfifo", Boarding))
            await mkfifo.WaitForExitAsync();
        await Task.Run(_bench.Vehicle.Refresh).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(expected, _bench.Vehicle.Current());
    }

    // ------------------------------------------------------------------ pannes

    private sealed class BrokenHardware(ITerminalHardware inner) : ITerminalHardware, ICardReader
    {
        public bool Unplugged { get; set; }
        public bool Poisoned { get; set; }
        public string Description => inner.Description;
        public ICardReader Reader => this;
        public ICodeReader CodeReader => inner.CodeReader;
        public ISecureModule SecureModule => Poisoned ? throw new InvalidOperationException("poisoned") : inner.SecureModule;
        public IPassengerSignal Signal => inner.Signal;
        public ICardSession? DetectCard() => Unplugged ? throw new CardReaderUnavailableException() : inner.Reader.DetectCard();
        public void Dispose() => inner.Dispose();
    }

    private static TerminalBench Fragile(out Func<BrokenHardware> hardware)
    {
        BrokenHardware? broken = null;
        hardware = () => broken!;
        return new TerminalBench(services => services.Replace(ServiceDescriptor.Singleton<ITerminalHardware>(sp =>
            broken = new BrokenHardware(ActivatorUtilities.CreateInstance<SimulatedHardware>(sp)))));
    }

    [Fact]
    public async Task AnUnpluggedReader_IsAFault_UntilItAnswersAgain()
    {
        using var bench = Fragile(out var hardware);
        await bench.InServiceAsync();
        Assert.True(bench.Passages.Step());
        Assert.Equal(TerminalState.InService, bench.Snapshot().State);
        hardware().Unplugged = true;
        Assert.False(bench.Passages.Step());
        Assert.Equal((TerminalState.Fault, "Lecteur injoignable : vérifiez qu'il est branché et que le service pcscd tourne."), (bench.Snapshot().State, bench.Snapshot().Problem));
        hardware().Unplugged = false;
        Assert.True(bench.Passages.Step());
        Assert.Equal(TerminalState.InService, bench.Snapshot().State);
    }

    [Fact]
    public async Task ACardThatBreaksTheProgram_DoesNotDepriveTheNextOne()
    {
        using var bench = Fragile(out var hardware);
        await bench.InServiceAsync();
        bench.Sold();
        hardware().Poisoned = true;
        bench.Put("04FFFFFFFFFFFF");
        Assert.True(bench.Passages.Step());
        bench.Lift();
        hardware().Poisoned = false;

        bench.Put(EdgeTestRig.Uid);
        Assert.True(bench.Passages.Step());
        Assert.True(bench.Snapshot().LastPassage!.Accepted);
        Assert.Equal("…E5F6", bench.Snapshot().LastPassage!.Card);
    }

    private sealed class WatchdogSpy : ISystemdNotifier
    {
        public int Pings { get; private set; }
        public bool IsEnabled => true;
        public void Notify(ServiceState state) => Pings++;
    }

    [Fact]
    public async Task TheWatchdog_IsFedOnlyWhileCardsAreRead()
    {
        var watchdog = new WatchdogSpy();
        using var bench = new TerminalBench(services => services.Replace(ServiceDescriptor.Singleton<ISystemdNotifier>(watchdog)));
        await bench.InServiceAsync();
        Assert.True(bench.Passages.Step());
        bench.Status.Step();
        Assert.Equal(1, watchdog.Pings);
        bench.Clock.Advance(TimeSpan.FromSeconds(30));
        bench.Status.Step();
        Assert.Equal(1, watchdog.Pings);
        Assert.True(bench.Passages.Step());
        bench.Status.Step();
        Assert.Equal(2, watchdog.Pings);
    }

    [Fact]
    public void TheWaitBetweenFailures_Doubles_UpToItsCeiling_WithSomeChance()
    {
        var low = new Backoff(TimeSpan.FromSeconds(5), TimeSpan.FromMinutes(5), () => 0);
        var high = new Backoff(TimeSpan.FromSeconds(5), TimeSpan.FromMinutes(5), () => 1);
        Assert.Equal([2.5, 5, 10, 20, 40, 80, 150, 150], Enumerable.Range(0, 8).Select(_ => low.Next().TotalSeconds));
        Assert.Equal([5, 10, 20, 40, 80, 160, 300, 300], Enumerable.Range(0, 8).Select(_ => high.Next().TotalSeconds));
        for (var i = 0; i < 100; i++)
            Assert.Equal(300, high.Next().TotalSeconds);
        high.Reset();
        Assert.Equal(5, high.Next().TotalSeconds);
    }

    // ------------------------------------------------------------------ cartes simulées

    [Fact]
    public void AVirtualCard_GoesThroughItsFile_Unchanged_AndATamperedFileIsRefused()
    {
        var perimeter = SubscriptionPerimeter.ForLines([new LineSections("L1", ["S1", "S2"])]);
        var contract = new SubscriptionContract(1, "LINE", new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 30), perimeter, SubscriptionVariant.SundaysAndHolidays, EdgeTestRig.Sale);
        var rig = new EdgeTestRig();
        var card = EdgeTestRig.IssueCard([EdgeTestRig.Contract(), contract], new CardProfile("SCOLAIRE", new DateOnly(2027, 6, 30)));
        Assert.True(rig.Tap(card).Signal.Accepted);

        var json = JsonSerializer.Serialize(card.ToFile(), TwinCards.Json);
        var back = VirtualCardFiles.Restore(SimulationKeySet.Test, JsonSerializer.Deserialize<VirtualCardFile>(json, TwinCards.Json)!);
        Assert.Equal(json, JsonSerializer.Serialize(back.ToFile(), TwinCards.Json));
        rig.Clock.Now += TimeSpan.FromMinutes(5);
        Assert.True(rig.Tap(back).Signal.Accepted);

        var forged = card.ToFile() with { Contracts = [card.ToFile().Contracts[0] with { LastServiceDay = new DateOnly(2027, 12, 30) }] };
        Assert.False(new EdgeTestRig().Tap(VirtualCardFiles.Restore(SimulationKeySet.Test, forged)).Signal.Accepted);
    }

    [Fact]
    public async Task ANewSaleAtTheCounter_ReachesTheSimulatedCard_WithoutLosingItsPassages()
    {
        await _bench.InServiceAsync();
        Assert.True(_bench.Tap(_bench.Sold()).Accepted);
        _bench.Clock.Advance(TimeSpan.FromDays(30)); // abonnement terminé
        Assert.True(await _bench.Sync.StepAsync(None));
        Assert.False(_bench.Tap(EdgeTestRig.Uid).Accepted);

        var renewed = new SubscriptionContract(0, "MONTH-NETWORK", new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 30), SubscriptionPerimeter.Network, SubscriptionVariant.AllDays, new SaleReference("GUICHET-01", 42));
        _bench.Platform.Cards[EdgeTestRig.Uid] = EdgeTestRig.IssueCard([renewed]).ToFile();
        Assert.True(_bench.Tap(EdgeTestRig.Uid).Accepted);
        Assert.True(await _bench.Sync.StepAsync(None));
        Assert.Equal(2, _bench.Platform.Received[^1].GetProperty("cardTransactionCounter").GetInt32());
    }

    [Fact]
    public async Task TheCopyOfThePlatform_NeverErasesTheLastPassageOfTheCard()
    {
        await _bench.InServiceAsync();
        Assert.True(_bench.Tap(_bench.Sold()).Accepted);
        // La plateforme a reçu le passage : sa copie a le même compteur, mais ne connaît pas les passages.
        _bench.Platform.Cards[EdgeTestRig.Uid] = _bench.Platform.Cards[EdgeTestRig.Uid] with { TransactionCounter = 1 };
        Assert.Equal(SubscriptionValidationReasons.AlreadyValidated, _bench.Tap(EdgeTestRig.Uid).Reason);
    }
}
