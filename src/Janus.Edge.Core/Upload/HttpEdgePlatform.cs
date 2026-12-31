using System.Net.Http.Json;

namespace Janus.Edge.Upload;

/// <summary>Réponse de la plateforme pour un événement d'un lot.</summary>
/// <param name="EventId">Événement.</param>
/// <param name="Sequence">Séquence déclarée.</param>
/// <param name="Result">RECORDED, DUPLICATE, CONFLICT, ANOMALY ou INVALID.</param>
/// <param name="Anomalies">Anomalies relevées.</param>
/// <param name="Reason">Raison d'un INVALID ou d'un CONFLICT.</param>
public sealed record EdgeUploadResult(Guid EventId, long Sequence, string Result, IReadOnlyList<string> Anomalies, string? Reason);

/// <summary>Plateforme vue par la borne : la réception des lots de passages et les listes signées (ADR-012), rien d'autre.</summary>
public interface IEdgePlatform
{
    /// <summary>Envoie un lot d'événements terminés, dans l'ordre du journal.</summary>
    /// <exception cref="EdgePlatformUnavailableException">Réseau ou plateforme indisponible : rien n'est acquis.</exception>
    /// <exception cref="EdgePlatformException">La plateforme a refusé le lot entier.</exception>
    Task<IReadOnlyList<EdgeUploadResult>> SendBatchAsync(Guid batchId, long listVersion, IReadOnlyList<EdgeBatchEventBody> events, CancellationToken cancellationToken);

    /// <summary>Demande les listes signées du moment. Le document n'est pas encore vérifié : c'est le rôle de <c>SignedLists.Open</c>.</summary>
    /// <exception cref="EdgePlatformUnavailableException">Réseau ou plateforme indisponible : la borne garde les listes qu'elle a.</exception>
    /// <exception cref="EdgePlatformException">La plateforme a refusé la demande.</exception>
    Task<string> GetListsAsync(CancellationToken cancellationToken);
}

/// <summary>Réseau ou plateforme indisponible : la borne garde ses événements et les renverra.</summary>
public sealed class EdgePlatformUnavailableException : Exception
{
    /// <summary>Crée l'exception.</summary>
    public EdgePlatformUnavailableException() : base("The platform is unreachable.") { }
    /// <summary>Crée l'exception avec un message.</summary>
    public EdgePlatformUnavailableException(string message) : base(message) { }
    /// <summary>Crée l'exception avec un message et une cause.</summary>
    public EdgePlatformUnavailableException(string message, Exception innerException) : base(message, innerException) { }
}

/// <summary>La plateforme a refusé la demande (jeton révoqué, lot mal formé…).</summary>
public sealed class EdgePlatformException : Exception
{
    /// <summary>Crée l'exception.</summary>
    public EdgePlatformException() { }
    /// <summary>Crée l'exception avec un message.</summary>
    public EdgePlatformException(string message) : base(message) { }
    /// <summary>Crée l'exception avec un message et une cause.</summary>
    public EdgePlatformException(string message, Exception innerException) : base(message, innerException) { }
    /// <summary>Crée l'exception avec le statut HTTP et le code d'erreur renvoyés.</summary>
    public EdgePlatformException(int statusCode, string? error) : base($"The platform refused the request ({statusCode}, {error ?? "no error code"}).")
    {
        StatusCode = statusCode;
        Error = error;
    }

    /// <summary>Statut HTTP.</summary>
    public int StatusCode { get; }
    /// <summary>Code d'erreur renvoyé, s'il y en a un.</summary>
    public string? Error { get; }
}

/// <summary>
/// Plateforme jointe par HTTP avec le jeton de la borne : <c>POST /api/terminals/me/validation-batches</c>,
/// <c>POST /api/terminals/me/pass-passages</c> et <c>GET /api/terminals/me/lists</c>, les routes réelles.
/// Le code de la borne vient du jeton, jamais du corps ; un UID de carte n'est jamais placé dans une URL.
/// </summary>
public sealed class HttpEdgePlatform : IEdgePlatform, IPassPlatform
{
    private const string BatchPath = "/api/terminals/me/validation-batches";
    private const string PassesPath = "/api/terminals/me/pass-passages";
    private const string ListsPath = "/api/terminals/me/lists";

    private readonly HttpClient _http;
    private readonly string _token;
    private readonly string _softwareVersion;

    /// <summary>Crée le client ; l'adresse de base de <paramref name="http"/> est celle de la plateforme.</summary>
    /// <param name="http">Client HTTP (non possédé).</param>
    /// <param name="token">Jeton de la borne enrôlée.</param>
    /// <param name="softwareVersion">Version du logiciel de la borne, envoyée pour information.</param>
    public HttpEdgePlatform(HttpClient http, string token, string softwareVersion)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        ArgumentException.ThrowIfNullOrWhiteSpace(softwareVersion);
        _token = token;
        _softwareVersion = softwareVersion;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<EdgeUploadResult>> SendBatchAsync(Guid batchId, long listVersion, IReadOnlyList<EdgeBatchEventBody> events, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(events);
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(BatchPath, UriKind.Relative))
        {
            Content = JsonContent.Create(new BatchBody(batchId, _softwareVersion, listVersion, events), options: PlatformHttp.Json),
        };
        var body = await SendAsync(request, content => content.ReadFromJsonAsync<BatchResponseBody>(PlatformHttp.Json, cancellationToken), cancellationToken).ConfigureAwait(false);
        if (body.Results is null || body.Results.Any(r => r is null))
            throw new EdgePlatformException(200, PlatformHttp.UnreadableAnswer);
        return [.. body.Results.Select(r => new EdgeUploadResult(r!.EventId, r.Sequence, r.Result ?? "", r.Anomalies ?? [], r.Reason))];
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<PassPassageAnswer>> SendPassesAsync(IReadOnlyList<PassPassageBody> events, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(events);
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(PassesPath, UriKind.Relative)) { Content = JsonContent.Create(new PassesBody(events), options: PlatformHttp.Json) };
        var body = await SendAsync(request, content => content.ReadFromJsonAsync<PassesResponseBody>(PlatformHttp.Json, cancellationToken), cancellationToken).ConfigureAwait(false);
        if (body.Results is null || body.Results.Any(r => r is null))
            throw new EdgePlatformException(200, PlatformHttp.UnreadableAnswer);
        return [.. body.Results.Select(r => new PassPassageAnswer(r!.EventId, r.Result ?? "", r.Reason))];
    }

    /// <inheritdoc />
    public async Task<string> GetListsAsync(CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(ListsPath, UriKind.Relative));
        return await SendAsync<string>(request, async content => await content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
    }

    private Task<T> SendAsync<T>(HttpRequestMessage request, Func<HttpContent, Task<T?>> read, CancellationToken cancellationToken)
        where T : class => PlatformHttp.SendAsync(_http, request, _token, read, cancellationToken);

    private sealed record BatchBody(Guid BatchId, string EdgeSoftwareVersion, long ListVersion, IReadOnlyList<EdgeBatchEventBody> Events);

    private sealed record PassesBody(IReadOnlyList<PassPassageBody> Events);

    private sealed record PassesResponseBody(IReadOnlyList<PassResultBody?>? Results);

    private sealed record PassResultBody(Guid EventId, string? Result, string? Reason);

    private sealed record BatchResponseBody(IReadOnlyList<ResultBody?>? Results);

    private sealed record ResultBody(Guid EventId, long Sequence, string? Result, IReadOnlyList<string>? Anomalies, string? Reason);
}
