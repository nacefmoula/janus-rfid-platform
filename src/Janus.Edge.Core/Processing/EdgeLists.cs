using Janus.Domain.EdgeSync;
using Janus.Edge.Hardware;

namespace Janus.Edge.Processing;

/// <summary>
/// Listes en service sur la borne (ADR-012). Un document n'est appliqué qu'après vérification de sa signature, de sa société, de sa
/// version et de son heure ; il est alors gardé, pour qu'une borne rallumée sans réseau reprenne le service avec lui.
/// </summary>
/// <param name="store">Mémoire des listes.</param>
/// <param name="publicKey">Clé publique de la plateforme, lue à chaque vérification : elle arrive avec les identifiants de la borne et peut changer avec eux.</param>
/// <param name="organization">Société de la borne.</param>
/// <param name="timeProvider">Horloge de la borne.</param>
public sealed class EdgeLists(IEquipmentListStore store, Func<string> publicKey, string organization, TimeProvider timeProvider)
{
    // Écrites par l'envoi, lues et parfois reprises par le traitement des passages : deux fils d'exécution. Vérifier puis mettre en
    // service se fait d'un bloc, sinon d'anciennes listes gardées pourraient remplacer celles qui arrivent.
    private readonly Lock _gate = new();
    private volatile EquipmentLists? _current;

    /// <summary>Listes d'une borne dont la clé de plateforme ne change pas.</summary>
    public EdgeLists(IEquipmentListStore store, string publicKey, string organization, TimeProvider timeProvider)
        : this(store, () => publicKey, organization, timeProvider) { }

    /// <summary>Listes en service ; null tant que la borne n'en a jamais accepté.</summary>
    public EquipmentLists? Current => _current;

    /// <summary>Raison du dernier refus des listes gardées ; null si elles sont en service ou s'il n'y en a pas.</summary>
    public SignedListsRefusal? RestoreRefusal { get; private set; }

    /// <summary>
    /// Reprend les listes gardées, au démarrage. À recommencer tant qu'aucune n'est en service : une horloge remise à l'heure suffit.
    /// Elles sont vérifiées comme si elles venaient d'arriver : un fichier modifié sur le disque de la borne n'est jamais appliqué. Leur
    /// âge compte toujours : au-delà de 24 h, la règle passe en mode dégradé.
    /// </summary>
    /// <returns>Vrai si des listes sont reprises.</returns>
    /// <exception cref="JournalUnavailableException">Mémoire indisponible.</exception>
    public bool Restore()
    {
        lock (_gate)
        {
            if (store.Load() is not { } document)
                return false;
            try
            {
                _current = Open(document);
                RestoreRefusal = null;
                return true;
            }
            catch (SignedListsException ex)
            {
                RestoreRefusal = ex.Refusal;
                return false;
            }
        }
    }

    /// <summary>Vérifie des listes reçues, les garde, puis les met en service.</summary>
    /// <exception cref="SignedListsException">Listes refusées : celles d'avant restent en service.</exception>
    public void Apply(string document)
    {
        lock (_gate)
        {
            var lists = Open(document);
            try
            {
                store.Save(document);
            }
            catch (JournalUnavailableException)
            {
                // Une carte perdue doit être refusée même si le disque est plein : les listes servent, le journal signalera la panne.
            }
            _current = lists;
        }
    }

    private EquipmentLists Open(string document) =>
        SignedLists.Open(document, publicKey(), organization, Current?.Version ?? 0, timeProvider.GetUtcNow());
}
