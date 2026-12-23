using Microsoft.Net.Http.Headers;

namespace Janus.Api.Security;

/// <summary>En-têtes de toutes les réponses de l'API, quel que soit le proxy placé devant elle.</summary>
public static class ResponseHeaders
{
    /// <summary>
    /// Une réponse porte des données d'une personne ou d'une société : personne ne la garde, sauf si une route dit le contraire. Son
    /// type est celui annoncé, jamais deviné, et elle ne s'affiche dans la page d'aucun autre site.
    /// </summary>
    public static IApplicationBuilder UseJanusResponseHeaders(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app.Use((context, next) =>
        {
            context.Response.OnStarting(() =>
            {
                var headers = context.Response.Headers;
                headers.TryAdd(HeaderNames.CacheControl, "no-store");
                headers.TryAdd(HeaderNames.XContentTypeOptions, "nosniff");
                headers.TryAdd("Cross-Origin-Resource-Policy", "same-origin");
                return Task.CompletedTask;
            });
            return next(context);
        });
    }
}
