using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace Janus.Domain.Passes;

/// <summary>Clés ECDSA P-256 des titres numériques (ADR-017) : celle du serveur, et celle de chaque téléphone.</summary>
public static class PassKeys
{
    /// <summary>Longueur d'un point P-256 (X puis Y, 32 octets chacun) en base64url.</summary>
    public const int PointLength = 86;
    /// <summary>Longueur d'une signature (R puis S) en base64url.</summary>
    public const int SignatureLength = 86;
    /// <summary>Libellé public d'où dérive la clé de développement.</summary>
    public const string DemoKeyLabel = "JANUS-SIMULATION-ONLY/DEMO-PASS-SIGNING/v1";

    private const int CoordinateBytes = 32;

    /// <summary>
    /// Clé de signature de développement, dérivée d'un libellé public : <b>aucune valeur secrète</b>. Elle évite qu'un redémarrage
    /// rende tous les titres d'essai illisibles ; hors Development, le serveur exige un fichier.
    /// </summary>
    public static ECDsa CreateDemoKey() =>
        ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, D = SHA256.HashData(Encoding.UTF8.GetBytes(DemoKeyLabel)) });

    /// <summary>Clé publique en base64url : X puis Y.</summary>
    public static string ExportPoint(ECDsa key)
    {
        ArgumentNullException.ThrowIfNull(key);
        var q = key.ExportParameters(includePrivateParameters: false).Q;
        return Base64Url.EncodeToString([.. q.X!, .. q.Y!]);
    }

    /// <summary>Lit une clé publique ; null si elle est mal formée ou hors de la courbe.</summary>
    public static ECDsa? ImportPoint(string? point)
    {
        if (point is not { Length: PointLength })
            return null;
        try
        {
            var bytes = Base64Url.DecodeFromChars(point);
            return ECDsa.Create(new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = new ECPoint { X = bytes[..CoordinateBytes], Y = bytes[CoordinateBytes..] }
            });
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Signe un texte : SHA-256, puis R et S en base64url.</summary>
    public static string Sign(string text, ECDsa key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return Base64Url.EncodeToString(key.SignData(Encoding.UTF8.GetBytes(text), HashAlgorithmName.SHA256));
    }

    /// <summary>Vérifie une signature ; faux pour toute valeur mal formée.</summary>
    public static bool Verify(string text, string signature, ECDsa key)
    {
        ArgumentNullException.ThrowIfNull(signature);
        ArgumentNullException.ThrowIfNull(key);
        if (signature.Length != SignatureLength)
            return false;
        try
        {
            return key.VerifyData(Encoding.UTF8.GetBytes(text), Base64Url.DecodeFromChars(signature), HashAlgorithmName.SHA256);
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException)
        {
            return false;
        }
    }
}
