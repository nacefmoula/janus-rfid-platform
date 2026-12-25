using System.Net;
using System.Text;
using Janus.Api.Configuration;
using Janus.Api.Features.OnlineSales.Payments;
using Janus.Api.Features.OnlineSales.Photos;
using Janus.Domain.OnlineSales;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using SkiaSharp;

namespace Janus.Api.Tests;

/// <summary>Prestataire de paiement contre un faux serveur, lecture des images et réglages : sans base de données.</summary>
public sealed class PaymentAndPhotoTests
{
    private const string PrivateKey = "cle-privee-d-essai";
    private static readonly DateTimeOffset Now = new(2026, 12, 25, 9, 0, 0, TimeSpan.Zero);
    private static OnlineSalesSettings Settings => new("DEMO", new Uri("https://janus.example"), null, 48, null, PaymentProviders.Flouci, "cle-publique", PrivateKey, new Uri("https://flouci.example"));

    private sealed class FakeFlouci(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }
        public string? Sent { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Request = request;
            Sent = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    private static FlouciPaymentGateway Gateway(HttpMessageHandler handler)
    {
        var time = new SimulatedTimeProvider(Now);
        return new FlouciPaymentGateway(new HttpClient(handler) { BaseAddress = Settings.FlouciUrl }, Settings, time);
    }

    [Fact]
    public async Task Fl01_APage_IsOpenedWithOurReference_AndNoCardData()
    {
        using var server = new FakeFlouci(HttpStatusCode.OK, """{"result":{"success":true,"payment_id":"abc","link":"https://flouci.example/pay/abc"},"code":0}""");
        var reference = Guid.NewGuid();
        var page = await Gateway(server).OpenAsync(reference, 60_000, CancellationToken.None);
        Assert.Equal(("abc", "https://flouci.example/pay/abc", Now.AddMinutes(20)), (page.PaymentId, page.Url, page.ExpiresAt));
        Assert.Equal("Bearer cle-publique:cle-privee-d-essai", server.Request!.Headers.Authorization!.ToString());
        Assert.Contains("\"amount\":\"60000\"", server.Sent, StringComparison.Ordinal);
        Assert.Contains(reference.ToString("N"), server.Sent, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("SUCCESS", "card", PaymentStatuses.Paid, OnlinePaymentMethods.Card)]
    [InlineData("SUCCESS", "mpayment", PaymentStatuses.Paid, OnlinePaymentMethods.Mobile)]
    [InlineData("PENDING", "NA", PaymentStatuses.Pending, OnlinePaymentMethods.Unknown)]
    [InlineData("EXPIRED", "NA", PaymentStatuses.Failed, OnlinePaymentMethods.Unknown)]
    [InlineData("FAILURE", "wallet", PaymentStatuses.Failed, OnlinePaymentMethods.Wallet)]
    [InlineData("PREAUTH_SUCCESS", "card", PaymentStatuses.Pending, OnlinePaymentMethods.Card)]
    public async Task Fl02_TheAnswer_IsTranslated(string status, string type, string expected, string method)
    {
        using var server = new FakeFlouci(HttpStatusCode.OK, $$$"""{"success":true,"result":{"type":"{{{type}}}","amount":60000,"status":"{{{status}}}"}}""");
        Assert.Equal(new ProviderAnswer(expected, 60_000, method), await Gateway(server).CheckAsync("a/b", CancellationToken.None));
        Assert.Equal("/api/v2/verify_payment/a%2Fb", server.Request!.RequestUri!.AbsolutePath);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError, "{}")]
    [InlineData(HttpStatusCode.OK, "<html>")]
    [InlineData(HttpStatusCode.OK, """{"success":false}""")]
    public async Task Fl03_AnythingUnexpected_IsNeitherPaidNorFailed(HttpStatusCode status, string body)
    {
        using var server = new FakeFlouci(status, body);
        var error = await Assert.ThrowsAsync<PaymentGatewayException>(() => Gateway(server).CheckAsync("abc", CancellationToken.None));
        Assert.DoesNotContain(PrivateKey, error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Fl04_ANotification_IsBelievedOnlyWhenSigned_AndRecent()
    {
        var body = """{"payment_id":"abc"}"""u8.ToArray();
        var seconds = Now.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture);
        var header = $"t={seconds},v1={FlouciSignature.Compute(seconds, body, PrivateKey)}";
        Assert.True(FlouciSignature.IsValid(header, body, PrivateKey, Now));
        Assert.False(FlouciSignature.IsValid(header, body, "autre", Now));
        Assert.False(FlouciSignature.IsValid(header, [.. body, 32], PrivateKey, Now));
        Assert.False(FlouciSignature.IsValid(header, body, PrivateKey, Now.AddMinutes(6)));
        foreach (var bad in new[] { null, "", "t=1", "v1=x,t=1", $"t={seconds},v1=" })
            Assert.False(FlouciSignature.IsValid(bad, body, PrivateKey, Now));
    }

    // ------------------------------------------------------------------ images

    private static byte[] Draw(int width, int height, SKEncodedImageFormat format, Action<SKCanvas> draw)
    {
        using var bitmap = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(bitmap))
            draw(canvas);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, 90);
        return data.ToArray();
    }

    [Fact]
    public void Img01_OnlyReadableJpegAndPng_AreDecoded()
    {
        Assert.Null(ImageRewriter.Decode("GIF89a"u8.ToArray(), 1000));
        Assert.Null(ImageRewriter.Decode([0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3], 1000));
        Assert.Null(ImageRewriter.Decode(Draw(300, 300, SKEncodedImageFormat.Webp, c => c.Clear(SKColors.White)), 1000));
        Assert.Null(ImageRewriter.Decode(Draw(100, 400, SKEncodedImageFormat.Png, c => c.Clear(SKColors.White)), 1000));
        using var image = ImageRewriter.Decode(Draw(2000, 1000, SKEncodedImageFormat.Png, c => c.Clear(SKColors.White)), 1000);
        Assert.Equal((1000, 500), (image!.Width, image.Height));
    }

