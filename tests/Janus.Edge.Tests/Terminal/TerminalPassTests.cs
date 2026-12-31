using System.Security.Cryptography;
using Janus.Domain.Catalog;
using Janus.Domain.Holders;
using Janus.Domain.Passes;
using Janus.Edge.Hardware;
using Janus.Edge.Processing;
using Janus.Edge.Terminal;
using Janus.Edge.Terminal.Services;

namespace Janus.Edge.Tests.Terminal;

/// <summary>ADR-022 — titres numériques devant le lecteur d'une borne : le feu, le journal et l'envoi.</summary>
public sealed class TerminalPassTests : IDisposable
{
    private readonly TerminalBench _bench = new();
    private readonly ECDsa _phone = ECDsa.Create(ECCurve.NamedCurves.nistP256);

    public void Dispose()
    {
        _bench.Dispose();
        _phone.Dispose();
    }

    private string Signed(long passId = 42, string kind = PassKinds.Mobile, string? credential = null)
    {
        var today = DateOnly.FromDateTime(_bench.Clock.GetUtcNow().UtcDateTime);
        return PassTicketFormat.Sign(new PassTicket
        {
            OrganizationCode = "DEMO", CredentialCode = credential ?? PassTicketFormat.NewCredentialCode(), PassId = passId, Kind = kind, ProfileNature = ProfileNatures.Civil,
            Variant = ProductVariants.AllDays, FirstServiceDay = today.AddDays(-3), LastServiceDay = today.AddDays(20), ExpiresAt = _bench.Clock.GetUtcNow().AddDays(20), DisplayName = "Sami T.",
            BirthYear = 1996, Perimeter = PassPerimeter.WholeNetwork, DeviceKey = kind == PassKinds.Mobile ? PassKeys.ExportPoint(_phone) : ""
        }, _bench.Platform.PassKey);
    }

    private string Shown(string signed) => PassInspection.Present(signed, _bench.Clock.GetUtcNow(), _phone);

    private static (bool, string) Answer(PassengerSignal signal) => (signal.Accepted, signal.Reason);

    [Fact]
    public async Task Edp01_AValidPhone_TurnsTheLightGreen_WithoutTheNetwork_AndIsSentLater()
    {
        await _bench.InServiceAsync();
        _bench.Platform.Offline = true;
        Assert.Equal((true, PassReasons.Valid), Answer(_bench.Scan(Shown(Signed(credential: "abcdefghijklWXYZ")))));
        Assert.False(_bench.Signal.Signals[^1].CheckPhoto);
        var status = _bench.Snapshot();
        Assert.Equal((1, "…WXYZ", true, true), (status.Unsent, status.LastPassage!.Card, status.LastPassage.Accepted, status.LastPassage.Qr));

        _bench.Platform.Offline = false;
        Assert.True(await _bench.Sync.StepAsync(CancellationToken.None));
        var sent = Assert.Single(_bench.Platform.ReceivedPasses);
        Assert.Equal((42, true, "VALID", "L1", "S1"), (sent.GetProperty("passId").GetInt64(), sent.GetProperty("accepted").GetBoolean(), sent.GetProperty("reason").GetString(),
            sent.GetProperty("lineId").GetString(), sent.GetProperty("sectionId").GetString()));
        // Ni le nom, ni l'année de naissance, ni le code ne quittent le lecteur.
        Assert.DoesNotContain("Sami", sent.GetRawText(), StringComparison.Ordinal);
        Assert.Equal(0, _bench.Snapshot().Unsent);
    }

    [Fact]
    public async Task Edp02_TheSamePass_IsRefusedForTenMinutes_EvenAfterAPowerCut_AndOnAnotherSupport()
    {
        await _bench.InServiceAsync();
        var phone = Signed();
        Assert.True(_bench.Scan(Shown(phone)).Accepted);
        Assert.Equal((false, PassPassageReasons.AlreadyUsed), Answer(_bench.Scan(Shown(phone))));
        // Un autre voyageur passe tout de suite.
        Assert.True(_bench.Scan(Shown(Signed(passId: 43))).Accepted);

        _bench.Start();
        Assert.Equal(PassPassageReasons.AlreadyUsed, _bench.Scan(Signed(kind: PassKinds.Paper)).Reason);
        // L'heure remise en arrière n'ouvre pas la porte.
        _bench.Clock.Correct(TimeSpan.FromMinutes(-5));
        Assert.Equal(PassPassageReasons.AlreadyUsed, _bench.Scan(Shown(phone)).Reason);
        // Les refus ne prolongent pas l'attente.
        _bench.Clock.Correct(TimeSpan.FromMinutes(5));
        _bench.Clock.Advance(PassPassageRules.ReuseWindow);
        Assert.True(_bench.Scan(Shown(phone)).Accepted);
    }

    [Fact]
    public async Task Edp03_APhoneHeldInFrontOfTheReader_CountsOnce_EvenWhenItsCodeChanges()
    {
        await _bench.InServiceAsync();
        var phone = Signed();
        for (var refresh = 0; refresh < 3; refresh++)
        {
            _bench.Show(Shown(phone));
            _bench.Clock.Advance(PassInspection.RefreshEvery);
        }
        Assert.Single(_bench.Signal.Signals);
    }

