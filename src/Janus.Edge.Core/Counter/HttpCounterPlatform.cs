using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Janus.Domain.Catalog;
using Janus.Domain.Subscriptions;
using Janus.Edge.Hardware;

namespace Janus.Edge.Counter;

/// <summary>
/// Plateforme jointe par HTTP avec le jeton du guichet : <c>GET /api/counters/me/catalog</c>,
/// <c>POST /api/counters/me/sale-batches</c>, <c>POST /api/counters/me/replacement-plans</c> et <c>POST /api/counters/me/card-checks</c>,
/// les routes réelles (G15).
/// Le code du guichet vient du jeton, jamais du corps ; un UID de carte n'est jamais placé dans une URL.
/// </summary>
public sealed class HttpCounterPlatform : ICounterPlatform
{
    private const string CatalogPath = "/api/counters/me/catalog";
    private const string BatchPath = "/api/counters/me/sale-batches";
    private const string ReplacementPlanPath = "/api/counters/me/replacement-plans";
    private const string CardCheckPath = "/api/counters/me/card-checks";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _http;
    private readonly string _token;
    private readonly string? _softwareVersion;

    /// <summary>Crée le client ; l'adresse de base de <paramref name="http"/> est celle de la plateforme.</summary>
    /// <param name="http">Client HTTP (non possédé).</param>
    /// <param name="token">Jeton du guichet enrôlé.</param>
    /// <param name="softwareVersion">Version du logiciel du guichet, envoyée pour information.</param>
    public HttpCounterPlatform(HttpClient http, string token, string? softwareVersion = null)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        _token = token;
        _softwareVersion = softwareVersion;
    }

    /// <inheritdoc />
    public async Task<CounterCatalog> GetCatalogAsync(DateOnly? serviceDay, CancellationToken cancellationToken)
    {
        var path = serviceDay is { } day ? $"{CatalogPath}?day={day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}" : CatalogPath;
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(path, UriKind.Relative));
        var body = await SendAsync<CatalogBody>(request, cancellationToken).ConfigureAwait(false);
        return new CounterCatalog(
            body.ServiceDay,
            [.. body.Profiles.Select(p => new CounterCatalogProfile(p.Code, p.Nature, p.Status, EndOfYear.Parse(p.EndOfYear)))],
            [.. body.Products.Select(p => new CounterCatalogProduct(p.Code, p.DurationDays, ProductVariants.ToSubscriptionVariant(p.Variant),
                p.WholeNetwork ? SubscriptionPerimeter.Network : SubscriptionPerimeter.ForLines(p.Lines.Select(l => new LineSections(l.LineCode, l.SectionCodes)))))],
            body.PriceGrid is { } grid
                ? new CounterCatalogGrid(grid.Version, grid.NewCardFeeMillimes, [.. grid.Prices.Select(p => new CounterCatalogPrice(p.ProductCode, p.ProfileCode, p.PriceMillimes))])
                : null);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<CounterSaleResult>> SendSalesAsync(Guid batchId, IReadOnlyList<CounterJournalEntry> sales, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sales);
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(BatchPath, UriKind.Relative))
        {
            Content = JsonContent.Create(new BatchBody(batchId, [.. sales.Select(ToBody)], _softwareVersion), options: Json),
        };
        var body = await SendAsync<BatchResponseBody>(request, cancellationToken).ConfigureAwait(false);
        return [.. body.Results.Select(r => new CounterSaleResult(r.SaleNumber, r.Result, r.Anomalies ?? [], r.Reason))];
    }

    /// <inheritdoc />
    public async Task<CounterReplacementPlan?> GetReplacementPlanAsync(string cardUid, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cardUid);
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(ReplacementPlanPath, UriKind.Relative))
        {
            Content = JsonContent.Create(new PlanRequestBody(cardUid), options: Json),
        };
        PlanBody body;
        try
        {
            body = await SendAsync<PlanBody>(request, cancellationToken).ConfigureAwait(false);
        }
        catch (CounterPlatformException ex) when (ex.StatusCode == (int)HttpStatusCode.NotFound)
        {
            return null;
        }
        var profile = body.Profile is { } p ? new CounterReplacementProfile(p.ProfileCode, p.CardLastServiceDay, p.HolderId, p.ProofId, p.ProofLastValidDay) : null;
        return new CounterReplacementPlan(body.CardUid, profile,
            [.. body.Contracts.Select(c => new ReconstitutionRequest(new SaleReference(c.OriginalSaleCounterCode, c.OriginalSaleNumber),
                c.ProductCode, c.ContractIndex, c.OriginalFirstServiceDay, c.LastServiceDay))],
            body.NewCardFeeMillimes, body.NewCardFeeCharged, body.ReplacementCardUid, body.UnreceivedContracts);
    }

    /// <inheritdoc />
    public async Task<CounterCardStatus?> GetCardStatusAsync(string cardUid, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cardUid);
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(CardCheckPath, UriKind.Relative))
        {
            Content = JsonContent.Create(new PlanRequestBody(cardUid), options: Json),
        };
        try
        {
            var body = await SendAsync<CardCheckBody>(request, cancellationToken).ConfigureAwait(false);
            return new CounterCardStatus(body.State, body.ReplacementOf);
        }
        catch (CounterPlatformException ex) when (ex.StatusCode == (int)HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    private async Task<T> SendAsync<T>(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new CounterPlatformUnavailableException("The platform is unreachable.", ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new CounterPlatformUnavailableException("The platform did not answer in time.", ex);
        }

        using (response)
        {
            var status = (int)response.StatusCode;
            if (status >= 500 || response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout)
                throw new CounterPlatformUnavailableException($"The platform is unavailable ({status}).");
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
                throw new CounterPlatformException(status, error);
            }
            return await response.Content.ReadFromJsonAsync<T>(Json, cancellationToken).ConfigureAwait(false)
                ?? throw new CounterPlatformException(status, "empty_body");
        }
    }

    private static SaleLineBody ToBody(CounterJournalEntry entry)
    {
        var l = entry.Line;
        return new SaleLineBody(l.SaleNumber, l.PreviousHash, l.SoldAt, l.Type, l.CardUid, l.HolderId, l.ProofId, l.ProfileCode,
            l.ProfileLastServiceDay, l.CardLastServiceDay, l.ProductCode, l.ContractIndex, l.FirstServiceDay, l.LastServiceDay,
            l.OriginalSaleCounterCode, l.OriginalSaleNumber, l.ReplacedCardUid, l.AmountMillimes, l.GridVersion, l.CardCounter,
            l.CardSeal, l.KeyVersion, entry.Signature);
    }

    private sealed record BatchBody(Guid BatchId, IReadOnlyList<SaleLineBody> Sales, string? SoftwareVersion);

    private sealed record SaleLineBody(
        long SaleNumber, string PreviousHash, DateTimeOffset SoldAt, string Type, string CardUid, long? HolderId, long? ProofId,
        string? ProfileCode, DateOnly? ProfileLastServiceDay, DateOnly? CardLastServiceDay, string? ProductCode, int? ContractIndex,
        DateOnly? FirstServiceDay, DateOnly? LastServiceDay, string? OriginalSaleCounterCode, long? OriginalSaleNumber,
        string? ReplacedCardUid, int AmountMillimes, int? GridVersion, long? CardCounter, string? CardSeal, short? KeyVersion,
        string Signature);

    private sealed record BatchResponseBody(IReadOnlyList<SaleResultBody> Results);

    private sealed record SaleResultBody(long SaleNumber, string Result, IReadOnlyList<string>? Anomalies, string? Reason);

    private sealed record ErrorBody(string? Error);

    private sealed record CatalogBody(DateOnly ServiceDay, IReadOnlyList<ProfileBody> Profiles, IReadOnlyList<ProductBody> Products, GridBody? PriceGrid);

    private sealed record ProfileBody(string Code, string Nature, string Status, string? EndOfYear);

    private sealed record ProductBody(string Code, int DurationDays, string Variant, bool WholeNetwork, IReadOnlyList<LineBody> Lines);

    private sealed record LineBody(string LineCode, IReadOnlyList<string> SectionCodes);

    private sealed record GridBody(int Version, int NewCardFeeMillimes, IReadOnlyList<PriceBody> Prices);

    private sealed record PriceBody(string ProductCode, string ProfileCode, int PriceMillimes);

    private sealed record PlanRequestBody(string CardUid);

    private sealed record CardCheckBody(string CardUid, string State, string? ReplacementOf);

    private sealed record PlanBody(
        string CardUid, PlanProfileBody? Profile, IReadOnlyList<PlanContractBody> Contracts, int? NewCardFeeMillimes, bool NewCardFeeCharged,
        string? ReplacementCardUid, int UnreceivedContracts);

    private sealed record PlanProfileBody(string ProfileCode, DateOnly? CardLastServiceDay, long? HolderId, long? ProofId, DateOnly? ProofLastValidDay);

    private sealed record PlanContractBody(
        string OriginalSaleCounterCode, long OriginalSaleNumber, string ProductCode, int ContractIndex, DateOnly OriginalFirstServiceDay, DateOnly LastServiceDay);
}
