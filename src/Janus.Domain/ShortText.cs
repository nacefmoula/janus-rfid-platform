using System.Globalization;

namespace Janus.Domain;

/// <summary>Texte court saisi par une personne : une explication, un message, un libellé de banque.</summary>
public static class ShortText
{
    /// <summary>
    /// Texte sans espace autour, ou null s'il est vide. Retourne faux s'il est trop long ou contient un
    /// caractère interdit (voir <see cref="IsForbidden"/>).
    /// </summary>
    public static bool TryRead(string? text, int maxLength, out string? value)
    {
        value = text?.Trim();
        if (string.IsNullOrEmpty(value))
        {
            value = null;
            return true;
        }
        return value.Length <= maxLength && !value.Any(IsForbidden);
    }

    /// <summary>Texte d'information : null s'il est vide, trop long ou illisible, sans refuser la demande qui le porte.</summary>
    public static string? ReadOrNull(string? text, int maxLength) => TryRead(text, maxLength, out var value) ? value : null;

    /// <summary>
    /// Caractère de contrôle, saut de ligne ou caractère invisible : il pourrait inverser ou cacher une partie du texte affiché.
    /// </summary>
    public static bool IsForbidden(char c) =>
        char.IsControl(c) || CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator;
}
