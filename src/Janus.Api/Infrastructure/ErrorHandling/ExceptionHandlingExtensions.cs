using System.Diagnostics;
using Microsoft.AspNetCore.Diagnostics;
using Npgsql;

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

                // Base saturée, arrêtée ou qui redémarre : la même demande passera plus tard.
                if (IsDatabaseUnavailable(exception))
                {
                    logger.LogWarning(exception, "The database could not answer. TraceId: {TraceId}", traceId);
                    context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                    context.Response.Headers.RetryAfter = "2";
                    await context.Response.WriteAsJsonAsync(new { error = "database_busy", message = "The service is temporarily busy. Try again.", traceId });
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

    /// <summary>
    /// Panne passagère de la base : connexion perdue ou refusée, manque de ressources (classe 53), arrêt demandé par l'opérateur (57P),
    /// verrou ou instruction expirés.
    /// </summary>
    public static bool IsDatabaseUnavailable(Exception? exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException refused)
                return refused.IsTransient || refused.SqlState is PostgresErrorCodes.LockNotAvailable or PostgresErrorCodes.QueryCanceled
                    || refused.SqlState.StartsWith("53", StringComparison.Ordinal) || refused.SqlState.StartsWith("57P", StringComparison.Ordinal);
            if (current is NpgsqlException)
                return true;
        }
        return false;
    }
}