    [Fact]
    public void Img02_AHugeAnnouncedSize_IsRefusedBeforeDecoding()
    {
        var png = Draw(300, 300, SKEncodedImageFormat.Png, c => c.Clear(SKColors.White));
        // Largeur et hauteur du PNG remplacées par 11 000 × 11 000 : la bombe classique.
        foreach (var offset in new[] { 16, 20 })
            BitConverter.GetBytes(System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(11_000)).CopyTo(png, offset);
        BitConverter.GetBytes(System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(Crc32(png.AsSpan(12, 17)))).CopyTo(png, 29);
        Assert.Null(ImageRewriter.Decode(png, 1000));
    }

    [Fact]
    public void Img02b_ALargePlainPicture_StaysCheapToDecode()
    {
        // 131 Ko une fois compressée, et 160 Mo décodée : refusée. À la limite, elle passe.
        Assert.Null(ImageRewriter.Decode(Draw(6300, 6300, SKEncodedImageFormat.Png, c => c.Clear(SKColors.White)), 1000));
        using var image = ImageRewriter.Decode(Draw(4000, 4000, SKEncodedImageFormat.Png, c => c.Clear(SKColors.White)), 1000);
        Assert.Equal(1000, image!.Width);
    }

    // ------------------------------------------------------------------ clé des titres

    [Fact]
    public void Key01_AReplacedKey_StaysAcceptedBesideTheNewOne_AndNoKeyMeansNoPass()
    {
        var path = Path.Combine(Directory.CreateTempSubdirectory("janus-pass").FullName, "passes.key");
        string Write(string file)
        {
            using var key = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
            File.WriteAllText(file, key.ExportPkcs8PrivateKeyPem());
            return Janus.Domain.Passes.PassKeys.ExportPoint(key);
        }
        var (current, previous) = (Write(path), Write(path + Janus.Api.Features.Passes.PassSigner.PreviousSuffix));
        using (var signer = new Janus.Api.Features.Passes.PassSigner(Settings with { PassSigningKeyPath = path }, new Host("Production")))
        {
            Assert.Equal([current, previous], signer.PublicKeys);
            Assert.Equal(current[..16], signer.KeyId);
        }
        using (var closed = new Janus.Api.Features.Passes.PassSigner(Settings, new Host("Production")))
            Assert.Empty(closed.PublicKeys);
        using var demo = new Janus.Api.Features.Passes.PassSigner(Settings, new Host("Development"));
        Assert.Single(demo.PublicKeys);
    }

    private static uint Crc32(ReadOnlySpan<byte> data)
    {
        var crc = uint.MaxValue;
        foreach (var value in data)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++)
                crc = (crc >> 1) ^ (0xEDB88320 & (uint)-(int)(crc & 1));
        }
        return ~crc;
    }

    [Fact]
    public async Task Img03_ALandscapeOrADocument_HasNoFace()
    {
        using var analyzer = new PhotoAnalyzer(Settings, NullLogger<PhotoAnalyzer>.Instance);
        var landscape = Draw(640, 480, SKEncodedImageFormat.Jpeg, canvas =>
        {
            canvas.Clear(SKColors.SkyBlue);
            using var paint = new SKPaint { Color = SKColors.ForestGreen };
            canvas.DrawRect(0, 300, 640, 180, paint);
            paint.Color = SKColors.Gold;
            canvas.DrawCircle(500, 90, 50, paint);
        });
        var result = await analyzer.AnalyzeAsync(landscape, CancellationToken.None);
        Assert.Equal((PhotoVerdicts.Refused, PhotoIssues.NoFace), (result!.Assessment.Verdict, Assert.Single(result.Assessment.Issues)));
        Assert.Null(result.Jpeg);
        Assert.Null(await analyzer.AnalyzeAsync("pas une image"u8.ToArray(), CancellationToken.None));
    }

    // ------------------------------------------------------------------ réglages

    private sealed class Host(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "";
        public string ContentRootPath { get; set; } = "";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private static OnlineSalesSettings Read(string environment, params (string Key, string Value)[] settings) =>
        OnlineSalesConfiguration.Read(new ConfigurationBuilder().AddInMemoryCollection(settings.ToDictionary(s => "OnlineSales:" + s.Key, s => (string?)s.Value)).Build(), new Host(environment));

    [Fact]
    public void Cfg01_OutsideDevelopment_NothingSimulatedSells()
    {
        Assert.False(Read("Production").Enabled);
        Assert.True(Read("Development", ("OrganizationCode", "demo")).Enabled);
        (string, string)[] real = [("OrganizationCode", "demo"), ("PublicUrl", "https://janus.example"), ("PassSigningKeyPath", typeof(PaymentAndPhotoTests).Assembly.Location),
            ("PaymentProvider", "FLOUCI"), ("Flouci:PublicKey", "a"), ("Flouci:PrivateKey", PrivateKey)];
        Assert.DoesNotContain(PrivateKey, Read("Production", real).ToString(), StringComparison.Ordinal);
        for (var i = 1; i < real.Length; i++)
            Assert.Throws<InvalidOperationException>(() => Read("Production", [.. real.Where((_, index) => index != i)]));
        Assert.Throws<InvalidOperationException>(() => Read("Production", [.. real, ("PassHours", "73")]));
    }
}
