namespace Janus.Api.Features.Travellers;

/// <summary>Carte du voyageur connecté.</summary>
/// <param name="CardUid">Carte.</param>
/// <param name="State">État (<c>USABLE</c>, <c>BLOCKED</c>, <c>LOST</c> ou <c>STOLEN</c>).</param>
/// <param name="DeclaredAt">Heure de la déclaration de perte ou de vol.</param>
/// <param name="ReplacedBy">Nouvelle carte, si elle est déjà faite.</param>
/// <param name="ProfileCode">Tarif de la carte.</param>
/// <param name="ProfileName">Nom du tarif.</param>
/// <param name="ProfileArabicName">Nom arabe du tarif ; null s'il manque.</param>
/// <param name="ProfileNature">Famille du tarif : elle choisit le dessin de la carte.</param>
/// <param name="ProfileLastServiceDay">Dernier jour du tarif réduit ; null s'il ne finit pas.</param>
/// <param name="CardLastServiceDay">Dernier jour de la carte.</param>
/// <param name="Contracts">Abonnements.</param>
public sealed record TravellerCard(
    string CardUid, string State, DateTimeOffset? DeclaredAt, string? ReplacedBy, string? ProfileCode, string? ProfileName, string? ProfileArabicName, string? ProfileNature,
    DateOnly? ProfileLastServiceDay, DateOnly? CardLastServiceDay, IReadOnlyList<TravellerContract> Contracts);

/// <summary>Abonnement d'une carte, avec son nom dans les deux langues.</summary>
public sealed record TravellerContract(
    int Slot, string ProductCode, string ProductName, string? ProductArabicName, string Variant, bool WholeNetwork, IReadOnlyList<string> Lines,
    DateOnly FirstServiceDay, DateOnly LastServiceDay);

/// <summary>Les cartes du voyageur, la plus récente d'abord.</summary>
public sealed record TravellerCardsResponse(DateOnly ServiceDay, string? FirstName, IReadOnlyList<TravellerCard> Cards);

/// <summary>Perte ou vol déclaré par le voyageur : le numéro de sa carte est dans le corps, jamais dans l'adresse.</summary>
public sealed record TravellerLossRequest(string? CardUid, string? Reason, Guid RequestId);

/// <summary>Trajet accepté par une borne.</summary>
public sealed record TravellerTrip(DateTimeOffset At, DateOnly ServiceDay, string LineCode, string SectionCode, string CardEnd);

/// <summary>Derniers trajets reçus.</summary>
/// <param name="AsOf">Heure de la réponse.</param>
/// <param name="Since">Début de ce qui est montré, après une remise d'accès au guichet ; null si rien n'est caché.</param>
/// <param name="Trips">Trajets, le plus récent d'abord.</param>
public sealed record TravellerTripsResponse(DateTimeOffset AsOf, DateTimeOffset? Since, IReadOnlyList<TravellerTrip> Trips);

/// <summary>Perte enregistrée. Le plan de remplacement, avec ses numéros internes, reste au guichet.</summary>
public sealed record TravellerLossResult(string Reason, DateTimeOffset DeclaredAt, DateOnly ServiceDay);

/// <summary>Demande d'un accès pour un client.</summary>
/// <param name="Reason">Motif (<see cref="AccessReasons"/>).</param>
public sealed record TravellerAccessRequest(string? Reason);

/// <summary>Motifs d'une remise d'accès.</summary>
public static class AccessReasons
{
    /// <summary>Premier accès de ce client.</summary>
    public const string FirstAccess = "FIRST_ACCESS";
    /// <summary>Mot de passe oublié.</summary>
    public const string ForgottenPassword = "FORGOTTEN_PASSWORD";
    /// <summary>Téléphone perdu, volé ou changé.</summary>
    public const string PhoneChanged = "PHONE_CHANGED";
    /// <summary>Toutes les valeurs.</summary>
    public static IReadOnlyList<string> All { get; } = [FirstAccess, ForgottenPassword, PhoneChanged];
}

/// <summary>Accès du voyageur, remis une seule fois.</summary>
/// <param name="Login">Identifiant, sans donnée personnelle.</param>
/// <param name="TemporaryPassword">Mot de passe provisoire, à changer à la première connexion.</param>
public sealed record TravellerAccessResult(string Login, string TemporaryPassword);
