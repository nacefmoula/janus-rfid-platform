using Janus.Api.Features.Cards;

namespace Janus.Api.Features.Travellers;

/// <summary>Carte du voyageur connecté.</summary>
/// <param name="CardUid">Carte.</param>
/// <param name="State">État (<c>USABLE</c>, <c>BLOCKED</c>, <c>LOST</c> ou <c>STOLEN</c>).</param>
/// <param name="DeclaredAt">Heure de la déclaration de perte ou de vol.</param>
/// <param name="ReplacedBy">Nouvelle carte, si elle est déjà faite.</param>
/// <param name="ProfileCode">Tarif de la carte.</param>
/// <param name="ProfileName">Nom du tarif.</param>
/// <param name="ProfileNature">Famille du tarif : elle choisit le dessin de la carte.</param>
/// <param name="ProfileLastServiceDay">Dernier jour du tarif réduit ; null s'il ne finit pas.</param>
/// <param name="CardLastServiceDay">Dernier jour de la carte.</param>
/// <param name="Contracts">Abonnements.</param>
public sealed record TravellerCard(
    string CardUid, string State, DateTimeOffset? DeclaredAt, string? ReplacedBy, string? ProfileCode, string? ProfileName, string? ProfileNature,
    DateOnly? ProfileLastServiceDay, DateOnly? CardLastServiceDay, IReadOnlyList<CardContractView> Contracts);

/// <summary>Les cartes du voyageur, la plus récente d'abord.</summary>
public sealed record TravellerCardsResponse(DateOnly ServiceDay, string? FirstName, IReadOnlyList<TravellerCard> Cards);

/// <summary>Perte ou vol déclaré par le voyageur : le numéro de sa carte est dans le corps, jamais dans l'adresse.</summary>
public sealed record TravellerLossRequest(string? CardUid, string? Reason, Guid RequestId);

/// <summary>Trajet accepté par une borne.</summary>
public sealed record TravellerTrip(DateTimeOffset At, DateOnly ServiceDay, string LineCode, string SectionCode, string CardEnd);

/// <summary>Derniers trajets reçus.</summary>
public sealed record TravellerTripsResponse(DateTimeOffset AsOf, IReadOnlyList<TravellerTrip> Trips);

/// <summary>Arrêt d'une ligne.</summary>
public sealed record TravellerStop(string Code, string Name);

/// <summary>Ligne en service.</summary>
public sealed record TravellerLine(string Code, string Name, string Mode, string Color, IReadOnlyList<TravellerStop> Stops);

/// <summary>Jour férié à venir.</summary>
public sealed record TravellerHoliday(DateOnly Day, string Name);

/// <summary>Le réseau vu par un voyageur : aucun prix, aucun nom d'agent.</summary>
public sealed record TravellerNetworkResponse(DateOnly ServiceDay, IReadOnlyList<TravellerLine> Lines, TravellerHoliday? NextHoliday);

/// <summary>Accès du voyageur, remis une seule fois.</summary>
/// <param name="Login">Identifiant, sans donnée personnelle.</param>
/// <param name="TemporaryPassword">Mot de passe provisoire, à changer à la première connexion.</param>
public sealed record TravellerAccessResult(string Login, string TemporaryPassword);
