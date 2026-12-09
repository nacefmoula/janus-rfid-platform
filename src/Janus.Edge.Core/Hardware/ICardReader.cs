using Janus.CardSecurity;
using Janus.Domain.Subscriptions;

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

    /// <summary>Lit l'application JANUS (fichiers 01, 02, 04 et 06), sceaux de données compris.</summary>
    /// <exception cref="CardOperationException">Session non authentifiée ou carte retirée.</exception>
    CardReadout Read();

    /// <summary>Prépare l'ajout d'un passage au fichier cyclique 04.</summary>
    void StagePassage(SubscriptionPassageRecord record);

    /// <summary>
    /// Valide toutes les écritures préparées en une transaction carte. La carte incrémente son compteur
    /// et calcule le sceau de transaction v2 (fichier 06).
    /// </summary>
    /// <exception cref="CardRemovedException">Carte retirée avant la validation : rien n'est écrit.</exception>
    /// <exception cref="CardOperationException">Écriture refusée par la carte : rien n'est écrit.</exception>
    CardTransactionProof Commit(TransactionContext context);

    /// <summary>Abandonne les écritures préparées.</summary>
    void Abort();
}

/// <summary>Fichier 01 : environnement de la carte et profil du porteur, avec leur sceau (écrits par le guichet).</summary>
/// <param name="CardLastServiceDay">Dernière journée de service de la carte.</param>
/// <param name="Profile">Profil du porteur.</param>
/// <param name="Seal">Sceau d'environnement, 16 caractères hexadécimaux.</param>
public sealed record CardEnvironmentFile(DateOnly CardLastServiceDay, CardProfile Profile, string Seal);

/// <summary>Un abonnement du fichier 02 et son sceau de contrat (écrits par le guichet).</summary>
/// <param name="Contract">Abonnement.</param>
/// <param name="Seal">Sceau de contrat, 16 caractères hexadécimaux.</param>
public sealed record CardContractFile(SubscriptionContract Contract, string Seal);

/// <summary>Contenu lu sur la carte, sceaux de données compris, à vérifier par le SAM avant toute décision.</summary>
/// <param name="Environment">Fichier 01.</param>
/// <param name="Contracts">Fichier 02, par emplacement croissant.</param>
/// <param name="RecentPassages">Fichier 04, du plus ancien au plus récent.</param>
/// <param name="TransactionCounter">Compteur de transactions de la carte (fichier 06).</param>
/// <param name="KeyVersion">Version des clés de la carte.</param>
public sealed record CardReadout(
    CardEnvironmentFile Environment,
    IReadOnlyList<CardContractFile> Contracts,
    IReadOnlyList<SubscriptionPassageRecord> RecentPassages,
    long TransactionCounter,
    byte KeyVersion)
{
    /// <summary>Image décisionnelle de la carte, une fois les sceaux vérifiés.</summary>
    public SubscriptionCardImage ToImage(string cardUid) =>
        new(cardUid, Environment.CardLastServiceDay, Environment.Profile, Contracts.Select(c => c.Contract), RecentPassages);
}

/// <summary>Données du passage incluses dans le sceau de transaction v2 (avec le compteur, ajouté par la carte).</summary>
/// <param name="OccurredAt">Heure du passage selon le véhicule.</param>
/// <param name="EquipmentId">Équipement qui écrit.</param>
/// <param name="ContractIndex">Emplacement de l'abonnement utilisé.</param>
/// <param name="Sale">Vente de cet abonnement.</param>
/// <param name="LineId">Ligne de montée.</param>
/// <param name="SectionId">Section de montée.</param>
public sealed record TransactionContext(DateTimeOffset OccurredAt, string EquipmentId, int ContractIndex, SaleReference Sale, string LineId, string SectionId)
{
    /// <summary>Données scellées pour le compteur après la transaction.</summary>
    public SealedPassage ToSealed(long transactionCounter) =>
        new(OccurredAt, EquipmentId, transactionCounter, ContractIndex, Sale.EquipmentId, Sale.SaleNumber, LineId, SectionId);
}

/// <summary>Preuve d'une transaction carte (fichier 06), vérifiable par le SAM central.</summary>
/// <param name="TransactionCounter">Compteur après la transaction.</param>
/// <param name="TransactionMac">Sceau v2 de 8 octets calculé par la carte, en hexadécimal majuscule (16 caractères).</param>
/// <param name="KeyVersion">Version de la clé de sceau.</param>
public sealed record CardTransactionProof(long TransactionCounter, string TransactionMac, byte KeyVersion);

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
