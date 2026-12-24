using Janus.CardSecurity;
using Janus.Domain.Subscriptions;

namespace Janus.Edge.Hardware;

/// <summary>Lecteur de cartes sans contact (DT §9.3). Implémentations : simulée, puis PC/SC (lot 6E).</summary>
public interface ICardReader
{
    /// <summary>Carte présente dans le champ, ou null. L'UID est connu dès l'anticollision, avant toute authentification.</summary>
    /// <exception cref="CardReaderUnavailableException">Lecteur débranché ou muet.</exception>
    /// <exception cref="CardUnreadableException">Carte posée mais illisible ; dit une fois par présentation.</exception>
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

    /// <summary>
    /// Prépare la réécriture du fichier 01, scellé par le guichet (renouvellement de profil, lot 7.2b). Ne se mélange pas
    /// avec un passage dans la même transaction.
    /// </summary>
    void StageEnvironment(CardEnvironmentFile file);

    /// <summary>Prépare l'écriture d'un abonnement scellé par le guichet dans le fichier 02 (lot 7.2b).</summary>
    void StageContract(CardContractFile file);

    /// <summary>
    /// Valide les écritures du guichet en une transaction carte (ADR-010 §10.3, G13) : la carte incrémente son compteur et
    /// calcule le sceau d'écriture (étiquette <c>0x03</c>) qui lie la vente à ce compteur. Tout ou rien.
    /// </summary>
    /// <exception cref="CardRemovedException">Carte retirée : rien n'est écrit, ou la réponse est perdue (relire la carte).</exception>
    /// <exception cref="CardOperationException">Écriture refusée par la carte : rien n'est écrit.</exception>
    CardTransactionProof CommitCardWrite(CardWriteContext context);

    /// <summary>Abandonne les écritures préparées.</summary>
    void Abort();
}

/// <summary>Données d'une écriture au guichet incluses dans son sceau (avec le compteur, ajouté par la carte).</summary>
/// <param name="OccurredAt">Heure de la vente selon le guichet (milliseconde).</param>
/// <param name="EquipmentId">Guichet qui écrit.</param>
/// <param name="SaleNumber">Numéro de la vente du guichet.</param>
/// <param name="ContractIndex">Emplacement du contrat écrit, ou null (renouvellement de profil).</param>
public sealed record CardWriteContext(DateTimeOffset OccurredAt, string EquipmentId, long SaleNumber, int? ContractIndex)
{
    /// <summary>Données scellées pour le compteur après l'écriture.</summary>
    public SealedCardWrite ToSealed(long transactionCounter) =>
        new(OccurredAt, EquipmentId, transactionCounter, SaleNumber, ContractIndex);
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
