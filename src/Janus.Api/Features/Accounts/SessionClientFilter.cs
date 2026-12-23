using Janus.Api.Security;
using Janus.Domain.Accounts;

namespace Janus.Api.Features.Accounts;

/// <summary>
/// Réserve une route à la session du site ou à celle d'une application mobile (ADR-014) : une session de téléphone ne peut pas se
/// changer en cookie, ni un cookie en jeton de téléphone.
/// </summary>
internal static class SessionClientFilter
{
    public static TBuilder RequireWebSession<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder => Require(builder, web: true);

    public static TBuilder RequireMobileSession<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder => Require(builder, web: false);

    private static TBuilder Require<TBuilder>(TBuilder builder, bool web) where TBuilder : IEndpointConventionBuilder =>
        builder.AddEndpointFilter(async (context, next) =>
            JanusClaims.GetSessionClient(context.HttpContext.User) is { } client && client == SessionClients.Web == web
                ? await next(context)
                : Results.Conflict(web
                    ? new { error = "web_session_required", message = "This address belongs to the web site session." }
                    : new { error = "mobile_session_required", message = "This address belongs to the mobile applications." }));
}
