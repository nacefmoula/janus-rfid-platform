using Janus.Domain.Offline;

namespace Janus.Edge.Hardware;

/// <summary>
/// Dernier compteur de transactions connu de la borne, par carte (ADR-009 §5, <c>CARD_COUNTER_REWIND</c>).
/// La borne ne connaît que les cartes qu'elle a vues : un recul par rapport à l'écriture d'une autre borne
/// n'est visible que par la plateforme.
/// Implémentations : en mémoire (essais, perdu au redémarrage), et SQLite dans <c>Janus.Edge.Storage</c> (lot 6C).
/// </summary>
public interface ICardCounterHistory
{
    /// <summary>Indique si l'historique survit au redémarrage de la borne.</summary>
    bool SurvivesRestart { get; }

    /// <summary>Dernier compteur connu de la carte, ou null si la borne ne l'a jamais vue.</summary>
    long? LastKnown(string cardUid);

    /// <summary>
    /// Enregistre un compteur observé (lu sur la carte ou issu d'une preuve d'écriture).
    /// Le dernier compteur connu ne recule jamais (<see cref="CardCounterPolicy.Advance"/>).
    /// </summary>
    void Record(string cardUid, long counter);
}
