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
        LocalAuthExceptionCode.noCredentialsSet || LocalAuthExceptionCode.uiUnavailable => PresenceAnswer.unavailable,
        _ => PresenceAnswer.refused,
      };
    } on PlatformException {
      return PresenceAnswer.refused;
    }
  }
}

/// Notification prête à être montrée.
typedef NoticeText = ({DateTime at, String title, String body});

/// Rappels montrés par le téléphone, sans serveur de messages : rien ne part vers un tiers.
abstract interface class Notifier {
  /// Demande la permission ; faux si la personne refuse.
  Future<bool> allow();

  /// Remplace tous les rappels prévus.
  Future<void> plan(List<NoticeText> notices, {required String channelName});

  /// Retire tous les rappels prévus.
  Future<void> clear();
}

class PhoneNotifier implements Notifier {
  PhoneNotifier([FlutterLocalNotificationsPlugin? plugin]) : _plugin = plugin ?? FlutterLocalNotificationsPlugin();

  final FlutterLocalNotificationsPlugin _plugin;
  Future<void>? _ready;

  Future<void> _open() => _ready ??= _plugin.initialize(
    settings: const InitializationSettings(android: AndroidInitializationSettings('@drawable/ic_notification')),
  );

  @override
  Future<bool> allow() async {
    await _open();
    final android = _plugin.resolvePlatformSpecificImplementation<AndroidFlutterLocalNotificationsPlugin>();
    return await android?.requestNotificationsPermission() ?? false;
  }

  @override
  Future<void> clear() async {
    await _open();
    await _plugin.cancelAll();
  }

  @override
  Future<void> plan(List<NoticeText> notices, {required String channelName}) async {
    await clear();
    for (final (index, notice) in notices.indexed) {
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
  }
}
