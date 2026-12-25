using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Janus.Api.Configuration;
using Janus.Domain.OnlineSales;

namespace Janus.Api.Features.OnlineSales.Payments;

/// <summary>Page de paiement ouverte chez le prestataire.</summary>
/// <param name="PaymentId">Référence du prestataire.</param>
/// <param name="Url">Page où le voyageur paie.</param>
/// <param name="ExpiresAt">Fin de cette page.</param>
public sealed record PaymentPage(string PaymentId, string Url, DateTimeOffset ExpiresAt);

/// <summary>Le prestataire ne répond pas, ou répond autre chose que prévu.</summary>
public sealed class PaymentGatewayException : Exception
{
    /// <summary>Crée l'erreur.</summary>
    public PaymentGatewayException() { }
    /// <summary>Crée l'erreur.</summary>
    public PaymentGatewayException(string message) : base(message) { }
    /// <summary>Crée l'erreur.</summary>
    public PaymentGatewayException(string message, Exception innerException) : base(message, innerException) { }
}

/// <summary>
/// Prestataire de paiement (ADR-018, décisions 4, 5 et 9). Deux opérations suffisent : ouvrir une page, et demander où en est un
/// paiement. Aucune donnée de carte ne passe par ici.
/// </summary>
public interface IPaymentGateway
{
    /// <summary>Prestataire (<see cref="PaymentProviders"/>).</summary>
    string Provider { get; }

    /// <summary>Ouvre une page de paiement.</summary>
    Task<PaymentPage> OpenAsync(Guid reference, int amountMillimes, CancellationToken cancellationToken);

    /// <summary>Demande au prestataire où en est un paiement.</summary>
    Task<ProviderAnswer> CheckAsync(string paymentId, CancellationToken cancellationToken);
}

/// <summary>Prestataire simulé, en développement seulement : la page est la nôtre, et aucun argent ne bouge.</summary>
public sealed class SimulatedPaymentGateway(OnlineSalesSettings settings, TimeProvider timeProvider) : IPaymentGateway
{
    private static readonly TimeSpan PageLifetime = TimeSpan.FromMinutes(20);
    private readonly ConcurrentDictionary<string, SimulatedPayment> _payments = new(StringComparer.Ordinal);

    /// <summary>Paiement simulé.</summary>
    /// <param name="Reference">Notre référence.</param>
    /// <param name="Answer">Réponse actuelle.</param>
    public sealed record SimulatedPayment(Guid Reference, ProviderAnswer Answer);

    /// <inheritdoc />
    public string Provider => PaymentProviders.Simulated;

    /// <inheritdoc />
    public Task<PaymentPage> OpenAsync(Guid reference, int amountMillimes, CancellationToken cancellationToken)
    {
        var id = Guid.NewGuid().ToString("N");
        _payments[id] = new SimulatedPayment(reference, new ProviderAnswer(PaymentStatuses.Pending, amountMillimes, OnlinePaymentMethods.Unknown));
        return Task.FromResult(new PaymentPage(id, new Uri(settings.PublicUrl, $"/paiement-essai/{id}").ToString(), timeProvider.GetUtcNow() + PageLifetime));
    }

    /// <inheritdoc />
    public Task<ProviderAnswer> CheckAsync(string paymentId, CancellationToken cancellationToken) =>
        // Le simulateur oublie tout quand le serveur redémarre : un paiement inconnu a échoué.
        Task.FromResult(Find(paymentId)?.Answer ?? new ProviderAnswer(PaymentStatuses.Failed, 0, OnlinePaymentMethods.Unknown));

    /// <summary>Paiement connu, ou null.</summary>
    public SimulatedPayment? Find(string paymentId) => _payments.GetValueOrDefault(paymentId);

    /// <summary>Réponse choisie sur la page d'essai ; faux si le paiement est inconnu ou déjà répondu.</summary>
    public bool Answer(string paymentId, bool paid, string method)
    {
        if (Find(paymentId) is not { Answer.Status: PaymentStatuses.Pending } payment)
            return false;
        var answer = payment.Answer with { Status = paid ? PaymentStatuses.Paid : PaymentStatuses.Failed, Method = method };
        return _payments.TryUpdate(paymentId, payment with { Answer = answer }, payment);
    }
}

