using Janus.Api.Features.EdgeSync;
using Janus.Api.Infrastructure.Persistence;
using Janus.CardSecurity;
using Janus.Domain.Sales;
using Janus.Domain.Subscriptions;
using Janus.Edge.Counter;
using Janus.Edge.Hardware;
using Janus.Edge.Simulated;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.Simulator;

/// <summary>Le simulateur n'est pas utilisable (jeton du guichet absent, guichet non enrôlé, catalogue introuvable).</summary>
public sealed class CounterSimulatorUnavailableException : Exception
{
    /// <summary>Crée l'exception.</summary>
    public CounterSimulatorUnavailableException() { }

    /// <summary>Crée l'exception.</summary>
    public CounterSimulatorUnavailableException(string message) : base(message) { }

    /// <summary>Crée l'exception.</summary>
    public CounterSimulatorUnavailableException(string message, Exception innerException) : base(message, innerException) { }
}

/// <summary>
/// Fabrique du client de plateforme du guichet hébergé : par défaut, la vraie route en HTTP local (G15, H16), avec le jeton
/// du guichet. Les tests la remplacent par un client du serveur de test.
/// </summary>
/// <param name="create">Crée le client à partir du jeton.</param>
public sealed class CounterSimulatorPlatformFactory(Func<string, ICounterPlatform> create)
{
    /// <summary>Crée le client de plateforme.</summary>
    public ICounterPlatform Create(string token) => create(token);
}

/// <summary>
/// Guichet de démonstration <c>COUNTER-DEMO-01</c> hébergé par l'API (lot 7.2b-2, décisions G15, H16 et H17) : le logiciel du
/// guichet de <c>Janus.Edge.Core</c>, avec un SAM logiciel (clés de test publiques), un journal en mémoire et des cartes
/// virtuelles en mémoire. Il vend par la vraie route, avec le jeton du guichet. Un seul guichet physique : les opérations
/// sont sérialisées.
/// </summary>
/// <remarks>
/// <para><b>État en mémoire (H17).</b> Les cartes virtuelles (au plus <see cref="MaxCards"/>) et le journal sont perdus au
/// redémarrage de l'API. Au premier usage, le journal reprend sa chaîne à la dernière vente reçue par la plateforme : une
/// vente hors ligne pas encore envoyée est perdue (même limite que K14 bis jusqu'au lot 6C).</para>
/// </remarks>
public sealed class DevelopmentCounterSimulator : IDisposable
{
    /// <summary>Nombre maximal de cartes virtuelles émises par le simulateur.</summary>
    public const int MaxCards = 500;

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IConfiguration _configuration;
    private readonly CounterSimulatorPlatformFactory _platformFactory;
    private readonly TimeProvider _timeProvider;
    private readonly ServiceDayClock _clock;
    private State? _state;

    /// <summary>Crée le simulateur ; rien n'est chargé avant le premier usage.</summary>
    public DevelopmentCounterSimulator(
        IServiceScopeFactory scopeFactory,
        IConfiguration configuration,
        CounterSimulatorPlatformFactory platformFactory,
        TimeProvider timeProvider,
        ServiceDayClock clock)
    {
        _scopeFactory = scopeFactory;
        _configuration = configuration;
        _platformFactory = platformFactory;
        _timeProvider = timeProvider;
        _clock = clock;
    }

    /// <summary>Opération aboutie du guichet, retenue sous l'identifiant de sa demande.</summary>
    /// <param name="Request">Demande normalisée : son type distingue les opérations, ses valeurs le contenu.</param>
    /// <param name="CardUid">Carte concernée (celle que le guichet a choisie pour une émission sans UID).</param>
    /// <param name="Outcome">Issue d'origine.</param>
    public sealed record CompletedOperation(object Request, string CardUid, CounterSaleOutcome Outcome);

    /// <summary>État du guichet hébergé (accès sous le verrou de <see cref="RunAsync{T}"/>).</summary>
    public sealed class State : IDisposable
    {
        internal State(SoftwareCounterSam sam, InMemoryCounterJournal journal, ICounterPlatform platform, TimeProvider time, ServiceDayClock clock)
        {
            Sam = sam;
            Journal = journal;
            Platform = new SwitchablePlatform(platform);
            Service = new CounterSaleService(Reader, sam, journal, Personalizer, time, clock, Infrastructure.Persistence.DemoTerminalEnrollment.DemoCounterCode);
            Uploader = new CounterUploader(journal, Platform);
            StartedAt = time.GetUtcNow();
        }

