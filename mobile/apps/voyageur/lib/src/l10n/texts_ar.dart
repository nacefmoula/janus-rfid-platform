// ignore: unused_import
import 'package:intl/intl.dart' as intl;

import 'texts.dart';

// ignore_for_file: type=lint

/// The translations for Arabic (`ar`).
class TextsAr extends Texts {
  TextsAr([String locale = 'ar']) : super(locale);

  @override
  String get appName => 'Janus Voyageur';

  @override
  String get tabCard => 'بطاقتي';

  @override
  String get tabTrips => 'رحلاتي';

  @override
  String get tabLines => 'الخطوط';

  @override
  String get tabReminders => 'التذكيرات';

  @override
  String get account => 'حسابي';

  @override
  String get language => 'اللغة';

  @override
  String get french => 'Français';

  @override
  String get arabic => 'العربية';

  @override
  String get helloAnyone => 'مرحبا';

  @override
  String get cardFlip => 'اقلب البطاقة';

  @override
  String get cardNumber => 'الرقم';

  @override
  String get cardPersonal => 'بطاقة شخصية: لا تُعار.';

  @override
  String get cardNone => 'لا توجد بطاقة باسمك. يمكن لأي شبّاك إصدار واحدة لك.';

  @override
  String get cardLostTitle => 'البطاقة محظورة نهائيا';

  @override
  String get cardLostText => 'توجّه إلى شبّاك ومعك وثيقة هوية: ستُنقل اشتراكاتك إلى بطاقة جديدة.';

  @override
  String get cardReplaced => 'بطاقتك الجديدة جاهزة.';

  @override
  String get cardStoppedTitle => 'بطاقتك موقوفة';

  @override
  String get cardStoppedText => 'اسأل عن السبب في أحد الشبابيك: يمكن إعادة تشغيلها.';

  @override
  String get contractNoneTitle => 'لا يوجد اشتراك سارٍ';

  @override
  String get contractNoneText => 'يُباع في الشبّاك، مع بطاقتك.';

  @override
  String get contracts => 'اشتراكاتي';

  @override
  String get wholeNetwork => 'كل الشبكة';

  @override
  String get otherCards => 'بطاقاتي الأخرى';

  @override
  String get stateUsable => 'قيد الاستعمال';

  @override
  String get stateStopped => 'موقوفة';

  @override
  String get stateLost => 'محظورة نهائيا';

  @override
  String get lossOpen => 'أضعت بطاقتي';

  @override
  String get lossTitle => 'حظر بطاقتك؟';

  @override
  String get lossText => 'هذا نهائي: لن تعمل البطاقة حتى لو وجدتها. ستُنقل اشتراكاتك إلى بطاقة جديدة في الشبّاك.';

  @override
  String get lossWhy => 'بطاقتك';

  @override
  String get lossLost => 'ضائعة';

  @override
  String get lossStolen => 'مسروقة';

  @override
  String get lossConfirm => 'احظر بطاقتي';

  @override
  String get lossBusy => 'جارٍ الحظر…';

  @override
  String get cancel => 'إلغاء';

  @override
  String get lossReason => 'أكّد أنك صاحب الهاتف قبل حظر البطاقة.';

  @override
  String get lossRefused => 'لم يتم التعرّف عليك: لم تُحظر البطاقة.';

  @override
  String get lossPassword => 'لا يوجد في هذا الهاتف بصمة ولا رمز. أدخل كلمة سر جانوس.';

  @override
  String get lossOffline => 'لا رد من الخادم: لم تُحظر بطاقتك بعد. أعد المحاولة أو اتصل بأحد الشبابيك.';

  @override
  String get lossDone => 'تم حظر بطاقتك. لا يمكن لأحد استعمالها.';

  @override
  String get tripsTitle => 'رحلاتي';

  @override
  String get tripsNone => 'لا توجد رحلات مسجّلة لبطاقاتك.';

  @override
  String get linesTitle => 'الخطوط';

  @override
  String get modeMetro => 'مترو';

  @override
  String get modeTgm => 'قطار TGM';

  @override
  String get modeBus => 'حافلة';

  @override
  String get linesAll => 'عرض كل الشبكة';

  @override
  String get remindersTitle => 'التذكيرات';

  @override
  String get remindersNone => 'لا شيء مطلوب الآن.';

  @override
  String get notifyTitle => 'ذكّرني على هذا الهاتف';

  @override
  String get notifyText =>
      'قبل ثلاثة أيام من نهاية اشتراكك، ثم في اليوم الأخير. التذكير يُعدّ هنا ولا يُرسل شيء إلى الخارج.';

  @override
  String get notifyRefused => 'يمنع أندرويد إشعارات Janus. اسمح بها في إعدادات الهاتف.';

  @override
  String get cardEndsTitle => 'بطاقتك تقترب من نهاية صلاحيتها';