/// <summary>
/// Flouci, d'après sa documentation publique (<c>docs.flouci.com</c>, décembre 2026). Testé contre un faux serveur seulement : à
/// vérifier avec un compte marchand d'essai avant toute mise en service.
/// </summary>
public sealed class FlouciPaymentGateway(HttpClient http, OnlineSalesSettings settings, TimeProvider timeProvider) : IPaymentGateway
{
    private const int SessionSeconds = 1200;

    /// <summary>Adresse où Flouci annonce un paiement.</summary>
    public const string WebhookPath = "/api/payments/flouci/webhook";

    /// <inheritdoc />
    public string Provider => PaymentProviders.Flouci;

    /// <inheritdoc />
    public async Task<PaymentPage> OpenAsync(Guid reference, int amountMillimes, CancellationToken cancellationToken)
    {
        var body = new
        {
            amount = amountMillimes.ToString(CultureInfo.InvariantCulture),
            developer_tracking_id = reference.ToString("N"),
            accept_card = true,
            session_timeout_secs = SessionSeconds,
            success_link = new Uri(settings.PublicUrl, "/voyageur/abonnement?paiement=retour").ToString(),
            fail_link = new Uri(settings.PublicUrl, "/voyageur/abonnement?paiement=retour").ToString(),
            webhook = new Uri(settings.PublicUrl, WebhookPath).ToString(),
            webhook_version = 2
        };
        using var request = new HttpRequestMessage(HttpMethod.Post, "api/v2/generate_payment") { Content = JsonContent.Create(body) };
        var answer = await SendAsync<GeneratedPayment>(request, cancellationToken);
        if (answer.Result is not { Success: true, PaymentId.Length: > 0 } result
            || !Uri.TryCreate(result.Link, UriKind.Absolute, out var link) || link.Scheme != Uri.UriSchemeHttps)
            throw new PaymentGatewayException("The payment page was not opened.");
        return new PaymentPage(result.PaymentId, link.ToString(), timeProvider.GetUtcNow().AddSeconds(SessionSeconds));
    }

    /// <inheritdoc />
    public async Task<ProviderAnswer> CheckAsync(string paymentId, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"api/v2/verify_payment/{Uri.EscapeDataString(paymentId)}");
        var answer = await SendAsync<VerifiedPayment>(request, cancellationToken);
        if (answer is not { Success: true, Result: { } result })
            throw new PaymentGatewayException("The payment could not be verified.");
        var status = result.Status switch
        {
            "SUCCESS" => PaymentStatuses.Paid,
            "FAILURE" or "EXPIRED" => PaymentStatuses.Failed,
            _ => PaymentStatuses.Pending
        };
        return new ProviderAnswer(status, result.Amount, result.Type switch
        {
            "card" => OnlinePaymentMethods.Card,
            "mpayment" => OnlinePaymentMethods.Mobile,
            "wallet" => OnlinePaymentMethods.Wallet,
            _ => OnlinePaymentMethods.Unknown
        });
    }

    private async Task<T> SendAsync<T>(HttpRequestMessage request, CancellationToken cancellationToken) where T : class
    {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", $"{settings.FlouciPublicKey}:{settings.FlouciPrivateKey}");
        try
        {
            using var response = await http.SendAsync(request, cancellationToken);
            // Ni l'adresse ni le corps ne vont dans l'erreur : ils pourraient finir dans un journal.
            if (!response.IsSuccessStatusCode)
                throw new PaymentGatewayException($"The payment provider answered {(int)response.StatusCode}.");
            return await response.Content.ReadFromJsonAsync<T>(cancellationToken) ?? throw new PaymentGatewayException("The payment provider answered nothing.");
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            throw new PaymentGatewayException("The payment provider cannot be reached.", ex);
        }
    }

    private sealed record GeneratedPayment([property: JsonPropertyName("result")] GeneratedResult? Result);

    private sealed record GeneratedResult(
        [property: JsonPropertyName("success")] bool Success, [property: JsonPropertyName("payment_id")] string? PaymentId, [property: JsonPropertyName("link")] string? Link);

    private sealed record VerifiedPayment([property: JsonPropertyName("success")] bool Success, [property: JsonPropertyName("result")] VerifiedResult? Result);

    private sealed record VerifiedResult(
        [property: JsonPropertyName("type")] string? Type, [property: JsonPropertyName("amount")] int Amount, [property: JsonPropertyName("status")] string? Status);
}
