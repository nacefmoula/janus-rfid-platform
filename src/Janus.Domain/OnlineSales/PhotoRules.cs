namespace Janus.Domain.OnlineSales;

/// <summary>Avis de l'analyse d'une photo (ADR-019, décision 2).</summary>
public static class PhotoVerdicts
{
    /// <summary>Acceptée.</summary>
    public const string Accepted = "ACCEPTED";
    /// <summary>Un agent doit regarder.</summary>
    public const string ToReview = "TO_REVIEW";
    /// <summary>Refusée : l'image n'est pas gardée.</summary>
    public const string Refused = "REFUSED";
    /// <summary>Toutes les valeurs.</summary>
    public static IReadOnlyList<string> All { get; } = [Accepted, ToReview, Refused];
}

/// <summary>Défauts d'une photo. Valeurs contractuelles : le site les traduit en une phrase simple.</summary>
public static class PhotoIssues
{
    /// <summary>Aucun visage humain : animal, paysage, objet, document.</summary>
    public const string NoFace = "NO_FACE";
    /// <summary>Visage peu sûr : masqué, caché, dessiné ou de profil.</summary>
    public const string UnclearFace = "UNCLEAR_FACE";
    /// <summary>Plusieurs personnes.</summary>
    public const string SeveralFaces = "SEVERAL_FACES";
    /// <summary>Visage trop loin.</summary>
    public const string FaceTooSmall = "FACE_TOO_SMALL";
    /// <summary>Visage coupé par le bord.</summary>
    public const string FaceCut = "FACE_CUT";
    /// <summary>Tête penchée ou tournée.</summary>
    public const string FaceTilted = "FACE_TILTED";
    /// <summary>Photo floue.</summary>
    public const string Blurred = "BLURRED";
    /// <summary>Photo trop sombre.</summary>
    public const string TooDark = "TOO_DARK";
    /// <summary>Photo trop claire.</summary>
    public const string TooBright = "TOO_BRIGHT";
    /// <summary>Contenu explicite.</summary>
    public const string Explicit = "EXPLICIT";
    /// <summary>Contenu peut-être explicite : flouté pour l'agent.</summary>
    public const string MaybeExplicit = "MAYBE_EXPLICIT";
    /// <summary>Contenu explicite non vérifié : le modèle manque.</summary>
    public const string ContentNotChecked = "CONTENT_NOT_CHECKED";

    /// <summary>Toutes les valeurs.</summary>
    public static IReadOnlyList<string> All { get; } =
        [NoFace, UnclearFace, SeveralFaces, FaceTooSmall, FaceCut, FaceTilted, Blurred, TooDark, TooBright, Explicit, MaybeExplicit, ContentNotChecked];
}

/// <summary>Visage trouvé, en proportions de l'image.</summary>
/// <param name="Left">Bord gauche.</param>
/// <param name="Top">Bord haut.</param>
/// <param name="Width">Largeur.</param>
/// <param name="Height">Hauteur.</param>
/// <param name="Score">Confiance du modèle, de 0 à 1.</param>
/// <param name="TiltDegrees">Inclinaison de la ligne des yeux, en degrés.</param>
/// <param name="Turn">Rotation de la tête : écart du nez au milieu des yeux, rapporté à leur distance.</param>
public sealed record DetectedFace(double Left, double Top, double Width, double Height, double Score, double TiltDegrees, double Turn);

/// <summary>Mesures d'une photo.</summary>
/// <param name="Faces">Visages, le plus sûr d'abord.</param>
/// <param name="Brightness">Lumière moyenne du visage, de 0 à 255.</param>
/// <param name="Sharpness">Netteté du visage : variance du laplacien, sur un visage ramené à une taille fixe.</param>
/// <param name="ExplicitScore">Probabilité d'un contenu explicite ; null sans modèle.</param>
public sealed record PhotoMeasures(IReadOnlyList<DetectedFace> Faces, double Brightness, double Sharpness, double? ExplicitScore);

