using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Janus.Edge.Upload;

/// <summary>
/// Un échange de l'équipement avec la plateforme : ce qui est « indisponible » (à recommencer plus tard) est séparé de ce qui est un
/// refus (à ne pas renvoyer à l'identique).
/// </summary>
internal static class PlatformHttp
{
    /// <summary>Code d'une réponse acceptée mais illisible, posé ici : la plateforme ne l'envoie jamais.</summary>
    internal const string UnreadableAnswer = "unreadable_answer";

    /// <summary>Limite propre à cet équipement : recommencer aussitôt ne servirait à rien, et ce n'est pas une panne.</summary>
    private const string TooManyRenewals = "too_many_renewals";

    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Envoie la demande avec le jeton de l'équipement et lit la réponse.</summary>
    internal static async Task<T> SendAsync<T>(HttpClient http, HttpRequestMessage request, string token, Func<HttpContent, Task<T?>> read, CancellationToken cancellationToken)
        where T : class
    {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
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
            var unavailable = status >= 500 || response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout;
            if (!response.IsSuccessStatusCode)
            {
                var error = await ReadErrorAsync(response.Content, cancellationToken).ConfigureAwait(false);
                if (unavailable && error != TooManyRenewals)
                    throw new EdgePlatformUnavailableException($"The platform is unavailable ({status}).");
                throw new EdgePlatformException(status, error);
            }
            try
            {
                return await read(response.Content).ConfigureAwait(false) ?? throw new EdgePlatformException(status, UnreadableAnswer);
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException or FormatException)
            {
                // Page d'entretien servie avec un 200, intermédiaire, version différente : rien n'est acquis.
                throw new EdgePlatformException(status, UnreadableAnswer);
            }
            catch (IOException ex)
            {
                throw new EdgePlatformUnavailableException("The answer of the platform was cut.", ex);
            }
        }
    }

    // Corps sans code d'erreur : le statut suffit.
    private static async Task<string?> ReadErrorAsync(HttpContent content, CancellationToken cancellationToken)
    {
        try
        {
            return (await content.ReadFromJsonAsync<ErrorBody>(Json, cancellationToken).ConfigureAwait(false))?.Error;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException)
        {
            return null;
        }
    }

    private sealed record ErrorBody(string? Error);
}
