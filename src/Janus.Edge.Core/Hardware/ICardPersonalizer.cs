namespace Janus.Edge.Hardware;

/// <summary>
/// Personnalisation d'une carte vierge au guichet (émission) : chargement des clés diversifiées et écriture du fichier 01
/// scellé. Ce n'est pas une transaction carte : le compteur reste à 0 (ADR-010 §10.1). Implémentations : simulée, puis
/// encodeur réel (lot 6E).
/// </summary>
public interface ICardPersonalizer
{
    /// <summary>Personnalise la carte vierge de cet UID.</summary>
    /// <exception cref="CardOperationException">Carte déjà personnalisée, ou personnalisation interrompue.</exception>
    void Personalize(string cardUid, CardEnvironmentFile environment);

    /// <summary>La carte de cet UID est-elle personnalisée ? Sert à trancher après une personnalisation interrompue.</summary>
    bool IsPersonalized(string cardUid);
}
