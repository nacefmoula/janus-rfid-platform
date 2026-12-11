using Janus.CardSecurity;
using Janus.Domain.Subscriptions;

namespace Janus.Edge.Hardware;

/// <summary>
/// SAM du guichet (ADR-010 §6.1, lot 7.2b) : tout ce que fait le SAM d'une borne, plus les clés du guichet. Il scelle le
/// profil (fichier 01) et les abonnements (fichier 02) avec la clé maître des sceaux de données, calcule d'avance le
/// sceau d'écriture (<c>0x03</c>) que la carte produira, et signe le journal des ventes avec la clé privée du guichet,
/// dont la plateforme ne connaît que la clé publique (G3). Implémentations : logicielle (simulation), puis matérielle (lot 6E).
/// </summary>
public interface ICounterSecureModule : ISecureModule
{
    /// <summary>Version des clés des cartes que ce SAM sait écrire.</summary>
    byte KeyVersion { get; }

    /// <summary>Clé publique du journal (ECDSA P-256, SubjectPublicKeyInfo en base64), remise à l'enrôlement.</summary>
    string JournalPublicKey { get; }

    /// <summary>Scelle le fichier 01 d'une carte.</summary>
    string SealEnvironment(string cardUid, DateOnly cardLastServiceDay, CardProfile profile);

    /// <summary>Scelle un abonnement du fichier 02 d'une carte.</summary>
    string SealContract(string cardUid, SubscriptionContract contract);

    /// <summary>
    /// Calcule le sceau d'écriture que la carte produira pour ce compteur (décision H2) : la ligne de vente est complète
    /// et signée avant que la carte soit écrite.
    /// </summary>
    string PredictCardWriteSeal(string cardUid, SealedCardWrite write);

    /// <summary>Signe une ligne canonique du journal des ventes (IEEE P1363, hexadécimal majuscule).</summary>
    string SignJournalLine(string canonicalLine);
}
