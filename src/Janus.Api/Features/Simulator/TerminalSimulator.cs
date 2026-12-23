using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Security;
using Janus.CardSecurity;
using Janus.Domain.EdgeSync;
using Janus.Domain.Subscriptions;
using Janus.Edge.Hardware;
using Janus.Edge.Processing;
using Janus.Edge.Simulated;
using Janus.Edge.Upload;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.Simulator;

/// <summary>
/// Fabrique du client de plateforme de la borne hébergée : par défaut, la vraie route des lots en HTTP local, avec le jeton
/// de la borne. Les tests la remplacent par un client du serveur de test.
/// </summary>
/// <param name="create">Crée le client à partir du jeton.</param>
public sealed class TerminalSimulatorPlatformFactory(Func<string, IEdgePlatform> create)
{
    /// <summary>Crée le client de plateforme.</summary>
    public IEdgePlatform Create(string token) => create(token);
}

/// <summary>Issue d'un passage sur la borne hébergée.</summary>
/// <param name="Outcome">Décision, signal et preuve de la carte.</param>
/// <param name="Entry">Événement journalisé par la borne.</param>
/// <param name="Upload">Réponse de la plateforme pour cet événement ; null s'il attend le réseau.</param>
/// <param name="Unsent">Événements journalisés pas encore reçus par la plateforme.</param>
public sealed record TerminalTapResult(PassageOutcome Outcome, EdgeJournalEntry Entry, EdgeUploadResult? Upload, int Unsent);

/// <summary>
/// Borne de démonstration <c>TERMINAL-DEMO-01</c> hébergée par l'API (lot 7.3a, décision R8) : le logiciel de la borne de
/// <c>Janus.Edge.Core</c> (<see cref="PassageProcessor"/>), avec un SAM logiciel (clés de test publiques), un journal et un
/// historique des compteurs en mémoire. Elle lit et écrit les cartes virtuelles émises par le guichet de démonstration, puis
/// envoie chaque passage par la vraie route des lots, avec le jeton de la borne. Une seule borne : les passages sont sérialisés.
/// </summary>
/// <remarks>
/// <para><b>Listes appliquées.</b> Comme une vraie borne (ADR-012), elle demande les listes signées de sa société avant chaque
/// passage et vérifie leur signature, leur société, leur version et leur heure. Plateforme injoignable ou listes refusées : elle
/// garde les dernières acceptées, et la règle passe en mode dégradé au bout de 24 h.</para>
/// <para><b>État en mémoire.</b> Journal et historique des compteurs sont perdus au redémarrage de l'API. Au premier usage, la
/// suite de la borne reprend au dernier passage reçu par la plateforme. Un passage pas encore reçu (plateforme injoignable)
/// est renvoyé au passage suivant ; il est perdu si l'API redémarre entre-temps (même limite que la borne jusqu'au lot 6C).</para>
/// </remarks>
public sealed class DevelopmentTerminalSimulator : IDisposable
{
    /// <summary>Code de la borne hébergée.</summary>
    public const string TerminalCode = "TERMINAL-DEMO-01";

    /// <summary>Clé de configuration du jeton de la borne hébergée.</summary>
    public const string TokenKey = "TerminalAuth:DemoToken";

    /// <summary>Version du logiciel envoyée avec chaque lot.</summary>
    public const string SoftwareVersion = "7.3a-simulated";

    /// <summary>Nombre maximal de passages journalisés par la borne hébergée avant un redémarrage de l'API.</summary>
    public const int MaxPassages = 10_000;

    /// <summary>Taille maximale d'un lot envoyé (500 au plus côté plateforme).</summary>
    public const int MaxEventsPerBatch = 500;

    private static readonly TimeSpan AntiPassbackWindow = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan MaxListAge = TimeSpan.FromHours(24);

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

    private sealed class State
    {
        public State(string organizationCode, long lastSequence, IEdgePlatform platform, TimeProvider time)
        {
            OrganizationCode = organizationCode;
            Journal = new InMemoryEventJournal(lastSequence);
            Platform = platform;
            Processor = new PassageProcessor(Reader, new SoftwareSam(SimulationKeySet.Test), Journal, new InMemoryCardCounterHistory(), Signal, time, TerminalCode);
        }

        public string OrganizationCode { get; }
        public EquipmentLists? Lists { get; set; }
        public InMemoryEventJournal Journal { get; }
        public SimulatedCardReader Reader { get; } = new();
        public LastSignal Signal { get; } = new();
        public IEdgePlatform Platform { get; }
        public PassageProcessor Processor { get; }
        public List<EdgeBatchEventBody> Unsent { get; } = [];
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
    /// <exception cref="TerminalSimulatorUnavailableException">Jeton absent, borne non enrôlée ou journal plein.</exception>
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
            if (state.Journal.Entries.Count >= MaxPassages)
                throw new TerminalSimulatorUnavailableException($"The demo terminal holds at most {MaxPassages} passages; restart the API to empty it.");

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

            var entry = state.Journal.Entries[^1];
            if (entry.Status != EdgeJournalStatus.InProgress)
                state.Unsent.Add(EdgeBatchEvents.ToEvent(entry));
            var results = await UploadAsync(state, cancellationToken).ConfigureAwait(false);
            return new TerminalTapResult(outcome, entry, results.LastOrDefault(r => r.EventId == entry.EventId), state.Unsent.Count);
        }
        finally
        {
            _gate.Release();
        }
    }

    // Envoie les passages en attente, dans l'ordre du journal ; réseau coupé : ils restent pour le prochain passage.
    private static async Task<List<EdgeUploadResult>> UploadAsync(State state, CancellationToken cancellationToken)
    {
        var results = new List<EdgeUploadResult>();
        while (state.Unsent.Count > 0)
        {
            var batch = state.Unsent.Take(MaxEventsPerBatch).ToList();
            try
            {
                results.AddRange(await state.Platform.SendBatchAsync(Guid.NewGuid(), state.Lists?.Version ?? 0, batch, cancellationToken).ConfigureAwait(false));
            }
            catch (EdgePlatformUnavailableException)
            {
                break;
            }
            state.Unsent.RemoveRange(0, batch.Count);
        }
        return results;
    }

    private async Task<EdgeDecisionData> DecisionDataAsync(State state, CancellationToken cancellationToken)
    {
        try
        {
            var document = await state.Platform.GetListsAsync(cancellationToken).ConfigureAwait(false);
            state.Lists = SignedLists.Open(document, _listsPublicKey, state.OrganizationCode, state.Lists?.Version ?? 0, _timeProvider.GetUtcNow());
        }
        catch (Exception ex) when (state.Lists is not null && ex is (EdgePlatformUnavailableException or SignedListsException))
        {
            // Les dernières listes acceptées restent en service.
        }
        catch (Exception ex) when (ex is EdgePlatformUnavailableException or SignedListsException)
        {
            throw new TerminalSimulatorUnavailableException("The demo terminal has no signed lists yet: the platform must answer once before the first passage.", ex);
        }
        return new EdgeDecisionData(state.Lists!.ToSubscriptionLists(), new SubscriptionRuleSettings(AntiPassbackWindow, MaxListAge, state.Lists.ToServiceDayClock()));
    }

    // La suite de la borne reprend au dernier passage reçu par la plateforme.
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
        return new State(organizationCode, lastSequence, _platformFactory.Create(token.Trim()), _timeProvider);
    }

    /// <inheritdoc />
    public void Dispose() => _gate.Dispose();
}

/// <summary>La borne hébergée n'est pas utilisable (jeton absent, borne non enrôlée, journal plein).</summary>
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
        return services;
    }
}
