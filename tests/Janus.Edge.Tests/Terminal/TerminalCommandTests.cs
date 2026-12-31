using System.Net;
using System.Security.Authentication;
using System.Text.Json;
using Janus.Domain.Subscriptions;
using Janus.Edge.Identity;
using Janus.Edge.Terminal;
using Janus.Edge.Terminal.Commands;
using Microsoft.Extensions.DependencyInjection;

namespace Janus.Edge.Tests.Terminal;

/// <summary>Ces essais remplacent la console et les variables du programme : rien d'autre ne tourne en même temps.</summary>
[CollectionDefinition(nameof(TerminalCommandTests), DisableParallelization = true)]
public sealed class TerminalCommandGroup;

/// <summary>Commandes tapées par la personne qui met la borne en service : ce qu'elles disent, et leur code de sortie.</summary>
[Collection(nameof(TerminalCommandTests))]
public sealed class TerminalCommandTests : IDisposable
{
    private readonly TerminalBench _bench = new();
    private readonly (TextWriter Out, TextWriter Error, TextReader In) _console = (Console.Out, Console.Error, Console.In);
    private readonly StringWriter _said = new();

    public TerminalCommandTests()
    {
        Console.SetOut(_said);
        Console.SetError(_said);
        Environment.SetEnvironmentVariable("DOTNET_ENVIRONMENT", "Development");
        Configure();
    }

    public void Dispose()
    {
        Console.SetOut(_console.Out);
        Console.SetError(_console.Error);
        Console.SetIn(_console.In);
        Environment.SetEnvironmentVariable("DOTNET_ENVIRONMENT", null);
        Environment.SetEnvironmentVariable("JANUS_TERMINAL_SETTINGS", null);
        _said.Dispose();
        _bench.Dispose();
    }

    private void Configure(string hardware = "Simulated", string line = "L1")
    {
        var file = Path.Combine(_bench.Folder, "borne.json");
        File.WriteAllText(file, JsonSerializer.Serialize(new
        {
            Terminal = new { TerminalBench.Code, Organization = "DEMO", Platform = "https://127.0.0.1:1", DataDirectory = _bench.Folder, Hardware = hardware, Line = line, Section = "S1" }
        }));
        Environment.SetEnvironmentVariable("JANUS_TERMINAL_SETTINGS", file);
    }

    private async Task AnswersAsync(int exitCode, string said, params string[] command)
    {
        _said.GetStringBuilder().Clear();
        Assert.Equal(exitCode, await TerminalProgram.Main(command));
        Assert.Contains(said, _said.ToString(), StringComparison.Ordinal);
    }

    // La plateforme jouée remplace le réseau ; tout le reste est la vraie commande.
    private async Task EnrollsAsync(int exitCode, string said, string key, bool replace = false, HttpMessageHandler? network = null)
    {
        _said.GetStringBuilder().Clear();
        Console.SetIn(new StringReader(key));
        Assert.Equal(exitCode, await EnrollCommand.RunAsync(replace, builder =>
            builder.Services.AddSingleton<Func<EquipmentIdentity?, HttpMessageHandler>>(_ => network ?? _bench.Platform.Handler())));
        Assert.Contains(said, _said.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACommandWrittenWrong_ShowsTheHelp()
    {
        await AnswersAsync(0, "Codes de sortie", "help");
        await AnswersAsync(2, "Codes de sortie", "enrol");
        await AnswersAsync(2, "Codes de sortie", "enroll", "--force");
    }

    [Fact]
    public async Task SettingsToCorrect_HaveTheirOwnCode()
    {
        Configure(line: "");
        await AnswersAsync(78, "Terminal:Line", "status");
        Environment.SetEnvironmentVariable("JANUS_TERMINAL_SETTINGS", "/nowhere/borne.json");
        await AnswersAsync(78, "/nowhere/borne.json", "status");
    }

    [Fact]
    public async Task Enrolling_SaysWhatHappened_EveryTime()
    {
        await EnrollsAsync(1, "Aucune clé reçue", "");
        await EnrollsAsync(1, "Clé refusée", "not-the-key\n");
        _bench.Platform.Offline = true;
        await EnrollsAsync(1, "ne répond pas", StubPlatform.EnrollmentKey);
        _bench.Platform.Offline = false;
        await EnrollsAsync(1, "Terminal:ServerAuthority", StubPlatform.EnrollmentKey, network: new UntrustedServer());
        await EnrollsAsync(1, "ne répond pas", StubPlatform.EnrollmentKey, network: new BusyServer());
        _bench.Platform.RefuseCredentials = true;
        await EnrollsAsync(1, "Borne révoquée", StubPlatform.EnrollmentKey);
        _bench.Platform.RefuseCredentials = false;
        _bench.Platform.KeyOwner = "BUS-DEMO-02";
        await EnrollsAsync(1, "Cette clé est celle de BUS-DEMO-02", StubPlatform.EnrollmentKey);

        _bench.Platform.KeyOwner = TerminalBench.Code;
        await EnrollsAsync(0, "a son identité", _bench.Platform.GiveNewKey() + "\n");
        Assert.DoesNotContain(_bench.Platform.Token, _said.ToString(), StringComparison.Ordinal);

        await EnrollsAsync(1, "enroll --replace", _bench.Platform.GiveNewKey());
        await EnrollsAsync(0, "a son identité", _bench.Platform.Token, replace: true);
    }

    private sealed class UntrustedServer : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new HttpRequestException("The SSL connection could not be established.", new AuthenticationException("The remote certificate is invalid."));
    }

    private sealed class BusyServer : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
    }

    [Fact]
    public async Task ATappedCard_GetsTheAnswerOfTheRunningTerminal()
    {
        await AnswersAsync(2, "Ce numéro ne convient pas", "tap", "04A1");
        Configure(hardware: "SimulatedCards");
        await AnswersAsync(2, "a un vrai lecteur", "tap", EdgeTestRig.Uid);
        Configure();

        await _bench.InServiceAsync();
        var uid = _bench.Sold();
        using var stop = new CancellationTokenSource();
        var running = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                _bench.Clock.Advance(TimeSpan.FromMilliseconds(50));
                _bench.Passages.Step();
                _bench.Codes.Step();
                _bench.Status.Step();
                await Task.Delay(20);
            }
        });
        // Écrit comme sur la carte, avec des espaces.
        await AnswersAsync(0, "VERT  Abonnement valable", "tap", uid[..4], uid[4..]);
        await AnswersAsync(3, SubscriptionValidationReasons.AlreadyValidated, "tap", uid);
        Console.SetIn(new StringReader("bonjour"));
        await AnswersAsync(3, "ROUGE Ce n'est pas un titre", "scan");
        Console.SetIn(new StringReader(""));
        await AnswersAsync(2, "Aucun code reçu", "scan");
        await stop.CancelAsync();
        await running;
        await AnswersAsync(1, "n'a pas répondu", "tap", uid);
    }

    [PcScFact]
    public async Task ACardOnTheReader_IsDescribed()
    {
        using (await VirtualContactlessCard.PlaceAsync("08112233"))
        {
            await AnswersAsync(0, "Numéro : 08112233", "card");
            Assert.Contains("autre carte sans contact", _said.ToString(), StringComparison.Ordinal);
            Assert.Contains("change à chaque lecture", _said.ToString(), StringComparison.Ordinal);
        }
        await AnswersAsync(1, "Aucun lecteur ne s'appelle « INTROUVABLE »", "card", "INTROUVABLE");
    }
}