        /// <summary>
        /// Démarrage du guichet hébergé (premier usage après celui de l'API) : quand il change, les cartes virtuelles et les
        /// ventes non envoyées d'avant sont perdues (guichet guidé 1b-2).
        /// </summary>
        public DateTimeOffset StartedAt { get; }
        /// <summary>SAM du guichet.</summary>
        public SoftwareCounterSam Sam { get; }
        /// <summary>Journal signé.</summary>
        public InMemoryCounterJournal Journal { get; }
        /// <summary>Lecteur.</summary>
        public SimulatedCardReader Reader { get; } = new();
        /// <summary>Encodeur et cartes virtuelles émises.</summary>
        public SimulatedCardPersonalizer Personalizer { get; } = new(SimulationKeySet.Test);
        /// <summary>Plateforme, avec bascule réseau.</summary>
        public SwitchablePlatform Platform { get; }
        /// <summary>Logiciel du guichet.</summary>
        public CounterSaleService Service { get; }
        /// <summary>File d'envoi.</summary>
        public CounterUploader Uploader { get; }
        /// <summary>Dernier catalogue reçu.</summary>
        public CounterCatalog? Catalog { get; internal set; }

        /// <summary>
        /// Opérations abouties, par identifiant de demande : une demande renvoyée rend la vente déjà faite. Perdues au
        /// redémarrage avec les cartes virtuelles ; un refus n'est jamais retenu.
        /// </summary>
        public Dictionary<Guid, CompletedOperation> Completed { get; } = [];

        /// <summary>Catalogue du jour : celui de la plateforme, ou le dernier reçu hors réseau.</summary>
        public async Task<CounterCatalog> CatalogAsync(CancellationToken cancellationToken)
        {
            try
            {
                Catalog = await Platform.GetCatalogAsync(null, cancellationToken).ConfigureAwait(false);
            }
            catch (CounterPlatformUnavailableException) when (Catalog is not null)
            {
                // Hors réseau : le guichet vend avec le dernier catalogue reçu ; la plateforme relève un écart de prix.
            }
            catch (CounterPlatformUnavailableException ex)
            {
                throw new CounterSimulatorUnavailableException("No catalog has been received yet and the platform is unreachable.", ex);
            }
            return Catalog;
        }

        /// <summary>Carte virtuelle émise par le simulateur, ou null.</summary>
        public VirtualDesfireCard? Card(string uid) => Personalizer.Issued.TryGetValue(uid, out var card) ? card : null;

        /// <inheritdoc />
        public void Dispose() => Sam.Dispose();
    }

    /// <summary>Plateforme avec une coupure réseau simulée (H5 : bouton en ligne ou hors ligne).</summary>
    public sealed class SwitchablePlatform(ICounterPlatform inner) : ICounterPlatform
    {
        /// <summary>Guichet hors ligne.</summary>
        public bool Offline { get; set; }

        /// <inheritdoc />
        public Task<CounterCatalog> GetCatalogAsync(DateOnly? serviceDay, CancellationToken cancellationToken) =>
            Offline ? throw new CounterPlatformUnavailableException() : inner.GetCatalogAsync(serviceDay, cancellationToken);

        /// <inheritdoc />
        public Task<IReadOnlyList<CounterSaleResult>> SendSalesAsync(Guid batchId, IReadOnlyList<CounterJournalEntry> sales, CancellationToken cancellationToken) =>
            Offline ? throw new CounterPlatformUnavailableException() : inner.SendSalesAsync(batchId, sales, cancellationToken);

        /// <inheritdoc />
        public Task<CounterReplacementPlan?> GetReplacementPlanAsync(string cardUid, CancellationToken cancellationToken) =>
            Offline ? throw new CounterPlatformUnavailableException() : inner.GetReplacementPlanAsync(cardUid, cancellationToken);

