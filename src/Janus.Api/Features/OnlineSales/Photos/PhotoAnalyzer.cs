using Janus.Api.Configuration;
using Janus.Domain.OnlineSales;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using SkiaSharp;

namespace Janus.Api.Features.OnlineSales.Photos;

/// <summary>Photo analysée. <paramref name="Jpeg"/> est la photo recadrée et réécrite ; null si elle est refusée.</summary>
public sealed record AnalyzedPhoto(PhotoAssessment Assessment, byte[]? Jpeg);

/// <summary>Analyse d'une photo d'identité.</summary>
public interface IPhotoAnalyzer
{
    /// <summary>Analyse une photo ; null si le fichier n'est pas une image JPEG ou PNG lisible.</summary>
    Task<AnalyzedPhoto?> AnalyzeAsync(byte[] content, CancellationToken cancellationToken);
}

/// <summary>
/// Analyse sur ce serveur (ADR-019) : YuNet cherche les visages, OpenNSFW juge le contenu. Aucun des deux ne reconnaît une personne.
/// Les mesures vont à <see cref="PhotoRules"/>, qui décide.
/// </summary>
internal sealed class PhotoAnalyzer : IPhotoAnalyzer, IDisposable
{
    private const int FaceInput = 640;
    private const int ExplicitInput = 224;
    private const int AnalysisSide = 1280;
    private const int PortraitWidth = 480;
    private const int PortraitHeight = 640;
    private const int SharpnessSide = 128;
    private const float NmsOverlap = 0.3f;
    private static readonly int[] Strides = [8, 16, 32];
    // Un visage qui remplit l'image se voit mieux en petit ; un visage lointain, en grand.
    private static readonly int[] FaceSides = [640, 256];

    private readonly InferenceSession _faces;
    private readonly InferenceSession? _explicit;
    // Une analyse occupe un processeur : au-delà de deux à la fois, les suivantes attendent leur tour.
    private readonly SemaphoreSlim _slots = new(2, 2);

    public PhotoAnalyzer(OnlineSalesSettings settings, ILogger<PhotoAnalyzer> logger)
    {
        using var options = new Microsoft.ML.OnnxRuntime.SessionOptions { IntraOpNumThreads = 1, InterOpNumThreads = 1 };
        using var stream = typeof(PhotoAnalyzer).Assembly.GetManifestResourceStream("Janus.Api.Photos.yunet.onnx")
            ?? throw new InvalidOperationException("The face model is missing from the assembly.");
        using var model = new MemoryStream();
        stream.CopyTo(model);
        _faces = new InferenceSession(model.ToArray(), options);
        if (settings.ExplicitModelPath is { } path)
            _explicit = new InferenceSession(path, options);
        else
            logger.LogWarning("No explicit-content model: every photo will wait for an agent (OnlineSales:ExplicitModelPath).");
    }

