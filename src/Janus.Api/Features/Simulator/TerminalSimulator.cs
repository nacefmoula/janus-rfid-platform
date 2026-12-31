using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Security;
using Janus.CardSecurity;
using Janus.Domain.EdgeSync;
using Janus.Edge.Hardware;
using Janus.Edge.Processing;
using Janus.Edge.Simulated;
using Janus.Edge.Storage;
using Janus.Edge.Upload;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.Simulator;

/// <summary>
/// Fabrique du client de plateforme de la borne hébergée : par défaut, la vraie route des lots en HTTP local, avec le jeton
/// de la borne. Les tests la remplacent par un client du serveur de test.
/// </summary>
/// <param name="create">Crée le client à partir du jeton.</param>
public sealed class TerminalSimulatorPlatformFactory(Func<string, ITerminalPlatform> create)
{
    /// <summary>Crée le client de plateforme.</summary>
    public ITerminalPlatform Create(string token) => create(token);
}

/// <summary>Issue d'un passage sur la borne hébergée.</summary>
/// <param name="Outcome">Décision, signal et preuve de la carte.</param>
/// <param name="Upload">Réponse de la plateforme pour cet événement ; null s'il attend le réseau.</param>
/// <param name="Unsent">Événements journalisés pas encore reçus par la plateforme.</param>
public sealed record TerminalTapResult(PassageOutcome Outcome, EdgeUploadResult? Upload, int Unsent);

/// <summary>
/// Borne de démonstration <c>TERMINAL-DEMO-01</c> hébergée par l'API (lot 7.3a, décision R8) : le logiciel de la borne de
/// <c>Janus.Edge.Core</c> (<see cref="PassageProcessor"/>), avec un SAM logiciel (clés de test publiques) et la mémoire durable
/// de <c>Janus.Edge.Storage</c>. Elle lit et écrit les cartes virtuelles émises par le guichet de démonstration, puis
/// envoie chaque passage par la vraie route des lots, avec le jeton de la borne. Une seule borne : les passages sont sérialisés.
/// </summary>
/// <remarks>
/// <para><b>Listes appliquées.</b> Comme une vraie borne (ADR-012), elle demande les listes signées de sa société avant chaque
/// passage et vérifie leur signature, leur société, leur version et leur heure (<see cref="EdgeLists"/>). Plateforme injoignable
/// ou listes refusées : elle garde les dernières acceptées, et la règle passe en mode dégradé au bout de 24 h.</para>
/// <para><b>Mémoire (lot 6C).</b> Avec <see cref="JournalPathKey"/>, le journal, les compteurs des cartes et les listes sont dans un
/// fichier : ils survivent au redémarrage de l'API. Un passage pas encore reçu (plateforme injoignable) part avec le passage
/// suivant, même après un redémarrage. Sans ce réglage (tests, <c>dotnet run</c>), tout est en mémoire et se perd. Dans les deux
/// cas, la suite de la borne ne repart jamais avant le dernier passage reçu par la plateforme.</para>
/// </remarks>
public sealed class DevelopmentTerminalSimulator : IDisposable
{
    /// <summary>Code de la borne hébergée.</summary>
    public const string TerminalCode = "TERMINAL-DEMO-01";

    /// <summary>Clé de configuration du jeton de la borne hébergée.</summary>
    public const string TokenKey = "TerminalAuth:DemoToken";

    /// <summary>Clé de configuration du fichier de la borne hébergée ; absente, sa mémoire se perd au redémarrage.</summary>
    public const string JournalPathKey = "TerminalSimulator:JournalPath";

    /// <summary>Version du logiciel envoyée avec chaque lot.</summary>
    public const string SoftwareVersion = "6C-simulated";

    /// <summary>Nombre maximal de passages en attente de la plateforme.</summary>
    public const int MaxUnsent = 10_000;

    /// <summary>Durée pendant laquelle un passage reçu par la plateforme reste dans le fichier de la borne.</summary>
    public static readonly TimeSpan SentRetention = TimeSpan.FromDays(30);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IConfiguration _configuration;
    private readonly TerminalSimulatorPlatformFactory _platformFactory;
    private readonly DevelopmentCounterSimulator _counter;
    private readonly TimeProvider _timeProvider;
    private readonly string _listsPublicKey;
    private State? _state;

    /// <summary>Crée la borne ; rien n'est chargé avant le premier passage.</summary>
    public DevelopmentTerminalSimulator(
        IServiceScopeFactory scopeFactory,
        IConfiguration configuration,
        TerminalSimulatorPlatformFactory platformFactory,
        DevelopmentCounterSimulator counter,
        TimeProvider timeProvider,
        ListSigner signer)
    {
        ArgumentNullException.ThrowIfNull(signer);
        _scopeFactory = scopeFactory;
        _configuration = configuration;
        _platformFactory = platformFactory;
        _counter = counter;
        _timeProvider = timeProvider;
        // Une vraie borne reçoit cette clé avec son certificat, à la mise en service.
        _listsPublicKey = signer.PublicKey;
    }