        /// <inheritdoc />
        public Task<CounterCardStatus?> GetCardStatusAsync(string cardUid, CancellationToken cancellationToken) =>
            Offline ? throw new CounterPlatformUnavailableException() : inner.GetCardStatusAsync(cardUid, cancellationToken);
    }

    /// <summary>Exécute une opération du guichet, sous son verrou.</summary>
    /// <exception cref="CounterSimulatorUnavailableException">Jeton absent ou guichet non enrôlé.</exception>
    public async Task<T> RunAsync<T>(Func<State, Task<T>> operation, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _state ??= await StartAsync(cancellationToken).ConfigureAwait(false);
            return await operation(_state).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    // H17 : le journal reprend sa chaîne à la dernière vente reçue par la plateforme.
    private async Task<State> StartAsync(CancellationToken cancellationToken)
    {
        var token = _configuration[DemoTerminalEnrollment.DemoCounterTokenKey];
        if (string.IsNullOrWhiteSpace(token))
            throw new CounterSimulatorUnavailableException($"'{DemoTerminalEnrollment.DemoCounterTokenKey}' is not configured: the demo counter is not enrolled.");
        await using var scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JanusDbContext>();
        var counterId = await db.Terminals.AsNoTracking()
            .Where(t => t.Code == DemoTerminalEnrollment.DemoCounterCode)
            .Select(t => (int?)t.Id)
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (counterId is null)
            throw new CounterSimulatorUnavailableException($"The demo counter {DemoTerminalEnrollment.DemoCounterCode} is not enrolled.");
        var last = await db.Sales.AsNoTracking()
            .Where(s => s.CounterId == counterId)
            .OrderByDescending(s => s.SaleNumber)
            .Select(s => new { s.SaleNumber, s.LineHash })
            .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        var origin = last is null ? CounterChainPosition.Genesis : new CounterChainPosition(last.SaleNumber, last.LineHash);
        var sam = new SoftwareCounterSam(SimulationKeySet.Test, SaleJournalKeys.CreateDemoCounterKey()); // le SAM possède la clé
        try
        {
            return new State(sam, new InMemoryCounterJournal(origin), _platformFactory.Create(token.Trim()), _timeProvider, _clock);
        }
        catch
        {
            sam.Dispose();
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

/// <summary>Enregistrement du guichet hébergé (lot 7.2b-2, H16 à H18).</summary>
public static class CounterSimulatorServiceCollectionExtensions
{
    /// <summary>
    /// Le simulateur est-il monté ? Seulement en Development avec <c>CardSecurity:Mode=Simulation</c> (clés de test
    /// publiques) ; sinon ses routes n'existent pas (404).
    /// </summary>
    public static bool IsEnabled(IHostEnvironment environment, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(environment);
        return environment.IsDevelopment() && CardSecurityModes.Read(configuration, environment) == CardSecurityModes.Simulation;
    }

    /// <summary>Ajoute le simulateur (créé au premier usage) et son client de plateforme en HTTP local.</summary>
    public static IServiceCollection AddJanusCounterSimulator(this IServiceCollection services)
    {
        services.AddSingleton(sp => new CounterSimulatorPlatformFactory(token =>
            new HttpCounterPlatform(new HttpClient { BaseAddress = LoopbackAddress(sp), Timeout = TimeSpan.FromSeconds(30) }, token, DevelopmentTerminalSimulator.SoftwareVersion)));
        services.AddSingleton<DevelopmentCounterSimulator>();
        return services;
    }

    /// <summary>Première adresse d'écoute de l'API (ASPNETCORE_URLS=http://+:8080 dans l'image), jointe sur la boucle locale.</summary>
    internal static Uri LoopbackAddress(IServiceProvider services)
    {
        var addresses = services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses ?? [];
        var address = addresses.FirstOrDefault(a => a.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) ?? addresses.FirstOrDefault()
            ?? throw new CounterSimulatorUnavailableException("The API listening address is unknown.");
        var uri = new Uri(address.Replace("://+", "://localhost", StringComparison.Ordinal).Replace("://*", "://localhost", StringComparison.Ordinal)
            .Replace("://0.0.0.0", "://localhost", StringComparison.Ordinal).Replace("://[::]", "://localhost", StringComparison.Ordinal));
        return new UriBuilder(uri.Scheme, uri.Host, uri.Port).Uri;
    }
}
