import 'package:janus_core/janus_core.dart';

import 'pass.dart';
import 'traveller.dart';

/// Tout ce que le voyageur lit de lui-même, et la déclaration qui bloque sa carte.
class TravellerRepository {
  TravellerRepository({
    required this._api,
    required DocumentStore store,
    required ServerClock clock,
    required String? Function() owner,
  }) : _cards = CachedReading(
         store: store,
         clock: clock,
         owner: owner,
         name: 'cards',
         fetch: () => _api.get('/api/traveller/cards'),
         read: MyCards.read,
       ),
       _trips = CachedReading(
         store: store,
         clock: clock,
         owner: owner,
         name: 'trips',
         fetch: () => _api.get('/api/traveller/trips'),
         read: (body) => Json.from(body).list('trips', Trip.read),
       ),
       _network = CachedReading(
         store: store,
         clock: clock,
         owner: owner,
         name: 'network',
         fetch: () => _api.get('/api/traveller/network'),
         read: TravelNetwork.read,
       ),
       _passes = CachedReading(
         store: store,
         clock: clock,
         owner: owner,
         name: 'passes',
         fetch: () => _api.get('/api/traveller/passes'),
         read: (body) => Json.listOf(body, DigitalPass.read),
       );

  final JanusApi _api;
  final CachedReading<MyCards> _cards;
  final CachedReading<List<Trip>> _trips;
  final CachedReading<TravelNetwork> _network;
  final CachedReading<List<DigitalPass>> _passes;

  Future<Dated<MyCards>> cards() => _cards.load();
  Future<Dated<List<Trip>>> trips() => _trips.load();
  Future<Dated<TravelNetwork>> network() => _network.load();
  Future<Dated<List<DigitalPass>>> passes() => _passes.load();

  Future<Dated<MyCards>?> savedCards() => _cards.saved();
  Future<Dated<List<Trip>>?> savedTrips() => _trips.saved();
  Future<Dated<TravelNetwork>?> savedNetwork() => _network.saved();
  Future<Dated<List<DigitalPass>>?> savedPasses() => _passes.saved();

  /// Bloque une carte pour toujours.
  ///
  /// Rien n'est mis en attente : sans réponse, personne ne sait si la carte est bloquée, et l'écran le dit. [requestId] est gardé d'un
  /// essai à l'autre, pour qu'une réponse perdue ne compte pas deux fois. Une carte déjà déclarée est une carte bloquée : c'est ce que
  /// la personne voulait.
  Future<void> declareLoss(TravelCard card, LossReason reason, String requestId) async {
    try {
      await _api.post('/api/traveller/loss-declarations', {
        'cardUid': card.uid,
        'reason': reason.code,
        'requestId': requestId,
      });
    } on Refused catch (refusal) {
      if (refusal.code != 'card_already_declared') {
        rethrow;
      }
    }
  }
}
