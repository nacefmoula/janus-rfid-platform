using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Janus.CardSecurity;
using Janus.Domain.EdgeSync;
using Janus.Domain.Passes;
using Janus.Edge.Hardware;
using Janus.Edge.Identity;
using Janus.Edge.Processing;
using Janus.Edge.Simulated;
using Janus.Edge.Storage;
using Janus.Edge.Terminal;
using Janus.Edge.Terminal.Hardware;
using Janus.Edge.Terminal.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using static Janus.Edge.Tests.StubHandler;

namespace Janus.Edge.Tests.Terminal;

/// <summary>Horloge réglable : le temps passe avec <see cref="Advance"/>, l'heure seule saute avec <see cref="Correct"/>.</summary>
internal sealed class SteppedClock(DateTimeOffset now) : TimeProvider
{
    private DateTimeOffset _now = now;
    private TimeSpan _elapsed;

    public override DateTimeOffset GetUtcNow() => _now;
    public override long GetTimestamp() => _elapsed.Ticks;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public void Advance(TimeSpan by) => (_now, _elapsed) = (_now + by, _elapsed + by);

    /// <summary>Corrige l'heure sans que le temps ait passé, comme le GPS ou un serveur de temps.</summary>
    public void Correct(TimeSpan by) => _now += by;
}

/// <summary>Plateforme jouée en HTTP : identifiants, listes signées et réception des passages, avec ses pannes.</summary>
internal sealed class StubPlatform : IDisposable
{
    public const string EnrollmentKey = "enrollment-key";
    private readonly ECDsa _authorityKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private ECDsa _listsKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly TimeProvider _time;
    private int _tokens;

    public StubPlatform(TimeProvider time) => _time = time;

    public Dictionary<string, VirtualCardFile> Cards { get; } = [];
    public List<string> Opposed { get; } = [];
    /// <summary>Clé qui signe les titres numériques.</summary>
    public ECDsa PassKey { get; } = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    /// <summary>Faux : la plateforme ne signe pas de titres.</summary>
    public bool SignsPasses { get; set; } = true;
    public List<string> BlockedPasses { get; } = [];
    public List<JsonElement> ReceivedPasses { get; } = [];
    /// <summary>Résultat donné à chaque titre reçu.</summary>
    public string PassResult { get; set; } = "RECORDED";
    /// <summary>Avance de l'heure écrite dans les listes sur celle de la borne.</summary>
    public TimeSpan ClockLead { get; set; }
    public List<JsonElement> Received { get; } = [];
    public List<string> Requests { get; } = [];
    public string Token { get; private set; } = EnrollmentKey;
    public bool Offline { get; set; }
    public bool RefuseCredentials { get; set; }
    public string? ForgedLists { get; set; }
    /// <summary>Statut renvoyé à la place des listes.</summary>
    public HttpStatusCode? ListsStatus { get; set; }
    /// <summary>Propriétaire de la clé d'enrôlement.</summary>
    public string KeyOwner { get; set; } = TerminalBench.Code;
    /// <summary>Corps renvoyé avec un 200 à la place de la réponse aux lots.</summary>
    public string? OddBatchAnswer { get; set; }
    /// <summary>Dernier passage que la plateforme dit avoir reçu de cette borne.</summary>
    public long LastSequence { get; set; }

