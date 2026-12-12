using System.Net;
using System.Text;
using System.Text.Json;
using Janus.Edge.Upload;
using static Janus.Edge.Tests.EdgeTestRig;

namespace Janus.Edge.Tests;

/// <summary>
/// Client HTTP de la plateforme vu par la borne (lot 7.3a) : ce qui est « indisponible » (la borne garde ses événements et
/// les renverra) et ce qui est un refus du lot entier (la borne ne doit pas renvoyer à l'identique).
/// </summary>
public class HttpEdgePlatformTests
{
    private static readonly Uri PlatformAddress = new("http://platform.test");

    [Fact]
    public async Task ABatch_IsPostedToTheRealRoute_WithTheTerminalToken_AndItsResultsAreRead()
    {
        var rig = new EdgeTestRig();
        rig.Reader.Present(IssueCard(contracts: []));
        rig.Processor.Process(Boarding(), Data());
        var sent = EdgeBatchEvents.ToEvent(Assert.Single(rig.Journal.Entries));
        var eventId = sent.EventId;
        var handler = new StubHandler(_ => Json(HttpStatusCode.OK,
            $$"""{"results":[{"eventId":"{{eventId}}","sequence":1,"result":"ANOMALY","anomalies":["CARD_UNKNOWN"]},{"eventId":"{{Guid.Empty}}","sequence":2,"result":"INVALID","reason":"bad"}]}"""));
        var batchId = Guid.NewGuid();

        var results = await Platform(handler).SendBatchAsync(batchId, 7, [sent], CancellationToken.None);

        Assert.Equal(HttpMethod.Post, handler.Request!.Method);
        Assert.Equal("/api/terminals/me/validation-batches", handler.Request.RequestUri!.AbsolutePath);
        Assert.Equal("Bearer", handler.Request.Headers.Authorization!.Scheme);
        Assert.Equal("terminal-token", handler.Request.Headers.Authorization.Parameter);
        using var body = JsonDocument.Parse(handler.Body!);
        Assert.Equal(batchId, body.RootElement.GetProperty("batchId").GetGuid());
        Assert.Equal("test-1", body.RootElement.GetProperty("edgeSoftwareVersion").GetString());
        Assert.Equal(7, body.RootElement.GetProperty("listVersion").GetInt64());
        var evt = Assert.Single(body.RootElement.GetProperty("events").EnumerateArray());
        Assert.Equal(eventId, evt.GetProperty("eventId").GetGuid());
        Assert.DoesNotContain(sent.CardUid, handler.Request.RequestUri.ToString(), StringComparison.OrdinalIgnoreCase);

        Assert.Equal(2, results.Count);
        Assert.Equal(new EdgeUploadResult(eventId, 1, "ANOMALY", results[0].Anomalies, null), results[0]);
        Assert.Equal(["CARD_UNKNOWN"], results[0].Anomalies);
        Assert.Empty(results[1].Anomalies);
        Assert.Equal(("INVALID", "bad"), (results[1].Result, results[1].Reason));
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.RequestTimeout)]
    public async Task AnOverloadedOrFailingPlatform_IsUnavailable_SoTheEventsAreKept(HttpStatusCode status)
    {
        var ex = await Assert.ThrowsAsync<EdgePlatformUnavailableException>(() =>
            Platform(new StubHandler(_ => Json(status, """{"error":"busy"}"""))).SendBatchAsync(Guid.NewGuid(), 0, [], CancellationToken.None));
        Assert.Contains(((int)status).ToString(System.Globalization.CultureInfo.InvariantCulture), ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ANetworkFailure_IsUnavailable()
    {
        var ex = await Assert.ThrowsAsync<EdgePlatformUnavailableException>(() =>
            Platform(new StubHandler(_ => throw new HttpRequestException("connection refused"))).SendBatchAsync(Guid.NewGuid(), 0, [], CancellationToken.None));
        Assert.IsType<HttpRequestException>(ex.InnerException);
    }

    [Fact]
    public async Task ATimeout_IsUnavailable_ButACancellationByTheTerminalIsNot()
    {
        var timeout = await Assert.ThrowsAsync<EdgePlatformUnavailableException>(() =>
            Platform(new StubHandler(_ => throw new TaskCanceledException("timeout"))).SendBatchAsync(Guid.NewGuid(), 0, [], CancellationToken.None));
        Assert.IsType<TaskCanceledException>(timeout.InnerException);

        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Platform(new StubHandler(_ => throw new TaskCanceledException("cancelled"))).SendBatchAsync(Guid.NewGuid(), 0, [], cts.Token));
    }

    [Fact]
    public async Task ARefusedBatch_CarriesTheStatusAndTheErrorCode()
    {
        var refused = await Assert.ThrowsAsync<EdgePlatformException>(() =>
            Platform(new StubHandler(_ => Json(HttpStatusCode.Unauthorized, """{"error":"invalid_token"}"""))).SendBatchAsync(Guid.NewGuid(), 0, [], CancellationToken.None));
        Assert.Equal((401, "invalid_token"), (refused.StatusCode, refused.Error));
        Assert.Contains("invalid_token", refused.Message, StringComparison.Ordinal);

        var withoutCode = await Assert.ThrowsAsync<EdgePlatformException>(() =>
            Platform(new StubHandler(_ => Text(HttpStatusCode.BadRequest, "not json"))).SendBatchAsync(Guid.NewGuid(), 0, [], CancellationToken.None));
        Assert.Equal((400, (string?)null), (withoutCode.StatusCode, withoutCode.Error));
        Assert.Contains("no error code", withoutCode.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnEmptySuccessBody_IsARefusal()
    {
        var ex = await Assert.ThrowsAsync<EdgePlatformException>(() =>
            Platform(new StubHandler(_ => Json(HttpStatusCode.OK, "null"))).SendBatchAsync(Guid.NewGuid(), 0, [], CancellationToken.None));
        Assert.Equal((200, "empty_body"), (ex.StatusCode, ex.Error));
    }

    [Fact]
    public async Task InvalidArguments_AreRefused()
    {
        using var http = new HttpClient();
        Assert.Throws<ArgumentNullException>(() => new HttpEdgePlatform(null!, "t", "v"));
        Assert.Throws<ArgumentException>(() => new HttpEdgePlatform(http, " ", "v"));
        Assert.Throws<ArgumentException>(() => new HttpEdgePlatform(http, "t", ""));
        await Assert.ThrowsAsync<ArgumentNullException>(() => new HttpEdgePlatform(http, "t", "v").SendBatchAsync(Guid.NewGuid(), 0, null!, CancellationToken.None));
    }

    [Fact]
    public void TheExceptions_KeepTheirMessageAndCause()
    {
        var cause = new InvalidOperationException("cause");
        Assert.Equal("The platform is unreachable.", new EdgePlatformUnavailableException().Message);
        Assert.Equal("m", new EdgePlatformUnavailableException("m").Message);
        Assert.Same(cause, new EdgePlatformUnavailableException("m", cause).InnerException);
        Assert.Equal((0, (string?)null), (new EdgePlatformException().StatusCode, new EdgePlatformException().Error));
        Assert.Equal("m", new EdgePlatformException("m").Message);
        Assert.Same(cause, new EdgePlatformException("m", cause).InnerException);
    }

    private static HttpEdgePlatform Platform(StubHandler handler) =>
        new(new HttpClient(handler, disposeHandler: true) { BaseAddress = PlatformAddress }, "terminal-token", "test-1");

    private static HttpResponseMessage Json(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Text(HttpStatusCode status, string text) =>
        new(status) { Content = new StringContent(text, Encoding.UTF8, "text/plain") };

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }
        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Request = request;
            Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            return respond(request);
        }
    }
}
