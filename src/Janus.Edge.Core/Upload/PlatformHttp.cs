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
            if (status >= 500 || response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout)
                throw new EdgePlatformUnavailableException($"The platform is unavailable ({status}).");
            if (!response.IsSuccessStatusCode)
                throw new EdgePlatformException(status, await ReadErrorAsync(response.Content, cancellationToken).ConfigureAwait(false));
            return await read(response.Content).ConfigureAwait(false) ?? throw new EdgePlatformException(status, "empty_body");
        }
    }

    // Corps sans code d'erreur : le statut suffit.
    private static async Task<string?> ReadErrorAsync(HttpContent content, CancellationToken cancellationToken)
    {
        try
        {
            return (await content.ReadFromJsonAsync<ErrorBody>(Json, cancellationToken).ConfigureAwait(false))?.Error;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private sealed record ErrorBody(string? Error);
}