    /// <summary>La plateforme signe désormais ses listes avec une autre clé.</summary>
    public void ChangeListsKey() => _listsKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);

    /// <summary>« Donner une nouvelle clé » : les identifiants d'avant ne valent plus rien.</summary>
    public string GiveNewKey() => Token = $"new-key-{++_tokens}";

    public HttpMessageHandler Handler() => new StubHandler((request, body) =>
    {
        var path = request.RequestUri!.AbsolutePath;
        Requests.Add(path);
        if (Offline)
            throw new HttpRequestException("no network");
        if (request.Headers.Authorization?.Parameter != Token)
            return Json(HttpStatusCode.Unauthorized, """{"error":"superseded_token"}""");
        return path switch
        {
            "/api/equipment/me/credentials" => RefuseCredentials ? Json(HttpStatusCode.Conflict, """{"error":"terminal_already_revoked"}""") : Credentials(body!),
            "/api/terminals/me/lists" when ListsStatus is { } status => Json(status, "{}"),
            "/api/terminals/me/lists" => Text(HttpStatusCode.OK, ForgedLists ?? Lists()),
            "/api/terminals/me/validation-batches" when OddBatchAnswer is { } odd => Text(HttpStatusCode.OK, odd),
            "/api/terminals/me/validation-batches" => Batch(body!),
            "/api/terminals/me/pass-passages" => Passes(body!),
            "/api/terminals/me/simulated-card" => Cards.TryGetValue(JsonDocument.Parse(body!).RootElement.GetProperty("cardUid").GetString()!, out var card)
                ? Json(HttpStatusCode.OK, JsonSerializer.Serialize(card, JsonSerializerOptions.Web))
                : Json(HttpStatusCode.NotFound, """{"error":"card_not_found"}"""),
            _ => Json(HttpStatusCode.NotFound, "{}"),
        };
    });

    public string Lists(string organization = "DEMO") => SignedLists.Sign(
        new EquipmentLists(organization, _time.GetUtcNow().ToUnixTimeSeconds(), (_time.GetUtcNow() + ClockLead).ToUnixTimeSeconds(), Opposed, [], [], "Africa/Tunis", 180)
        {
            PassKeys = SignsPasses ? [PassKeys.ExportPoint(PassKey)] : [], BlockedPasses = [.. BlockedPasses]
        }, _listsKey);

    public void Dispose()
    {
        _authorityKey.Dispose();
        PassKey.Dispose();
        _listsKey.Dispose();
    }

    private HttpResponseMessage Credentials(string body)
    {
        var pem = JsonDocument.Parse(body).RootElement.GetProperty("certificateRequest").GetString()!;
        var asked = CertificateRequest.LoadSigningRequestPem(pem, HashAlgorithmName.SHA256, signerSignaturePadding: null);
        var now = _time.GetUtcNow();
        using var certificate = new CertificateRequest($"CN={KeyOwner}, O=DEMO", ECDsaOf(asked), HashAlgorithmName.SHA256)
            .Create(new X500DistinguishedName("CN=Test authority"), X509SignatureGenerator.CreateForECDsa(_authorityKey), now.AddMinutes(-5), now.AddDays(90), [1, 2, 3, 4]);
        Token = $"token-{++_tokens}";
        return Json(HttpStatusCode.OK, JsonSerializer.Serialize(new
        {
            token = Token, tokenExpiresAt = now.AddDays(90), certificate = certificate.ExportCertificatePem(),
            listsPublicKey = Convert.ToBase64String(_listsKey.ExportSubjectPublicKeyInfo()), lastSequence = LastSequence
        }));
    }

    private HttpResponseMessage Passes(string body)
    {
        var events = JsonDocument.Parse(body).RootElement.GetProperty("events").EnumerateArray().Select(e => e.Clone()).ToList();
        ReceivedPasses.AddRange(events);
        return Json(HttpStatusCode.OK, JsonSerializer.Serialize(new { results = events.Select(e => new { eventId = e.GetProperty("eventId").GetGuid(), result = PassResult }) }));
    }

    private static ECDsa ECDsaOf(CertificateRequest request) => request.PublicKey.GetECDsaPublicKey()!;

    private HttpResponseMessage Batch(string body)
    {
        var events = JsonDocument.Parse(body).RootElement.GetProperty("events").EnumerateArray().Select(e => e.Clone()).ToList();
        Received.AddRange(events);
        var results = events.Select(e => new { eventId = e.GetProperty("eventId").GetGuid(), sequence = e.GetProperty("sequence").GetInt64(), result = "RECORDED" });
        return Json(HttpStatusCode.OK, JsonSerializer.Serialize(new { results }));
    }
}

/// <summary>Le vrai programme de la borne, avec une horloge réglable et une plateforme jouée ; ses services avancent pas à pas.</summary>
internal sealed class TerminalBench : IDisposable
{
    public const string Code = "BUS-DEMO-01";
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("janus-terminal-");
    private readonly Action<IServiceCollection>? _services;
    private IHost? _host;

    public TerminalBench(Action<IServiceCollection>? services = null)
    {
        _services = services;
        Platform = new StubPlatform(Clock);
    }

    public SteppedClock Clock { get; } = new(EdgeTestRig.T0);
    public StubPlatform Platform { get; }
    public string Folder => _root.FullName;
    public IServiceProvider Services => _host!.Services;
    public TerminalFiles Files => Services.GetRequiredService<TerminalFiles>();
    public PlatformConnection Connection => Services.GetRequiredService<PlatformConnection>();
    public FileVehicle Vehicle => Services.GetRequiredService<FileVehicle>();
    public SqliteEdgeStore Store => Services.GetRequiredService<SqliteEdgeStore>();
    public IEventJournal Journal => Store.Journal;
    public PassageService Passages => Services.GetServices<IHostedService>().OfType<PassageService>().Single();
    public PassService Codes => Services.GetServices<IHostedService>().OfType<PassService>().Single();
    public SyncService Sync => Services.GetServices<IHostedService>().OfType<SyncService>().Single();
    public StatusService Status => Services.GetServices<IHostedService>().OfType<StatusService>().Single();
    public RecordingPassengerSignal Signal { get; } = new();
    /// <summary>La prochaine carte est posée, mais ne donne pas son numéro.</summary>
    public bool NextCardIsUnreadable { get; set; }