    private sealed class State : IDisposable
    {
        private readonly SqliteEdgeStore? _store;

        public State(string organizationCode, long lastSequence, string? journalPath, ITerminalPlatform platform, string listsPublicKey, TimeProvider time)
        {
            _store = string.IsNullOrWhiteSpace(journalPath) ? null : SqliteEdgeStore.Open(journalPath, TerminalCode, lastSequence);
            Journal = _store is null ? new InMemoryEventJournal(lastSequence) : _store.Journal;
            // En mémoire, un passage reçu ne sert plus à rien : il est effacé au suivant.
            SentRetention = _store is null ? TimeSpan.Zero : DevelopmentTerminalSimulator.SentRetention;
            Lists = new EdgeLists(_store?.Lists ?? (IEquipmentListStore)new InMemoryEquipmentListStore(), listsPublicKey, organizationCode, time);
            Platform = platform;
            Uploader = new EdgeUploader(Journal, platform);
            Passes = _store is null ? new InMemoryPassJournal() : _store.Passes;
            PassUploader = new PassUploader(Passes, platform);
            PassProcessor = new PassProcessor(Passes, Signal, time);
            Processor = new PassageProcessor(Reader, new SoftwareSam(SimulationKeySet.Test), Journal,
                _store?.CounterHistory ?? (ICardCounterHistory)new InMemoryCardCounterHistory(), Signal, time, TerminalCode);
        }

        public EdgeLists Lists { get; }
        public IEventJournal Journal { get; }
        public TimeSpan SentRetention { get; }
        public SimulatedCardReader Reader { get; } = new();
        public LastSignal Signal { get; } = new();
        public IEdgePlatform Platform { get; }
        public EdgeUploader Uploader { get; }
        public PassageProcessor Processor { get; }
        public IPassJournal Passes { get; }
        public PassUploader PassUploader { get; }
        public PassProcessor PassProcessor { get; }

        public void Dispose() => _store?.Dispose();
    }

    // Seul le dernier signal compte pour la démonstration : rien ne s'accumule en mémoire.
    private sealed class LastSignal : IPassengerSignal
    {
        public PassengerSignal? Last { get; private set; }

        public void Show(PassengerSignal signal) => Last = signal;
    }

    /// <summary>
    /// Présente une carte virtuelle à la borne : décision, écriture de la carte si le passage est accepté, journal, puis envoi
    /// du passage (et de ceux en attente) par la vraie route des lots. Retourne null si la carte n'a pas été émise par le guichet
    /// de démonstration depuis le démarrage de l'API.
    /// </summary>
    /// <exception cref="TerminalSimulatorUnavailableException">Jeton absent, borne non enrôlée, trop de passages en attente ou mémoire illisible.</exception>
    /// <exception cref="CounterSimulatorUnavailableException">Guichet de démonstration indisponible.</exception>
    /// <exception cref="EdgePlatformException">La plateforme a refusé le lot entier.</exception>
    public async Task<TerminalTapResult?> TapAsync(string cardUid, BoardingRequest boarding, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cardUid);
        ArgumentNullException.ThrowIfNull(boarding);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _state ??= await StartAsync(cancellationToken).ConfigureAwait(false);
            var state = _state;
            if (state.Journal.UnsentCount >= MaxUnsent)
                throw new TerminalSimulatorUnavailableException($"The demo terminal already holds {MaxUnsent} passages the platform has not received.");

            var data = await DecisionDataAsync(state, cancellationToken).ConfigureAwait(false);
            // Ordre des verrous : borne, puis guichet (le guichet ne prend jamais celui de la borne).
            var outcome = await _counter.RunAsync(counter =>
            {
                if (counter.Card(cardUid) is not { } card)
                    return Task.FromResult<PassageOutcome?>(null);
                state.Reader.Present(card);
                try
                {
                    return Task.FromResult(state.Processor.Process(boarding, data));
                }
                finally
                {
                    state.Reader.RemoveCard();
                }
            }, cancellationToken).ConfigureAwait(false);
            if (outcome is null)
                return null;

