import 'package:flutter/services.dart';
import 'package:flutter_local_notifications/flutter_local_notifications.dart';
import 'package:local_auth/local_auth.dart';
import 'package:timezone/timezone.dart' as tz;

/// Réponse à « est-ce bien vous ? ».
enum PresenceAnswer {
  confirmed,

  /// La personne a renoncé, ou n'a pas été reconnue.
  refused,

  /// Le téléphone n'a ni empreinte ni code : il ne peut pas répondre.
  unavailable,
}

/// Demande l'empreinte, le visage ou le code du téléphone.
abstract interface class Presence {
  Future<PresenceAnswer> confirm(String reason);
}

class PhonePresence implements Presence {
  PhonePresence([LocalAuthentication? auth]) : _auth = auth ?? LocalAuthentication();

  final LocalAuthentication _auth;

  @override
  Future<PresenceAnswer> confirm(String reason) async {
    try {
      if (!await _auth.isDeviceSupported()) {
        return PresenceAnswer.unavailable;
      }
      return await _auth.authenticate(localizedReason: reason, persistAcrossBackgrounding: true)
          ? PresenceAnswer.confirmed
          : PresenceAnswer.refused;
    } on LocalAuthException catch (error) {
      return switch (error.code) {
        // Le téléphone ne sait pas demander : la personne donnera son mot de passe. Elle doit toujours pouvoir bloquer sa carte.
        LocalAuthExceptionCode.noCredentialsSet ||
        LocalAuthExceptionCode.noBiometricHardware ||
        LocalAuthExceptionCode.noBiometricsEnrolled ||
        LocalAuthExceptionCode.uiUnavailable ||
        LocalAuthExceptionCode.temporaryLockout ||
        LocalAuthExceptionCode.biometricLockout ||
        LocalAuthExceptionCode.biometricHardwareTemporarilyUnavailable ||
        LocalAuthExceptionCode.deviceError ||
        LocalAuthExceptionCode.unknownError => PresenceAnswer.unavailable,
        _ => PresenceAnswer.refused,
      };
    } on PlatformException {
      return PresenceAnswer.unavailable;
    }
  }
}

/// Notification prête à être montrée.
typedef NoticeText = ({DateTime at, String title, String body});

/// Rappels montrés par le téléphone, sans serveur de messages : rien ne part vers un tiers.
///
/// Ce n'est qu'un confort : aucune de ces demandes ne lève d'erreur, et aucune ne retient la lecture d'une carte ni un départ.
abstract interface class Notifier {
  /// Demande la permission ; faux si la personne refuse.
  Future<bool> allow();

  /// La permission est encore là : elle se retire à tout moment dans les réglages d'Android.
  Future<bool> isAllowed();

  /// Remplace tous les rappels prévus.
  Future<void> plan(List<NoticeText> notices, {required String channelName});

  /// Retire tous les rappels prévus.
  Future<void> clear();
}

class PhoneNotifier implements Notifier {
  PhoneNotifier({FlutterLocalNotificationsPlugin? plugin, this._phoneNow = DateTime.now})
    : _plugin = plugin ?? FlutterLocalNotificationsPlugin();

  final FlutterLocalNotificationsPlugin _plugin;

  /// Les réveils d'Android suivent l'horloge du téléphone, pas celle du serveur.
  final DateTime Function() _phoneNow;
  bool _ready = false;

  AndroidFlutterLocalNotificationsPlugin? get _android =>
      _plugin.resolvePlatformSpecificImplementation<AndroidFlutterLocalNotificationsPlugin>();

  /// Exécute [work] une fois le greffon ouvert ; [otherwise] si Android refuse. Un échec se retente à la demande suivante.
  Future<T> _try<T>(T otherwise, Future<T> Function() work) async {
    try {
      if (!_ready) {
        await _plugin.initialize(
          settings: const InitializationSettings(android: AndroidInitializationSettings('@drawable/ic_notification')),
        );
        _ready = true;
      }
      return await work();
    } on PlatformException {
      return otherwise;
    } on MissingPluginException {
      return otherwise;
    } on ArgumentError {
      return otherwise;
    }
  }

  @override
  Future<bool> allow() => _try(false, () async => await _android?.requestNotificationsPermission() ?? false);

  @override
  Future<bool> isAllowed() => _try(false, () async => await _android?.areNotificationsEnabled() ?? false);

  @override
  Future<void> clear() => _try(null, _plugin.cancelAll);

  @override
  Future<void> plan(List<NoticeText> notices, {required String channelName}) => _try(null, () async {
    await _plugin.cancelAll();
    for (final (index, notice) in notices.indexed) {
      // Une horloge en avance a déjà dépassé cette heure : Android refuserait, et les rappels suivants avec.
      if (!notice.at.isAfter(_phoneNow().add(const Duration(minutes: 1)))) {
        continue;
      }
      await _plugin.zonedSchedule(
        id: index,
        title: notice.title,
        body: notice.body,
        scheduledDate: tz.TZDateTime.from(notice.at, tz.UTC),
        notificationDetails: NotificationDetails(
          android: AndroidNotificationDetails('rappels', channelName, visibility: NotificationVisibility.private),
        ),
        // Une heure à peu près juste suffit : pas de permission d'alarme exacte.
        androidScheduleMode: AndroidScheduleMode.inexactAllowWhileIdle,
      );
    }
  });
}
