import 'package:janus_core/janus_core.dart';

/// Titre numérique du voyageur : un abonnement acheté en ligne, montré sur le téléphone à la place d'une carte (ADR-017).
final class DigitalPass {
  const DigitalPass({
    required this.id,
    required this.productName,
    required this.firstDay,
    required this.lastDay,
    required this.blocked,
    required this.mustTake,
    required this.keyId,
    this.arabicName,
  });

  factory DigitalPass.read(Json json) => DigitalPass(
    id: json.integer('id'),
    productName: json.text('productName'),
    arabicName: json.textOrNull('productArabicName'),
    firstDay: json.day('firstServiceDay'),
    lastDay: json.day('lastServiceDay'),
    blocked: json.flag('blocked'),
    mustTake: json.flag('mustTake'),
    keyId: json.text('keyId'),
  );

  final int id;
  final String productName;
  final String? arabicName;
  final Day firstDay;
  final Day lastDay;
  final bool blocked;

  /// Sur un autre téléphone, ou retiré de celui-ci : il n'y vient que si la personne le demande.
  final bool mustTake;

  /// Clé du serveur en service.
  final String keyId;

  String nameIn(String language) => language == 'ar' ? arabicName ?? productName : productName;

  bool isOver(Day today) => lastDay < today;
}

/// Titre signé par le serveur pour ce téléphone, sa fin de validité, et la clé du serveur qui l'a signé.
typedef SignedTicket = ({String text, DateTime at, DateTime expiresAt, String keyId});

/// Garde les titres signés dans la mémoire scellée du téléphone, et les renouvelle quand le réseau est là.
class PassWallet {
  PassWallet({required this._api, required this._store, required this._clock, required this._key});

  /// Un titre reçu depuis plus longtemps se renouvelle dès qu'il y a du réseau : deux jours sans réseau restent possibles.
  static const Duration renewAfter = Duration(hours: 6);
  static const String _document = 'pass-tickets';

  final JanusApi _api;
  final DocumentStore _store;
  final ServerClock _clock;
  final DeviceKey _key;
  Map<int, SignedTicket>? _tickets;

  /// Titre signé de cet abonnement ; null s'il n'est pas encore arrivé, ou s'il est trop vieux pour être accepté.
  Future<SignedTicket?> ticketOf(int passId) async {
    final ticket = (await _all())[passId];
    return ticket != null && ticket.expiresAt.isAfter(_clock.now()) ? ticket : null;
  }

  /// Code à montrer maintenant ; null sans titre valable.
  Future<String?> codeOf(int passId) async => switch (await ticketOf(passId)) {
    final ticket? => presentPass(ticket.text, _clock.now(), _key),
    null => null,
  };

  /// Prépare les titres de ce téléphone. Un titre déjà sur un autre téléphone n'y est jamais pris sans le demander.
  Future<void> keepReady(List<DigitalPass> passes, Day today) async {
    final tickets = await _all();
    final useful = {
      for (final pass in passes)
        if (!pass.blocked && !pass.isOver(today) && !pass.mustTake) pass.id: pass.keyId,
    };
    if (tickets.keys.any((id) => !useful.containsKey(id))) {
      tickets.removeWhere((id, _) => !useful.containsKey(id));
      await _write();
    }
    for (final MapEntry(key: id, value: keyId) in useful.entries) {
      final known = tickets[id];
      // Une clé du serveur remplacée : l'ancien titre passerait bientôt pour un faux.
      if (known == null || known.keyId != keyId || _clock.now().difference(known.at).abs() > renewAfter) {
        try {
          await install(id);
        } on Refused {
          // Un titre refusé ne prive pas les autres de leur renouvellement.
        }
      }
    }
  }

  /// Demande le titre pour ce téléphone. S'il était sur un autre, l'autre ne vaut plus rien.
  Future<void> install(int passId, {bool take = false}) async {
    final json = Json.from(await _api.post('/api/traveller/passes/$passId/phone${take ? '?take=true' : ''}'));
    (await _all())[passId] = (
      text: json.text('ticket'),
      at: _clock.now(),
      expiresAt: json.instant('expiresAt'),
      keyId: json.text('keyId'),
    );
    await _write();
  }

  /// La personne s'en va : la mémoire du téléphone est vidée par la session, il ne reste que celle-ci.
  void forget() => _tickets = null;

  Future<Map<int, SignedTicket>> _all() async {
    if (_tickets case final known?) {
      return known;
    }
    try {
      if (await _store.readJson(_document) case final Object saved?) {
        final read = Json.from(saved).list(
          'tickets',
          (item) => (
            item.integer('passId'),
            (
              text: item.text('text'),
              at: item.instant('at'),
              expiresAt: item.instant('expiresAt'),
              keyId: item.text('keyId'),
            ),
          ),
        );
        return _tickets = {for (final (id, ticket) in read) id: ticket};
      }
    } on Unreadable {
      await _store.delete(_document);
    }
    return _tickets = {};
  }

  Future<void> _write() => _store.writeJson(_document, {
    'tickets': [
      for (final MapEntry(key: id, value: ticket) in _tickets!.entries)
        {
          'passId': id,
          'text': ticket.text,
          'at': ticket.at.toIso8601String(),
          'expiresAt': ticket.expiresAt.toIso8601String(),
          'keyId': ticket.keyId,
        },
    ],
  });
}

/// Ce que devient une montée notée par le voyageur.
enum BoardingOutcome {
  recorded,

  /// Gardée dans le téléphone : elle partira avec le réseau.
  waiting,
  unknownVehicle,
  refused;

  static BoardingOutcome of(OutboxItem item) => switch (item) {
    OutboxItem(state: SendState.waiting) => waiting,
    OutboxItem(state: SendState.sent, result: {'results': [{'result': final Object result}, ...]}) => switch (result) {
      'RECORDED' || 'DUPLICATE' => recorded,
      'UNKNOWN_VEHICLE' => unknownVehicle,
      _ => refused,
    },
    _ => refused,
  };
}
