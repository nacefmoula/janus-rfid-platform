using Janus.Domain.Offline;

namespace Janus.Edge.Hardware;

/// <summary>
/// Module de sécurité (SAM, DT §9.3) : garde les clés maîtres, authentifie les cartes, vérifie les sceaux.
/// Implémentations : logicielle (simulation, tests), puis SAM AV3 (lot 6E).
/// </summary>
public interface ISecureModule
{
    /// <summary>Le module répond-il ?</summary>
    bool IsAvailable { get; }

    /// <summary>Authentifie la carte par défi-réponse avec sa clé diversifiée.</summary>
    /// <returns><see cref="CardAuthenticationStatus.SecureModuleUnavailable"/> si le module ne répond pas.</returns>
    CardAuthenticationStatus Authenticate(ICardSession session);

    /// <summary>
    /// Vérifie les sceaux d'environnement et de contrat lus sur une carte authentifiée (ADR-010 §5, étape 1) :
    /// faux si une donnée a été modifiée sans la clé, ou copiée depuis une autre carte.
    /// </summary>
    /// <param name="cardUid">UID de la carte authentifiée.</param>
    /// <param name="readout">Contenu lu.</param>
    bool VerifyCardData(string cardUid, CardReadout readout);

    /// <summary>Vérifie le sceau de transaction v2 d'une écriture carte (contrôle central, a posteriori).</summary>
    /// <param name="cardUid">UID de la carte.</param>
    /// <param name="context">Données du passage scellées.</param>
    /// <param name="proof">Preuve remontée.</param>
    bool VerifyTransactionSeal(string cardUid, TransactionContext context, CardTransactionProof proof);
}

/// <summary>Signal présenté au voyageur (DT §9.3).</summary>
public interface IPassengerSignal
{
    /// <summary>Allume le signal. Appelé après la journalisation, jamais avant.</summary>
    void Show(PassengerSignal signal);
}

/// <summary>Signal voyageur : vert (accepté) ou rouge, avec la raison.</summary>
/// <param name="Accepted">Vert si vrai.</param>
/// <param name="Reason">Raison de la décision ou de l'incident (liste fermée).</param>
public sealed record PassengerSignal(bool Accepted, string Reason)
{
    /// <summary>Titre papier accepté : le code se recopie, le conducteur ou l'agent compare le visage à la photo imprimée.</summary>
    public bool CheckPhoto { get; init; }
}