    /// <summary>Le lecteur de codes est débranché.</summary>
    public bool CodeReaderUnplugged { get; set; }

    /// <summary>Allume la borne ; une borne déjà allumée est redémarrée sur le même disque.</summary>
    public TerminalBench Start(params string[] settings)
    {
        _host?.Dispose();
        _host = Build(_root.FullName, builder =>
        {
            builder.Services.Replace(ServiceDescriptor.Singleton<TimeProvider>(Clock));
            builder.Services.AddSingleton<Func<EquipmentIdentity?, HttpMessageHandler>>(_ => Platform.Handler());
            builder.Services.Replace(ServiceDescriptor.Singleton<ITerminalHardware>(sp =>
                new HardwareSpy(ActivatorUtilities.CreateInstance<SimulatedHardware>(sp), this)));
            _services?.Invoke(builder.Services);
        }, settings);
        TerminalHost.Resume(_host.Services);
        return this;
    }

    /// <summary>Allume, enrôle et reçoit les premières listes.</summary>
    public async Task<TerminalBench> InServiceAsync(params string[] settings)
    {
        Start(settings);
        await Connection.EnrollAsync(StubPlatform.EnrollmentKey, CancellationToken.None);
        Assert.True(await Sync.StepAsync(CancellationToken.None));
        return this;
    }

    public static IHost Build(string folder, Action<HostApplicationBuilder>? configure = null, params string[] settings) => TerminalHost.Build(
        [
            "--environment=Development", $"--Terminal:Code={Code}", "--Terminal:Organization=DEMO", "--Terminal:Platform=https://janus.example:8444",
            $"--Terminal:DataDirectory={folder}", $"--Terminal:BoardingFile={Path.Combine(folder, "vehicle.json")}",
            "--Terminal:Hardware=Simulated", "--Terminal:Line=L1", "--Terminal:Section=S1", .. settings
        ],
        builder =>
        {
            builder.Logging.ClearProviders();
            configure?.Invoke(builder);
        });

    /// <summary>Carte vendue par le guichet, connue de la plateforme.</summary>
    public string Sold(string uid = EdgeTestRig.Uid)
    {
        Platform.Cards[uid] = EdgeTestRig.IssueCard(uid: uid).ToFile();
        return uid;
    }

    /// <summary>Pose une carte, laisse la borne la voir, puis la retire.</summary>
    public PassengerSignal Tap(string uid)
    {
        var before = Signal.Signals.Count;
        Put(uid);
        Assert.True(Passages.Step());
        Lift();
        Assert.Equal(before + 1, Signal.Signals.Count);
        return Signal.Signals[^1];
    }

    /// <summary>Montre un code, laisse la borne le voir, puis le retire.</summary>
    public PassengerSignal Scan(string code)
    {
        var before = Signal.Signals.Count;
        Show(code);
        File.Delete(Files.Code);
        Clock.Advance(PassService.RemovalDelay);
        Assert.True(Codes.Step());
        Assert.Equal(before + 1, Signal.Signals.Count);
        return Signal.Signals[^1];
    }

    public void Show(string code)
    {
        File.WriteAllText(Files.Code, code);
        File.SetLastWriteTimeUtc(Files.Code, Clock.GetUtcNow().UtcDateTime);
        Assert.True(Codes.Step());
    }

    public void Put(string uid)
    {
        File.WriteAllText(Files.Field, uid);
        File.SetLastWriteTimeUtc(Files.Field, Clock.GetUtcNow().UtcDateTime);
    }

    /// <summary>Retire la carte assez longtemps pour que la borne le voie.</summary>
    public void Lift()
    {
        File.Delete(Files.Field);
        Clock.Advance(PassageService.RemovalDelay);
        Assert.True(Passages.Step());
    }

    public TerminalSnapshot Snapshot()
    {
        Status.Step();
        return TerminalSnapshot.Read(Files.Status)!;
    }

    public void Dispose()
    {
        _host?.Dispose();
        Platform.Dispose();
        _root.Delete(recursive: true);
    }

    private sealed class HardwareSpy(ITerminalHardware inner, TerminalBench bench) : ITerminalHardware, ICardReader, ICodeReader
    {
        public string Description => inner.Description;
        public ICardReader Reader => this;
        public ICodeReader CodeReader => this;
        public string? ReadCode() => bench.CodeReaderUnplugged ? throw new CodeReaderUnavailableException() : inner.CodeReader.ReadCode();
        public ISecureModule SecureModule => inner.SecureModule;
        public IPassengerSignal Signal => bench.Signal;
        public void Dispose() => inner.Dispose();

        public ICardSession? DetectCard()
        {
            if (!bench.NextCardIsUnreadable)
                return inner.Reader.DetectCard();
            bench.NextCardIsUnreadable = false;
            throw new CardUnreadableException();
        }
    }
}