/// <summary>Avis rendu sur une photo.</summary>
public sealed record PhotoAssessment(string Verdict, IReadOnlyList<string> Issues);

/// <summary>
/// Règle d'acceptation d'une photo (ADR-019, décisions 2 et 3) : fonction pure sur des mesures. Elle refuse ce qui est évident,
/// accepte ce qui est clair, et laisse le reste à un agent.
/// </summary>
public static class PhotoRules
{
    /// <summary>En dessous, ce n'est pas un visage.</summary>
    public const double FaceMin = 0.6;
    /// <summary>Au-dessus, c'en est un sans réserve.</summary>
    public const double FaceSure = 0.85;
    /// <summary>Un second visage compte s'il fait au moins cette part du premier.</summary>
    public const double SecondFaceRatio = 0.35;
    /// <summary>Hauteur minimale du visage dans l'image.</summary>
    public const double MinFaceHeight = 0.2;
    /// <summary>Inclinaison maximale. Le modèle la sous-estime : une tête penchée de 35 degrés en donne 12.</summary>
    public const double MaxTiltDegrees = 10;
    /// <summary>Rotation maximale.</summary>
    public const double MaxTurn = 0.45;
    /// <summary>Netteté minimale.</summary>
    public const double MinSharpness = 25;
    /// <summary>Lumière minimale.</summary>
    public const double MinBrightness = 40;
    /// <summary>Lumière maximale.</summary>
    public const double MaxBrightness = 235;
    /// <summary>Contenu explicite : refus.</summary>
    public const double ExplicitRefused = 0.8;
    /// <summary>Contenu explicite : doute.</summary>
    public const double ExplicitDoubt = 0.2;

    /// <summary>Rend l'avis.</summary>
    public static PhotoAssessment Assess(PhotoMeasures measures)
    {
        ArgumentNullException.ThrowIfNull(measures);
        // D'abord ce qu'il ne faut ni garder ni montrer.
        if (measures.ExplicitScore >= ExplicitRefused)
            return new(PhotoVerdicts.Refused, [PhotoIssues.Explicit]);
        var faces = measures.Faces.Where(f => f.Score >= FaceMin).ToList();
        if (faces.Count == 0)
            return new(PhotoVerdicts.Refused, [PhotoIssues.NoFace]);

        var main = faces.MaxBy(f => f.Width * f.Height)!;
        List<string> refused = [];
        if (faces.Any(f => f != main && f.Height >= SecondFaceRatio * main.Height))
            refused.Add(PhotoIssues.SeveralFaces);
        if (main.Height < MinFaceHeight)
            refused.Add(PhotoIssues.FaceTooSmall);
        if (main.Left < 0 || main.Top < 0 || main.Left + main.Width > 1 || main.Top + main.Height > 1)
            refused.Add(PhotoIssues.FaceCut);
        if (Math.Abs(main.TiltDegrees) > MaxTiltDegrees || Math.Abs(main.Turn) > MaxTurn)
            refused.Add(PhotoIssues.FaceTilted);
        if (measures.Sharpness < MinSharpness)
            refused.Add(PhotoIssues.Blurred);
        if (measures.Brightness < MinBrightness)
            refused.Add(PhotoIssues.TooDark);
        if (measures.Brightness > MaxBrightness)
            refused.Add(PhotoIssues.TooBright);
        if (refused.Count > 0)
            return new(PhotoVerdicts.Refused, refused);

        List<string> doubts = [];
        if (main.Score < FaceSure)
            doubts.Add(PhotoIssues.UnclearFace);
        if (measures.ExplicitScore is not { } score)
            doubts.Add(PhotoIssues.ContentNotChecked);
        else if (score >= ExplicitDoubt)
            doubts.Add(PhotoIssues.MaybeExplicit);
        return new(doubts.Count > 0 ? PhotoVerdicts.ToReview : PhotoVerdicts.Accepted, doubts);
    }
}
