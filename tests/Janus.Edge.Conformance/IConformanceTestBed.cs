using Janus.Domain.Subscriptions;
using Janus.Edge.Hardware;

namespace Janus.Edge.Conformance;

/// <summary>Carte du banc : virtuelle en simulation, physique sur le banc matériel.</summary>
public interface IConformanceCard
{
    /// <summary>UID (hexadécimal, majuscules).</summary>
    string Uid { get; }
}

/// <summary>Personnalisation d'une carte du kit (écrite par le guichet à l'émission).</summary>
public sealed record ConformanceCardSpec
{
    /// <summary>UID.</summary>
    public required string Uid { get; init; }
    /// <summary>Dernière journée de service de la carte.</summary>
    public required DateOnly CardLastServiceDay { get; init; }
    /// <summary>Profil du porteur.</summary>
    public required CardProfile Profile { get; init; }
    /// <summary>Abonnements.</summary>
    public IReadOnlyList<SubscriptionContract> Contracts { get; init; } = [];
}

/// <summary>État d'une carte relu par le banc, pour les vérifications du kit.</summary>
/// <param name="TransactionCounter">Compteur de transactions.</param>
/// <param name="PassageRecords">Nombre de passages inscrits (fichier 04).</param>
public sealed record ConformanceCardState(long TransactionCounter, int PassageRecords);

/// <summary>
/// Banc d'essai du kit : le lecteur, le SAM, les cartes et les injections de panne ou de fraude.
/// Le journal, le signal et l'horloge sont ceux du logiciel de la borne et appartiennent au kit.
/// </summary>
/// <remarks>
/// Sur le banc matériel (lot 6E), certaines injections demandent un équipement dédié : émulateur de carte
/// pour <see cref="ForgeCloneWithoutKeys"/> et <see cref="CaptureState"/>, retrait mécanique pour
/// <see cref="TearDuringNextWrite"/>, écriture des fichiers 01 et 02 avec la seule clé d'écriture (sans la clé
/// des sceaux de données) pour <see cref="TamperContract"/>, <see cref="TamperProfile"/> et <see cref="TransplantContract"/>.
/// </remarks>
public interface IConformanceTestBed
{
    /// <summary>Lecteur de la borne.</summary>
    ICardReader Reader { get; }

    /// <summary>SAM de la borne ; il sert aussi à vérifier les preuves, comme le SAM central.</summary>
    ISecureModule SecureModule { get; }

    /// <summary>Émet une carte JANUS authentique.</summary>
    IConformanceCard Issue(ConformanceCardSpec spec);

    /// <summary>Pose la carte sur le lecteur.</summary>
    void Present(IConformanceCard card);

    /// <summary>Retire la carte du lecteur.</summary>
    void Remove();

    /// <summary>Relit l'état de la carte.</summary>
    ConformanceCardState Inspect(IConformanceCard card);

    /// <summary>La prochaine écriture de cette carte est interrompue, comme si elle quittait le champ.</summary>
    void TearDuringNextWrite(IConformanceCard card);

    /// <summary>Copie de l'UID et du contenu, sans les clés : l'authentification doit échouer.</summary>
    IConformanceCard ForgeCloneWithoutKeys(IConformanceCard card);

    /// <summary>
    /// Copie de l'état actuel avec les vraies clés, à présenter plus tard : carte remise à un état antérieur,
    /// authentique pour le SAM.
    /// </summary>
    IConformanceCard CaptureState(IConformanceCard card);

    /// <summary>Réécrit un abonnement de la carte sans la clé des sceaux de données : son sceau ne correspond plus.</summary>
    void TamperContract(IConformanceCard card, SubscriptionContract forged);

    /// <summary>Réécrit le profil de la carte sans la clé des sceaux de données : le sceau d'environnement ne correspond plus.</summary>
    void TamperProfile(IConformanceCard card, CardProfile forged);

    /// <summary>Copie un abonnement authentique, sceau compris, d'une autre carte vers le même emplacement.</summary>
    void TransplantContract(IConformanceCard donor, IConformanceCard receiver, int index);

    /// <summary>
    /// Le guichet écrit un abonnement scellé sur une carte déjà émise (vente au guichet, lot 7.2b) : une transaction carte
    /// qui avance le compteur et produit le sceau d'écriture. Sur le banc matériel : SAM du guichet et clé d'écriture.
    /// </summary>
    /// <returns>La preuve de l'écriture.</returns>
    CardTransactionProof WriteContractAtCounter(IConformanceCard card, SubscriptionContract contract, DateTimeOffset soldAt);

    /// <summary>Rend le SAM disponible ou indisponible.</summary>
    void SetSecureModuleAvailable(bool available);

    /// <summary>
    /// Ouvre l'historique des compteurs d'une borne. L'appeler à nouveau pour la même borne simule
    /// un redémarrage : seul un historique persistant (<see cref="ICardCounterHistory.SurvivesRestart"/>)
    /// retrouve ce qu'il savait.
    /// </summary>
    ICardCounterHistory OpenCounterHistory(string equipmentId);
}
