using Janus.Domain.Offline;

namespace Janus.Edge.Hardware;

/// <summary>Lecteur de cartes sans contact (DT §9.3). Implémentations : simulée, puis PC/SC (lot 6E).</summary>
public interface ICardReader
{
    /// <summary>Carte présente dans le champ, ou null. L'UID est connu dès l'anticollision, avant toute authentification.</summary>
    ICardSession? DetectCard();
}

/// <summary>
/// Session avec la carte présente. Lecture et écriture exigent une authentification préalable.
/// Les écritures sont préparées puis validées ensemble (validation groupée DESFire) : tout ou rien.
/// </summary>
public interface ICardSession
{
    /// <summary>UID lu à l'anticollision (hexadécimal, majuscules).</summary>
    string Uid { get; }

    /// <summary>Répond au défi du module de sécurité avec la clé d'authentification de la carte.</summary>
    byte[] RespondToChallenge(ReadOnlySpan<byte> challenge);

    /// <summary>Lit l'application JANUS (fichiers 01 à 06).</summary>
    /// <exception cref="CardOperationException">Session non authentifiée ou carte retirée.</exception>
    CardReadout Read();

    /// <summary>Prépare un crédit du porte-monnaie (fichier 03).</summary>
    void StageCredit(int amountMillimes);
    /// <summary>Prépare un débit du porte-monnaie (fichier 03).</summary>
    void StageDebit(int amountMillimes);
    /// <summary>Prépare l'ajout d'un passage au fichier cyclique 04.</summary>
    void StagePassage(CardPassageRecord record);
    /// <summary>Prépare l'inscription du numéro de la dernière action appliquée (fichier 05).</summary>
    void StageLastAppliedAction(long actionNumber);

    /// <summary>
    /// Valide toutes les écritures préparées en une transaction carte. La carte incrémente son compteur
    /// et calcule le sceau de transaction (fichier 06).
    /// </summary>
    /// <exception cref="CardRemovedException">Carte retirée avant la validation : rien n'est écrit.</exception>
    /// <exception cref="CardOperationException">Écriture refusée par la carte : rien n'est écrit.</exception>
    CardTransactionProof Commit(TransactionContext context);

    /// <summary>Abandonne les écritures préparées.</summary>
    void Abort();
}

/// <summary>Contenu lu sur la carte : image décisionnelle et compteur de transactions.</summary>
/// <param name="Image">Image de la carte pour la règle de décision.</param>
/// <param name="TransactionCounter">Compteur de transactions de la carte (fichier 06).</param>
/// <param name="KeyVersion">Version des clés de la carte.</param>
public sealed record CardReadout(CardImage Image, long TransactionCounter, byte KeyVersion);

/// <summary>Données du passage incluses dans le sceau de transaction.</summary>
/// <param name="OccurredAt">Heure du passage selon le véhicule.</param>
/// <param name="EquipmentId">Équipement qui écrit.</param>
public sealed record TransactionContext(DateTimeOffset OccurredAt, string EquipmentId);

/// <summary>Preuve d'une transaction carte (fichier 06), vérifiable par le SAM central.</summary>
/// <param name="TransactionCounter">Compteur après la transaction.</param>
/// <param name="TransactionMac">Sceau de 8 octets calculé par la carte, en hexadécimal majuscule (16 caractères).</param>
/// <param name="KeyVersion">Version de la clé de sceau.</param>
/// <param name="WalletBeforeMillimes">Solde avant la transaction.</param>
/// <param name="WalletAfterMillimes">Solde après la transaction.</param>
/// <param name="LastAppliedActionNumber">Fichier 05 après la transaction.</param>
public sealed record CardTransactionProof(
    long TransactionCounter,
    string TransactionMac,
    byte KeyVersion,
    int WalletBeforeMillimes,
    int WalletAfterMillimes,
    long LastAppliedActionNumber);

/// <summary>Opération carte refusée ou impossible. Aucune écriture n'a été appliquée.</summary>
public class CardOperationException : Exception
{
    /// <summary>Crée l'exception.</summary>
    public CardOperationException() { }
    /// <summary>Crée l'exception avec un message.</summary>
    public CardOperationException(string message) : base(message) { }
    /// <summary>Crée l'exception avec un message et une cause.</summary>
    public CardOperationException(string message, Exception innerException) : base(message, innerException) { }
}

/// <summary>Carte sortie du champ pendant l'opération. Aucune écriture n'a été appliquée.</summary>
public sealed class CardRemovedException : CardOperationException
{
    /// <summary>Crée l'exception.</summary>
    public CardRemovedException() : base("The card left the field before the transaction was committed.") { }
    /// <summary>Crée l'exception avec un message.</summary>
    public CardRemovedException(string message) : base(message) { }
    /// <summary>Crée l'exception avec un message et une cause.</summary>
    public CardRemovedException(string message, Exception innerException) : base(message, innerException) { }
}