  @override
  String get accessScan => 'امسح رمز الدخول المسلّم في الشبّاك';

  @override
  String get accessHint => 'ضع الرمز المكتوب على ورقة الشبّاك داخل الإطار.';

  @override
  String get accessWrong => 'هذا الرمز ليس رمز دخول Janus.';

  @override
  String get accessNoCamera => 'الكاميرا غير متاحة. انسخ المعرّف وكلمة السر من الورقة.';

  @override
  String get accessHelp => 'ليس لديك دخول بعد؟ يسلّمك الشبّاك واحدا مع بطاقتك ووثيقة هوية.';

  @override
  String get today => 'اليوم';

  @override
  String hello(String name) {
    return 'مرحبا $name';
  }

  @override
  String cardEnd(String end) {
    return 'بطاقة … $end';
  }

  @override
  String cardUntil(String day) {
    return 'صالحة إلى $day';
  }

  @override
  String daysLeft(int count) {
    String _temp0 = intl.Intl.pluralLogic(
      count,
      locale: localeName,
      other: 'يوما متبقيا',
      few: 'أيام متبقية',
      two: 'يومان متبقيان',
      one: 'اليوم الأخير',
    );
    return '$_temp0';
  }

  @override
  String until(String day) {
    return 'إلى $day بما فيه';
  }

  @override
  String untilShort(String day) {
    return 'إلى $day';
  }

  @override
  String from(String day) {
    return 'يبدأ يوم $day';
  }

  @override
  String ended(String day) {
    return 'انتهى يوم $day';
  }

  @override
  String remindersWaiting(int count) {
    String _temp0 = intl.Intl.pluralLogic(
      count,
      locale: localeName,
      other: 'لديك $count تذكيرا',
      few: 'لديك $count تذكيرات',
      two: 'لديك تذكيران',
      one: 'لديك تذكير',
    );
    return '$_temp0';
  }

  @override
  String tripsAsOf(String time) {
    return 'محدّث على الساعة $time. ترسل الأجهزة المرور على دفعات: قد تنقص رحلة حديثة.';
  }

  @override
  String stops(int count) {
    String _temp0 = intl.Intl.pluralLogic(
      count,
      locale: localeName,
      other: '$count محطة',
      few: '$count محطات',
      two: 'محطتان',
      one: 'محطة واحدة',
    );
    return '$_temp0';
  }

  @override
  String nextHoliday(String name, String day) {
    return 'العطلة القادمة: $name، $day.';
  }

  @override
  String dataAt(String day, String time) {
    return 'دون شبكة: بيانات يوم $day على الساعة $time.';
  }

  @override
  String contractEndsTitle(int left) {
    String _temp0 = intl.Intl.pluralLogic(
      left,
      locale: localeName,
      other: 'اشتراكك ينتهي بعد $left يوما',
      few: 'اشتراكك ينتهي بعد $left أيام',
      two: 'اشتراكك ينتهي بعد يومين',
      one: 'اشتراكك ينتهي غدا',
      zero: 'اشتراكك ينتهي اليوم',
    );
    return '$_temp0';
  }

  @override
  String contractEndsText(String name, String day) {
    return '$name، إلى $day بما فيه. يُباع الاشتراك التالي في الشبّاك.';
  }

  @override
  String fareEndsTitle(int left) {
    String _temp0 = intl.Intl.pluralLogic(
      left,
      locale: localeName,
      other: 'تعريفتك المخفّضة تنتهي بعد $left يوما',
      few: 'تعريفتك المخفّضة تنتهي بعد $left أيام',
      two: 'تعريفتك المخفّضة تنتهي بعد يومين',
      one: 'تعريفتك المخفّضة تنتهي غدا',
      zero: 'تعريفتك المخفّضة تنتهي اليوم',
    );
    return '$_temp0';
  }

  @override
  String get fareEndedTitle => 'انتهت تعريفتك المخفّضة';

  @override
  String fareEndsText(String name, String day) {
    return 'تعريفة $name، إلى $day. أحضر وثيقة جديدة إلى الشبّاك.';
  }

  @override
  String cardEndsText(String day) {
    return 'تعمل إلى $day. سيستبدلها الشبّاك.';
  }

  @override
  String holidayTitle(int left) {
    String _temp0 = intl.Intl.pluralLogic(
      left,
      locale: localeName,
      other: 'عطلة رسمية بعد $left يوما',
      few: 'عطلة رسمية بعد $left أيام',
      two: 'عطلة رسمية بعد يومين',
      one: 'عطلة رسمية غدا',
      zero: 'عطلة رسمية اليوم',
    );
    return '$_temp0';
  }

  @override
  String holidayText(String name, String day) {
    return '$name، $day.';
  }

  @override
  String lostOn(String day, String time) {
    return 'أُعلن عنها يوم $day على الساعة $time.';
  }

  @override
  String modeAndStops(String mode, String stops) {
    return '$mode، $stops';
  }
}
