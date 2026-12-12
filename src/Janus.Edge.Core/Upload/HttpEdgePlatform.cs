using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Janus.Edge.Upload;

/// <summary>Réponse de la plateforme pour un événement d'un lot.</summary>
/// <param name="EventId">Événement.</param>
/// <param name="Sequence">Séquence déclarée.</param>
/// <param name="Result">RECORDED, DUPLICATE, CONFLICT, ANOMALY ou INVALID.</param>
/// <param name="Anomalies">Anomalies relevées.</param>
/// <param name="Reason">Raison d'un INVALID ou d'un CONFLICT.</param>
public sealed record EdgeUploadResult(Guid EventId, long Sequence, string Result, IReadOnlyList<string> Anomalies, string? Reason);

/// <summary>Plateforme vue par la borne : la réception des lots de passages, rien d'autre (les paquets descendants arrivent au lot 7.4).</summary>
public interface IEdgePlatform
{
    /// <summary>Envoie un lot d'événements terminés, dans l'ordre du journal.</summary>
    /// <exception cref="EdgePlatformUnavailableException">Réseau ou plateforme indisponible : rien n'est acquis.</exception>
    /// <exception cref="EdgePlatformException">La plateforme a refusé le lot entier.</exception>
    Task<IReadOnlyList<EdgeUploadResult>> SendBatchAsync(Guid batchId, long listVersion, IReadOnlyList<EdgeBatchEventBody> events, CancellationToken cancellationToken);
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

/// <summary>La plateforme a refusé le lot entier (jeton révoqué, lot mal formé…).</summary>
public sealed class EdgePlatformException : Exception
{
    /// <summary>Crée l'exception.</summary>
    public EdgePlatformException() { }
    /// <summary>Crée l'exception avec un message.</summary>
    public EdgePlatformException(string message) : base(message) { }
    /// <summary>Crée l'exception avec un message et une cause.</summary>
    public EdgePlatformException(string message, Exception innerException) : base(message, innerException) { }
    /// <summary>Crée l'exception avec le statut HTTP et le code d'erreur renvoyés.</summary>
    public EdgePlatformException(int statusCode, string? error) : base($"The platform refused the batch ({statusCode}, {error ?? "no error code"}).")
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
/// Plateforme jointe par HTTP avec le jeton de la borne : <c>POST /api/terminals/me/validation-batches</c>, la route réelle.
/// Le code de la borne vient du jeton, jamais du corps ; un UID de carte n'est jamais placé dans une URL.
/// </summary>
public sealed class HttpEdgePlatform : IEdgePlatform
{
    private const string BatchPath = "/api/terminals/me/validation-batches";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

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
            Content = JsonContent.Create(new BatchBody(batchId, _softwareVersion, listVersion, events), options: Json),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new EdgePlatformUnavailableException("The platform is unreachable.", ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new EdgePlatformUnavailableException("The platform did not answer in time.", ex);
        }

        using (response)
        {
            var status = (int)response.StatusCode;
            if (status >= 500 || response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout)
                throw new EdgePlatformUnavailableException($"The platform is unavailable ({status}).");
            if (!response.IsSuccessStatusCode)
            {
                string? error = null;
                try
                {
                    error = (await response.Content.ReadFromJsonAsync<ErrorBody>(Json, cancellationToken).ConfigureAwait(false))?.Error;
                }
                catch (JsonException)
                {
                    // Corps sans code d'erreur : le statut suffit.
                }
                throw new EdgePlatformException(status, error);
            }
            var body = await response.Content.ReadFromJsonAsync<BatchResponseBody>(Json, cancellationToken).ConfigureAwait(false)
                ?? throw new EdgePlatformException(status, "empty_body");
            return [.. body.Results.Select(r => new EdgeUploadResult(r.EventId, r.Sequence, r.Result, r.Anomalies ?? [], r.Reason))];
        }
    }

    private sealed record BatchBody(Guid BatchId, string EdgeSoftwareVersion, long ListVersion, IReadOnlyList<EdgeBatchEventBody> Events);

    private sealed record BatchResponseBody(IReadOnlyList<ResultBody> Results);

    private sealed record ResultBody(Guid EventId, long Sequence, string Result, IReadOnlyList<string>? Anomalies, string? Reason);

    private sealed record ErrorBody(string? Error);
}