    [Fact]
    public async Task Edp04_ScreenshotsForgeriesAndBlockedPasses_AreRed_AndAForgeryLeavesNoIdentity()
    {
        await _bench.InServiceAsync();
        var phone = Signed(credential: "abcdefghijklmnop");
        var screenshot = Shown(phone);
        _bench.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal((false, PassReasons.Stale), Answer(_bench.Scan(screenshot)));
        Assert.Equal(PassReasons.Forged, _bench.Scan(Shown(phone.Replace("|42|", "|77|", StringComparison.Ordinal))).Reason);
        Assert.Equal(PassReasons.Unreadable, _bench.Scan(new string('x', 5000)).Reason);

        _bench.Platform.BlockedPasses.Add("abcdefghijklmnop");
        _bench.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.True(await _bench.Sync.StepAsync(CancellationToken.None));
        Assert.Equal(PassReasons.Blocked, _bench.Scan(Shown(phone)).Reason);

        var forged = _bench.Platform.ReceivedPasses.Single(p => p.GetProperty("reason").GetString() == PassReasons.Forged);
        Assert.Equal((System.Text.Json.JsonValueKind.Null, System.Text.Json.JsonValueKind.Null), (forged.GetProperty("passId").ValueKind, forged.GetProperty("credentialCode").ValueKind));
    }

    [Fact]
    public async Task Edp05_APaperPass_AsksForALookAtThePhoto()
    {
        await _bench.InServiceAsync();
        var signal = _bench.Scan(Signed(kind: PassKinds.Paper));
        Assert.Equal((true, true), (signal.Accepted, signal.CheckPhoto));
        Assert.True(_bench.Snapshot().LastPassage!.CheckPhoto);
    }

    [Fact]
    public async Task Edp06_WithoutListsOrKeys_TheTerminalSaysItIsNotReady()
    {
        _bench.Platform.SignsPasses = false;
        _bench.Start();
        Assert.Equal((false, EdgeSignalReasons.TerminalNotReady), Answer(_bench.Scan(Shown(Signed()))));
        await _bench.InServiceAsync();
        Assert.Equal((false, EdgeSignalReasons.TerminalNotReady), Answer(_bench.Scan(Shown(Signed()))));
        Assert.Equal(0, _bench.Snapshot().Unsent);
    }

    [Fact]
    public async Task Edp07_WithoutAJournal_ThereIsNoGreenLight()
    {
        await _bench.InServiceAsync();
        _bench.Store.Dispose();
        Assert.Equal((false, EdgeSignalReasons.JournalUnavailable), Answer(_bench.Scan(Shown(Signed()))));
        Assert.Equal(TerminalState.Fault, _bench.Snapshot().State);
    }

    [Fact]
    public async Task Edp08_AnUnpluggedCodeReader_IsAFault_AndCardsStillPass()
    {
        await _bench.InServiceAsync();
        _bench.CodeReaderUnplugged = true;
        Assert.False(_bench.Codes.Step());
        Assert.Equal((TerminalState.Fault, Problem.CodeReaderDown), (_bench.Snapshot().State, _bench.Snapshot().Problem));
        Assert.True(_bench.Tap(_bench.Sold()).Accepted);
        _bench.CodeReaderUnplugged = false;
        Assert.True(_bench.Codes.Step());
        Assert.Equal(TerminalState.InService, _bench.Snapshot().State);
    }

    [Fact]
    public async Task Edp09_AClockThatDrifts_IsToldBeforeItRefusesGoodPhones()
    {
        await _bench.InServiceAsync();
        Assert.Null(_bench.Snapshot().Problem);
        _bench.Platform.ClockLead = TimeSpan.FromSeconds(30);
        _bench.Clock.Advance(TimeSpan.FromMinutes(2));
        Assert.True(await _bench.Sync.StepAsync(CancellationToken.None));
        Assert.Equal((TerminalState.InService, Problem.ClockGap), (_bench.Snapshot().State, _bench.Snapshot().Problem));
        _bench.Platform.ClockLead = TimeSpan.Zero;
        _bench.Clock.Advance(TimeSpan.FromMinutes(2));
        Assert.True(await _bench.Sync.StepAsync(CancellationToken.None));
        Assert.Null(_bench.Snapshot().Problem);
    }

    [Fact]
    public async Task Edp10_ARefusedEvent_LeavesTheQueue_AndAnUnknownAnswerKeepsIt()
    {
        await _bench.InServiceAsync();
        for (var pass = 1; pass <= 120; pass++)
            Assert.True(_bench.Scan(Shown(Signed(passId: pass))).Accepted);
        _bench.Platform.PassResult = "MAYBE";
        Assert.False(await _bench.Sync.StepAsync(CancellationToken.None));
        Assert.Equal(120, _bench.Store.Passes.UnsentCount);
        _bench.Platform.PassResult = "INVALID";
        _bench.Platform.ReceivedPasses.Clear();
        Assert.True(await _bench.Sync.StepAsync(CancellationToken.None));
        Assert.Equal((0, 120), (_bench.Store.Passes.UnsentCount, _bench.Platform.ReceivedPasses.Count));
        // Envoyé, l'événement compte toujours pour le second passage ; il est effacé plus tard.
        Assert.Equal(PassPassageReasons.AlreadyUsed, _bench.Scan(Shown(Signed(passId: 120))).Reason);
        _bench.Clock.Advance(TimeSpan.FromDays(31));
        Assert.True(await _bench.Sync.StepAsync(CancellationToken.None));
        Assert.Equal(0, _bench.Store.Passes.PurgeSent(_bench.Clock.GetUtcNow().AddDays(-30)));
    }
}
