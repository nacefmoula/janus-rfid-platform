namespace Janus.Domain.Offline;

/// <summary>
/// Raisons de la décision hors ligne (ADR-009 §2.3). Liste fermée : elles pourront servir de labels
/// de métriques. Distinctes de <see cref="Validations.ValidationReasons"/>, qui reste le contrat de l'endpoint en ligne.
/// </summary>
public static class OfflineValidationReasons
{
    /// <summary>Étape 1 : authentification de la carte impossible.</summary>
    public const string CardNotAuthenticated = "CARD_NOT_AUTHENTICATED";
    /// <summary>Étape 1 : module de sécurité indisponible.</summary>
    public const string SamUnavailable = "SAM_UNAVAILABLE";
    /// <summary>Étape 2 : carte en liste d'opposition.</summary>
    public const string CardOpposed = "CARD_OPPOSED";
    /// <summary>Étape 2 : équipement en liste d'opposition.</summary>
    public const string EquipmentOpposed = "EQUIPMENT_OPPOSED";
    /// <summary>
    /// Étape 2 bis : compteur de transactions de la carte inférieur au dernier compteur connu de la borne.
    /// Carte remise à un état antérieur (clone) : refus, sans écriture ; la plateforme propose l'opposition.
    /// </summary>
    public const string CardCounterRewind = "CARD_COUNTER_REWIND";
    /// <summary>Étape 3 : carte ou profil expiré.</summary>
    public const string CardExpired = "CARD_EXPIRED";
    /// <summary>Étape 4 : passage déjà accepté dans la fenêtre anti-retour.</summary>
    public const string AlreadyValidated = "ALREADY_VALIDATED";
    /// <summary>Étape 6 : titre valable pour la zone de montée.</summary>
    public const string ContractValid = "CONTRACT_VALID";
    /// <summary>Étape 7 : correspondance dans la fenêtre.</summary>
    public const string Transfer = "TRANSFER";
    /// <summary>Étape 8 : aucun tarif pour la zone, le type de ligne et le profil.</summary>
    public const string FareNotFound = "FARE_NOT_FOUND";
    /// <summary>Étape 8 : porte-monnaie débité du tarif.</summary>
    public const string WalletDebited = "WALLET_DEBITED";
    /// <summary>Étape 9 : solde insuffisant.</summary>
    public const string InsufficientFunds = "INSUFFICIENT_FUNDS";
}
