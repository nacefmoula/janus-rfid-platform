namespace Janus.Edge.Hardware;

/// <summary>
/// Dernières listes signées acceptées par la borne (ADR-012), gardées telles que la plateforme les a signées : une borne rallumée sans
/// réseau les vérifie de nouveau et reprend le service.
/// </summary>
public interface IEquipmentListStore
{
    /// <summary>Document gardé, ou null si la borne n'a encore jamais accepté de listes.</summary>
    /// <exception cref="JournalUnavailableException">Mémoire indisponible.</exception>
    string? Load();

    /// <summary>Remplace le document gardé. À n'appeler qu'avec un document déjà vérifié.</summary>
    /// <exception cref="JournalUnavailableException">Mémoire indisponible.</exception>
    void Save(string document);
}