    /// <inheritdoc />
    public async Task<AnalyzedPhoto?> AnalyzeAsync(byte[] content, CancellationToken cancellationToken)
    {
        await _slots.WaitAsync(cancellationToken);
        try
        {
            return await Task.Run(() => Analyze(content), cancellationToken);
        }
        finally
        {
            _slots.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _faces.Dispose();
        _explicit?.Dispose();
        _slots.Dispose();
    }

    private AnalyzedPhoto? Analyze(byte[] content)
    {
        using var image = ImageRewriter.Decode(content, AnalysisSide);
        if (image is null)
            return null;
        var measures = Measure(image);
        var assessment = PhotoRules.Assess(measures);
        if (assessment.Verdict == PhotoVerdicts.Refused)
            return new AnalyzedPhoto(assessment, null);
        using var portrait = ImageRewriter.Extract(image, PortraitFrame(image, measures.Faces.MaxBy(f => f.Width * f.Height)!), PortraitWidth, PortraitHeight);
        return new AnalyzedPhoto(assessment, ImageRewriter.Encode(portrait));
    }

    /// <summary>Mesure une image : visages, lumière, netteté et contenu.</summary>
    internal PhotoMeasures Measure(SKBitmap image)
    {
        var faces = Merge(FaceSides.SelectMany(side => FindFaces(image, side)));
        var (brightness, sharpness) = faces.Count > 0 ? Light(image, faces.MaxBy(f => f.Width * f.Height)!) : (0, 0);
        return new PhotoMeasures(faces, brightness, sharpness, ExplicitScore(image));
    }

    // Cadre 3:4 autour du visage, comme une photo d'identité ; il ne sort de l'image que si elle est trop étroite.
    private static SKRect PortraitFrame(SKBitmap image, DetectedFace face)
    {
        var faceHeight = (float)(face.Height * image.Height);
        var height = Math.Min(faceHeight * 1.9f, image.Height);
        var width = Math.Min(height * PortraitWidth / PortraitHeight, image.Width);
        height = width * PortraitHeight / PortraitWidth;
        var centerX = (float)((face.Left + face.Width / 2) * image.Width);
        var centerY = (float)((face.Top + face.Height / 2) * image.Height);
        var left = Math.Clamp(centerX - width / 2, 0, image.Width - width);
        var top = Math.Clamp(centerY - height * 0.5f, 0, Math.Max(0, image.Height - height));
        return SKRect.Create(left, top, width, height);
    }

    private List<DetectedFace> FindFaces(SKBitmap image, int side)
    {
        var scale = side / (float)Math.Max(image.Width, image.Height);
        using var canvasImage = ImageRewriter.Extract(image, new SKRect(0, 0, FaceInput / scale, FaceInput / scale), FaceInput, FaceInput);
        var input = ToTensor(canvasImage, channelsLast: false, [0, 0, 0]);
        using var outputs = _faces.Run([NamedOnnxValue.CreateFromTensor("input", input)]);
        var tensors = outputs.ToDictionary(o => o.Name, o => o.AsTensor<float>().ToArray(), StringComparer.Ordinal);

        List<DetectedFace> found = [];
        foreach (var stride in Strides)
        {
            var (cls, obj, box, points) = (tensors[$"cls_{stride}"], tensors[$"obj_{stride}"], tensors[$"bbox_{stride}"], tensors[$"kps_{stride}"]);
            var columns = FaceInput / stride;
            for (var i = 0; i < cls.Length; i++)
            {
                var score = Math.Sqrt(Math.Clamp(cls[i], 0, 1) * Math.Clamp(obj[i], 0, 1));
                if (score < PhotoRules.FaceMin)
                    continue;
                var (column, row) = (i % columns, i / columns);
                double X(int point) => (points[i * 10 + point * 2] + column) * stride;
                double Y(int point) => (points[i * 10 + point * 2 + 1] + row) * stride;
                var (centerX, centerY) = ((column + box[i * 4]) * stride, (row + box[i * 4 + 1]) * stride);
                var (width, height) = (MathF.Exp(box[i * 4 + 2]) * stride, MathF.Exp(box[i * 4 + 3]) * stride);
                // Points : œil droit, œil gauche, nez, coins de la bouche.
                var (eyesX, eyesY) = (X(1) - X(0), Y(1) - Y(0));
                var eyes = Math.Max(1, Math.Sqrt(eyesX * eyesX + eyesY * eyesY));
                found.Add(new DetectedFace(
                    (centerX - width / 2) / scale / image.Width, (centerY - height / 2) / scale / image.Height, width / scale / image.Width, height / scale / image.Height,
                    score, Math.Atan2(eyesY, eyesX) * 180 / Math.PI, (X(2) - (X(0) + X(1)) / 2) / eyes));
            }
        }
        return found;
    }

    private static List<DetectedFace> Merge(IEnumerable<DetectedFace> faces)
    {
        List<DetectedFace> kept = [];
        foreach (var face in faces.OrderByDescending(f => f.Score))
        {
            if (kept.All(k => Overlap(k, face) < NmsOverlap))
                kept.Add(face);
        }
        return kept;
    }

    private static double Overlap(DetectedFace a, DetectedFace b)
    {
        var width = Math.Min(a.Left + a.Width, b.Left + b.Width) - Math.Max(a.Left, b.Left);
        var height = Math.Min(a.Top + a.Height, b.Top + b.Height) - Math.Max(a.Top, b.Top);
        if (width <= 0 || height <= 0)
            return 0;
        // Rapporté au plus petit : le même visage trouvé aux deux échelles ne compte qu'une fois.
        return width * height / Math.Min(a.Width * a.Height, b.Width * b.Height);
    }

    private static (double Brightness, double Sharpness) Light(SKBitmap image, DetectedFace face)
    {
        var part = SKRect.Create((float)(face.Left * image.Width), (float)(face.Top * image.Height), (float)(face.Width * image.Width), (float)(face.Height * image.Height));
        using var small = ImageRewriter.Extract(image, part, SharpnessSide, SharpnessSide);
        var pixels = small.GetPixelSpan();
        var gray = new double[SharpnessSide * SharpnessSide];
        for (var i = 0; i < gray.Length; i++)
            gray[i] = 0.299 * pixels[i * 4] + 0.587 * pixels[i * 4 + 1] + 0.114 * pixels[i * 4 + 2];

        double sum = 0, squares = 0;
        var count = 0;
        for (var y = 1; y < SharpnessSide - 1; y++)
        {
            for (var x = 1; x < SharpnessSide - 1; x++, count++)
            {
                var i = y * SharpnessSide + x;
                var laplacian = gray[i - 1] + gray[i + 1] + gray[i - SharpnessSide] + gray[i + SharpnessSide] - 4 * gray[i];
                sum += laplacian;
                squares += laplacian * laplacian;
            }
        }
        var mean = sum / count;
        return (gray.Average(), squares / count - mean * mean);
    }

    private double? ExplicitScore(SKBitmap image)
    {
        if (_explicit is null)
            return null;
        // Prétraitement du modèle d'origine : image ramenée à 256 × 256, puis son centre.
        const float margin = (1 - ExplicitInput / 256f) / 2;
        var part = new SKRect(image.Width * margin, image.Height * margin, image.Width * (1 - margin), image.Height * (1 - margin));
        using var small = ImageRewriter.Extract(image, part, ExplicitInput, ExplicitInput);
        using var outputs = _explicit.Run([NamedOnnxValue.CreateFromTensor(_explicit.InputNames[0], ToTensor(small, channelsLast: true, [104, 117, 123]))]);
        return outputs[0].AsTensor<float>().ToArray()[1];
    }

    // Les deux modèles attendent les couleurs dans l'ordre bleu, vert, rouge.
    private static DenseTensor<float> ToTensor(SKBitmap image, bool channelsLast, ReadOnlySpan<float> mean)
    {
        var (width, height) = (image.Width, image.Height);
        var pixels = image.GetPixelSpan();
        var values = new float[3 * width * height];
        for (var i = 0; i < width * height; i++)
        {
            for (var channel = 0; channel < 3; channel++)
                values[channelsLast ? i * 3 + channel : channel * width * height + i] = pixels[i * 4 + 2 - channel] - mean[channel];
        }
        return new DenseTensor<float>(values, channelsLast ? [1, height, width, 3] : [1, 3, height, width]);
    }
}
