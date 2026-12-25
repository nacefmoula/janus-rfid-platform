import 'package:janus_core/janus_core.dart';

/// Titre numérique du voyageur : un abonnement acheté en ligne, montré sur le téléphone à la place d'une carte (ADR-017).
final class DigitalPass {
  const DigitalPass({
    required this.id,
    required this.productName,
    required this.firstDay,
    required this.lastDay,
    required this.blocked,
    required this.onThisPhone,
    this.arabicName,
    this.phoneSince,
  });

  factory DigitalPass.read(Json json) => DigitalPass(
    id: json.integer('id'),
    productName: json.text('productName'),
    arabicName: json.textOrNull('productArabicName'),
    firstDay: json.day('firstServiceDay'),
    lastDay: json.day('lastServiceDay'),
    blocked: json.flag('blocked'),
    onThisPhone: json.flag('onThisPhone'),
    phoneSince: json.instantOrNull('phoneSince'),
  );

  final int id;
  final String productName;
  final String? arabicName;
  final Day firstDay;
  final Day lastDay;
  final bool blocked;
  final bool onThisPhone;

  /// Depuis quand un téléphone le porte ; null si aucun.
  final DateTime? phoneSince;

  /// Sur un autre téléphone : le reprendre se demande, car l'autre ne marchera plus.
  bool get isElsewhere => phoneSince != null && !onThisPhone;

  String nameIn(String language) => language == 'ar' ? arabicName ?? productName : productName;

  bool isOver(Day today) => lastDay < today;
  bool runsOn(Day day) => !(day < firstDay) && !(day > lastDay);
}

/// Titre signé par le serveur pour ce téléphone, et sa fin de validité.
typedef SignedTicket = ({String text, DateTime at, DateTime expiresAt});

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
        if (!pass.blocked && !pass.isOver(today) && !pass.isElsewhere) pass.id,
    };
    if (tickets.keys.any((id) => !useful.contains(id))) {
      tickets.removeWhere((id, _) => !useful.contains(id));
      await _write();
    }
    for (final id in useful) {
      final known = tickets[id];
      if (known == null || _clock.now().difference(known.at).abs() > renewAfter) {
        await install(id);
      }
    }
  }

  /// Demande le titre pour ce téléphone. S'il était sur un autre, l'autre ne vaut plus rien.
  Future<void> install(int passId) async {
    final json = Json.from(await _api.post('/api/traveller/passes/$passId/phone'));
    (await _all())[passId] = (text: json.text('ticket'), at: _clock.now(), expiresAt: json.instant('expiresAt'));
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
            (text: item.text('text'), at: item.instant('at'), expiresAt: item.instant('expiresAt')),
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
