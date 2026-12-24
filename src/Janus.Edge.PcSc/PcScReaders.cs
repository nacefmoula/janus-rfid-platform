using PCSC;
using PCSC.Exceptions;

namespace Janus.Edge.PcSc;

/// <summary>Lecteurs PC/SC de cette machine.</summary>
public static class PcScReaders
{
    /// <summary>Noms des lecteurs branchés ; vide s'il n'y en a pas.</summary>
    /// <exception cref="Hardware.CardReaderUnavailableException">Service PC/SC arrêté ou absent.</exception>
    public static IReadOnlyList<string> List()
    {
        try
        {
            using var context = ContextFactory.Instance.Establish(SCardScope.System);
            return context.GetReaders() ?? [];
        }
        catch (NoReadersAvailableException)
        {
            return [];
        }
        catch (Exception ex) when (ex is PCSCException or DllNotFoundException)
        {
            throw new Hardware.CardReaderUnavailableException($"The PC/SC service is unavailable: {ex.Message}", ex);
        }
    }

    /// <summary>Lecteur que la borne prendrait maintenant ; null s'il n'y en a pas.</summary>
    /// <exception cref="Hardware.CardReaderUnavailableException">Service PC/SC arrêté ou absent.</exception>
    public static string? Find(string? wanted) => Select(List(), wanted);

    /// <summary>
    /// Lecteur à utiliser : celui dont le nom contient <paramref name="wanted"/>, sinon le lecteur sans contact. Un même boîtier en
    /// annonce souvent deux ; celui du module de sécurité (« SAM ») ne voit jamais les cartes des voyageurs.
    /// </summary>
    internal static string? Select(IReadOnlyList<string> names, string? wanted)
    {
        if (!string.IsNullOrWhiteSpace(wanted))
            return names.FirstOrDefault(n => n.Contains(wanted.Trim(), StringComparison.OrdinalIgnoreCase));
        var candidates = names.Where(n => !Has(n, "SAM")).ToList();
        return candidates.Find(n => Has(n, "PICC") || Has(n, "CONTACTLESS") || Has(n, " CL")) ?? candidates.FirstOrDefault();
    }

    private static bool Has(string name, string part) => name.Contains(part, StringComparison.OrdinalIgnoreCase);
}
