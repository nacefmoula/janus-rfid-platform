using SkiaSharp;

namespace Janus.Api.Features.OnlineSales.Photos;

/// <summary>
/// Lit une image déposée et la réécrit (ADR-019, décision 7) : seuls les points de l'image survivent, sans position GPS ni donnée
/// cachée. Le type annoncé par le navigateur n'est jamais cru.
/// </summary>
internal static class ImageRewriter
{
    /// <summary>Taille maximale d'un envoi.</summary>
    public const int MaxUploadBytes = 8 * 1024 * 1024;
    /// <summary>Grand côté d'un justificatif gardé : assez pour lire un cachet.</summary>
    public const int DocumentSide = 1600;

    // Une petite image compressée peut en cacher une immense : la taille annoncée est vérifiée avant de décoder.
    // Seize millions de points : la photo d'un téléphone ordinaire, et 64 Mo de mémoire pour la décoder. Le site réduit les plus grandes.
    private const long MaxPixels = 16_100_000;
    private const int MinSide = 240;
    private const int MaxSide = 12_000;
    private const int Quality = 85;

    /// <summary>Décode une image JPEG ou PNG, redressée. Null si le fichier est autre chose, abîmé, trop petit ou trop grand.</summary>
    public static SKBitmap? Decode(byte[] content, int maxSide)
    {
        using var data = SKData.CreateCopy(content);
        using var codec = SKCodec.Create(data);
        if (codec is null || codec.EncodedFormat is not (SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Png))
            return null;
        var (width, height) = (codec.Info.Width, codec.Info.Height);
        if (Math.Min(width, height) < MinSide || Math.Max(width, height) > MaxSide || (long)width * height > MaxPixels)
            return null;

        using var srgb = SKColorSpace.CreateSrgb();
        using var decoded = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul, srgb));
        if (codec.GetPixels(decoded.Info, decoded.GetPixels()) != SKCodecResult.Success)
            return null;
        // Sans cela, Skia garderait une seconde copie de l'image entière.
        decoded.SetImmutable();

        var swapped = codec.EncodedOrigin >= SKEncodedOrigin.LeftTop;
        var (straightWidth, straightHeight) = swapped ? (height, width) : (width, height);
        var scale = Math.Min(1f, maxSide / (float)Math.Max(straightWidth, straightHeight));
        var result = new SKBitmap(new SKImageInfo((int)(straightWidth * scale), (int)(straightHeight * scale), SKColorType.Rgba8888, SKAlphaType.Opaque, srgb));
        using var canvas = new SKCanvas(result);
        canvas.Clear(SKColors.White);
        canvas.Scale(scale);
        canvas.Concat(Straighten(codec.EncodedOrigin, width, height));
        using var image = SKImage.FromBitmap(decoded);
        canvas.DrawImage(image, 0, 0, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        return result;
    }

    /// <summary>Réécrit une image en JPEG.</summary>
    public static byte[] Encode(SKBitmap bitmap)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, Quality);
        return data.ToArray();
    }

    /// <summary>Redimensionne une partie de l'image ; ce qui dépasse du bord devient blanc.</summary>
    public static SKBitmap Extract(SKBitmap source, SKRect part, int width, int height)
    {
        var result = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque, source.ColorSpace));
        using var canvas = new SKCanvas(result);
        canvas.Clear(SKColors.White);
        using var image = SKImage.FromBitmap(source);
        canvas.DrawImage(image, part, new SKRect(0, 0, width, height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        return result;
    }

    // Orientation notée par l'appareil photo (EXIF) : matrice qui remet l'image debout.
    private static SKMatrix Straighten(SKEncodedOrigin origin, int w, int h) => origin switch
    {
        SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, w, 0, 1, 0, 0, 0, 1),
        SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, w, 0, -1, h, 0, 0, 1),
        SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, h, 0, 0, 1),
        SKEncodedOrigin.LeftTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),
        SKEncodedOrigin.RightTop => new SKMatrix(0, -1, h, 1, 0, 0, 0, 0, 1),
        SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, h, -1, 0, w, 0, 0, 1),
        SKEncodedOrigin.LeftBottom => new SKMatrix(0, 1, 0, -1, 0, w, 0, 0, 1),
        _ => SKMatrix.Identity
    };
}
