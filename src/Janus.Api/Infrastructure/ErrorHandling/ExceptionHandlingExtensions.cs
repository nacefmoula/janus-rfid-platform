using System.Diagnostics;
using Microsoft.AspNetCore.Diagnostics;

namespace Janus.Api.Infrastructure.ErrorHandling;

/// <summary>JANUS-SEC-009 : gestion globale des exceptions non gérées, et des requêtes que le serveur n'a pas pu lire.</summary>
public static class ExceptionHandlingExtensions
{
    /// <summary>
    /// Répond en JSON standardisé avec traceId, sans jamais exposer de pile d'appels ni de message interne (qui peut contenir des secrets).
    /// </summary>
    public static IApplicationBuilder UseJanusExceptionHandler(this IApplicationBuilder app)
    {
        app.UseExceptionHandler(exceptionHandlerApp =>
        {
            exceptionHandlerApp.Run(async context =>
            {
                var exceptionHandlerFeature = context.Features.Get<IExceptionHandlerFeature>();
                var exception = exceptionHandlerFeature?.Error;
                var logger = context.RequestServices.GetRequiredService<ILogger<Program>>();
                var traceId = Activity.Current?.Id ?? context.TraceIdentifier;

                // Corps illisible, paramètre d'adresse du mauvais type, corps trop gros : la faute est à l'appelant, pas au serveur.
                if (exception is BadHttpRequestException badRequest)
                {
                    context.Response.StatusCode = badRequest.StatusCode;
                    await context.Response.WriteAsJsonAsync(new { error = "invalid_request", message = "The request could not be read.", traceId });
                    return;
                }

                logger.LogError(exception, "Unhandled exception occurred. TraceId: {TraceId}", traceId);

                context.Response.StatusCode = StatusCodes.Status500InternalServerError;
                context.Response.ContentType = "application/json";

                await context.Response.WriteAsJsonAsync(new
                {
                    error = "internal_error",
                    message = "An unexpected error occurred.",
                    traceId
                });
            });
        });
        return app;
    }
}