            var results = await state.Uploader.SyncAsync(state.Lists.Current!.Version, cancellationToken).ConfigureAwait(false);
            state.Journal.PurgeSent(_timeProvider.GetUtcNow() - state.SentRetention);
            return new TerminalTapResult(outcome, results.LastOrDefault(r => r.Sequence == outcome.JournalSequence), state.Journal.UnsentCount);
        }
        catch (JournalUnavailableException ex)
        {
            throw new TerminalSimulatorUnavailableException(ex.Message, ex);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Montre un code QR à la borne : décision, journal, feu, puis envoi. Rend aussi si la plateforme a noté ce passage.</summary>
    /// <exception cref="TerminalSimulatorUnavailableException">Jeton absent, borne non enrôlée ou mémoire illisible.</exception>
    /// <exception cref="EdgePlatformException">La plateforme a refusé la demande.</exception>
    public async Task<(PassOutcome Outcome, bool Received, int Unsent)> ScanAsync(string code, BoardingRequest boarding, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _state ??= await StartAsync(cancellationToken).ConfigureAwait(false);
            var state = _state;
            if (state.Passes.UnsentCount >= MaxUnsent)
                throw new TerminalSimulatorUnavailableException($"The demo terminal already holds {MaxUnsent} passages the platform has not received.");
            await DecisionDataAsync(state, cancellationToken).ConfigureAwait(false);
            var outcome = state.PassProcessor.Process(code, boarding, state.Lists.Current);
            await state.PassUploader.RunAsync(cancellationToken).ConfigureAwait(false);
            // Un passage reçu sert encore : il refuse le même titre pendant dix minutes.
            state.Passes.PurgeSent(_timeProvider.GetUtcNow() - DevelopmentTerminalSimulator.SentRetention);
            var unsent = state.Passes.UnsentCount;
            return (outcome, unsent == 0, unsent);
        }
        catch (JournalUnavailableException ex)
        {
            throw new TerminalSimulatorUnavailableException(ex.Message, ex);
        }
        finally
        {
            _gate.Release();
        }
    }

    private static async Task<EdgeDecisionData> DecisionDataAsync(State state, CancellationToken cancellationToken)
    {
        try
        {
            state.Lists.Apply(await state.Platform.GetListsAsync(cancellationToken).ConfigureAwait(false));
        }
        catch (Exception ex) when (state.Lists.Current is not null && ex is (EdgePlatformUnavailableException or SignedListsException))
        {
            // Les dernières listes acceptées restent en service.
        }
        catch (Exception ex) when (ex is EdgePlatformUnavailableException or SignedListsException)
        {
            throw new TerminalSimulatorUnavailableException("The demo terminal has no signed lists yet: the platform must answer once before the first passage.", ex);
        }
        return EdgeDecisionData.From(state.Lists.Current!);
    }

    // La suite de la borne reprend là où elle s'est arrêtée, et jamais avant le dernier passage reçu par la plateforme.
    private async Task<State> StartAsync(CancellationToken cancellationToken)
    {
        var token = _configuration[TokenKey];
        if (string.IsNullOrWhiteSpace(token))
            throw new TerminalSimulatorUnavailableException($"'{TokenKey}' is not configured: the demo terminal is not enrolled.");
        await using var scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JanusDbContext>();
        var organizationCode = await db.Terminals.AsNoTracking()
            .Where(t => t.Code == TerminalCode)
            .Join(db.Organizations, t => t.OrganizationId, o => o.Id, (_, o) => o.Code)
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new TerminalSimulatorUnavailableException($"The demo terminal {TerminalCode} is not enrolled.");
        var lastSequence = await db.EdgePassages.AsNoTracking()
            .Where(p => p.TerminalId == TerminalCode)
            .MaxAsync(p => (long?)p.Sequence, cancellationToken).ConfigureAwait(false) ?? 0;
        var state = new State(organizationCode, lastSequence, _configuration[JournalPathKey], _platformFactory.Create(token.Trim()), _listsPublicKey, _timeProvider);
        try
        {
            state.Lists.Restore();
            return state;
        }
        catch
        {
            state.Dispose(); // sinon le fichier resterait verrouillé pour l'essai suivant
            throw;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _state?.Dispose();
        _gate.Dispose();
    }
}

/// <summary>La borne hébergée n'est pas utilisable (jeton absent, borne non enrôlée, mémoire illisible ou pleine).</summary>
public sealed class TerminalSimulatorUnavailableException : Exception
{
    /// <summary>Crée l'exception.</summary>
    public TerminalSimulatorUnavailableException() { }

    /// <summary>Crée l'exception.</summary>
    public TerminalSimulatorUnavailableException(string message) : base(message) { }

    /// <summary>Crée l'exception.</summary>
    public TerminalSimulatorUnavailableException(string message, Exception innerException) : base(message, innerException) { }
}

/// <summary>Enregistrement de la borne hébergée (lot 7.3a, R8).</summary>
public static class TerminalSimulatorServiceCollectionExtensions
{
    /// <summary>Ajoute la borne hébergée (créée au premier passage) et son client de plateforme en HTTP local.</summary>
    public static IServiceCollection AddJanusTerminalSimulator(this IServiceCollection services)
    {
        services.AddSingleton(sp => new TerminalSimulatorPlatformFactory(token =>
            new HttpEdgePlatform(new HttpClient { BaseAddress = CounterSimulatorServiceCollectionExtensions.LoopbackAddress(sp), Timeout = TimeSpan.FromSeconds(30) },
                token, DevelopmentTerminalSimulator.SoftwareVersion)));
        services.AddSingleton<DevelopmentTerminalSimulator>();
        services.AddSingleton<DemoPassHolder>();
        return services;
    }
}
