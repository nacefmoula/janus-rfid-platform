using Janus.Domain.Offline;
using Janus.Edge.Hardware;

namespace Janus.Edge.Conformance;

/// <summary>Carte du banc : virtuelle en simulation, physique sur le banc matériel.</summary>
public interface IConformanceCard
{
    /// <summary>UID (hexadécimal, majuscules).</summary>
    string Uid { get; }
}

/// <summary>Personnalisation d'une carte du kit.</summary>
public sealed record ConformanceCardSpec
{
    /// <summary>UID.</summary>
    public required string Uid { get; init; }
    /// <summary>Profil tarifaire.</summary>
    public string ProfileCode { get; init; } = "STANDARD";
    /// <summary>Fin de validité de la carte (exclue).</summary>
    public required DateTimeOffset CardExpiresAt { get; init; }
    /// <summary>Solde initial du porte-monnaie.</summary>
    public int WalletMillimes { get; init; }
    /// <summary>Titres.</summary>
    public IReadOnlyList<CardContract> Contracts { get; init; } = [];
}

/// <summary>État d'une carte relu par le banc, pour les vérifications du kit.</summary>
/// <param name="WalletMillimes">Solde du porte-monnaie.</param>
/// <param name="TransactionCounter">Compteur de transactions.</param>
/// <param name="LastAppliedActionNumber">Fichier 05.</param>
/// <param name="PassageRecords">Nombre de passages inscrits (fichier 04).</param>
public sealed record ConformanceCardState(int WalletMillimes, long TransactionCounter, long LastAppliedActionNumber, int PassageRecords);

/// <summary>
/// Banc d'essai du kit : le lecteur, le SAM, les cartes et les injections de panne ou de fraude.
/// Le journal, le signal et l'horloge sont ceux du logiciel de la borne et appartiennent au kit.
/// </summary>
/// <remarks>
/// Sur le banc matériel (lot 6E), certaines injections demandent un équipement dédié : émulateur de carte
/// pour <see cref="ForgeCloneWithoutKeys"/> et <see cref="CaptureState"/>, retrait mécanique pour
/// <see cref="TearDuringNextWrite"/>.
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

    /// <summary>Rend le SAM disponible ou indisponible.</summary>
    void SetSecureModuleAvailable(bool available);

    /// <summary>
    /// Ouvre l'historique des compteurs d'une borne. L'appeler à nouveau pour la même borne simule
    /// un redémarrage : seul un historique persistant (<see cref="ICardCounterHistory.SurvivesRestart"/>)
    /// retrouve ce qu'il savait.
    /// </summary>
    ICardCounterHistory OpenCounterHistory(string equipmentId);
}
