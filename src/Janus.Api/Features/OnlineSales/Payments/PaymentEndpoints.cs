using System.Text.Json;
using Janus.Api.Configuration;
using Janus.Api.Infrastructure.Persistence;
using Janus.Domain.OnlineSales;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.OnlineSales.Payments;

/// <summary>Notifications du prestataire, et page d'essai du simulateur.</summary>
public static class PaymentEndpoints
{
    private const int MaxWebhookBytes = 16 * 1024;

    /// <summary>Enregistre les routes. Celles du simulateur n'existent qu'en Development, avec ce prestataire.</summary>
    public static IEndpointRouteBuilder MapPaymentEndpoints(this IEndpointRouteBuilder endpoints, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        var settings = endpoints.ServiceProvider.GetRequiredService<OnlineSalesSettings>();
        if (settings is { Enabled: true, PaymentProvider: PaymentProviders.Flouci, FlouciPrivateKey: not null })
            endpoints.MapPost(FlouciPaymentGateway.WebhookPath, FlouciWebhookAsync).AllowAnonymous().WithMetadata(new RequestSizeLimitAttribute(MaxWebhookBytes));
        if (settings.PaymentProvider == PaymentProviders.Simulated && environment.IsDevelopment())
        {
            var group = endpoints.MapGroup("/api/simulated-payments/{paymentId}").AllowAnonymous();
            group.MapGet("/", FindSimulated);
            group.MapPost("/", AnswerSimulated);
        }
        return endpoints;
    }

    /// <summary>Réponse quand le prestataire ne répond pas : rien n'a été débité par notre faute, et recommencer est sans danger.</summary>
    internal static IResult ProviderUnavailable() =>
        Results.Json(new { error = "payment_provider_unavailable", message = "The payment provider does not answer. Please retry in a moment." }, statusCode: StatusCodes.Status503ServiceUnavailable);

    // La notification ne fait que réveiller la vérification : son contenu n'est jamais cru.
    private static async Task<IResult> FlouciWebhookAsync(
        HttpContext http, JanusDbContext db, PaymentSettlement settlement, OnlineSalesSettings settings, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        await http.Request.Body.CopyToAsync(buffer, cancellationToken);
        var body = buffer.ToArray();
        if (!FlouciSignature.IsValid(http.Request.Headers[FlouciSignature.Header], body, settings.FlouciPrivateKey!, timeProvider.GetUtcNow()))
            return Results.Json(new { error = "invalid_signature", message = "The notification is not signed by the provider." }, statusCode: StatusCodes.Status401Unauthorized);
        if (ReadPaymentId(body) is not { } providerId)
            return Results.BadRequest(new { error = "invalid_event", message = "payment_id is required." });
        var id = await db.OnlinePayments.Where(p => p.Provider == PaymentProviders.Flouci && p.ProviderPaymentId == providerId).Select(p => (long?)p.Id).SingleOrDefaultAsync(cancellationToken);
        if (id is not { } known)
            return Results.NoContent();
        try
        {
            await settlement.SettleAsync(known, cancellationToken);
            return Results.NoContent();
        }
        catch (PaymentGatewayException)
        {
            // Une réponse 5xx : le prestataire enverra la notification de nouveau.
            return ProviderUnavailable();
        }
    }

    private static string? ReadPaymentId(byte[] body)
    {
        try
        {
            using var json = JsonDocument.Parse(body);
            return json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("payment_id", out var id) && id.ValueKind == JsonValueKind.String ? id.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Choix fait sur la page d'essai.</summary>
    /// <param name="Paid">Payer ou refuser.</param>
    /// <param name="Method">Moyen simulé (<see cref="OnlinePaymentMethods"/>).</param>
    public sealed record SimulatedAnswer(bool Paid, string? Method);

    private static IResult FindSimulated(string paymentId, IPaymentGateway gateway) =>
        ((SimulatedPaymentGateway)gateway).Find(paymentId) is { } payment
            ? Results.Ok(new { payment.Answer.AmountMillimes, payment.Answer.Status })
            : UnknownPayment();

    private static IResult AnswerSimulated(string paymentId, SimulatedAnswer? answer, IPaymentGateway gateway)
    {
        if (answer is null || !OnlinePaymentMethods.All.Contains(answer.Method ?? ""))
            return Results.BadRequest(new { error = "invalid_method", message = $"method must be one of: {string.Join(", ", OnlinePaymentMethods.All)}." });
        return ((SimulatedPaymentGateway)gateway).Answer(paymentId, answer.Paid, answer.Method!) ? Results.NoContent() : UnknownPayment();
    }

    private static IResult UnknownPayment() => Results.NotFound(new { error = "payment_not_found", message = "This simulated payment is unknown or already answered." });
}
