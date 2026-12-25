// ignore: unused_import
import 'package:intl/intl.dart' as intl;

import 'texts.dart';

// ignore_for_file: type=lint

/// The translations for Arabic (`ar`).
class TextsAr extends Texts {
  TextsAr([String locale = 'ar']) : super(locale);

  @override
  String get appName => 'Janus المسافر';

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
  String get helloAnyone => 'مرحبا';

  @override
  String get cardNumber => 'الرقم';

  @override
  String get cardPersonal => 'بطاقة اسمية: لا يمكن إعارتها.';

  @override
  String get cardNone =>
      'لا توجد بطاقة باسمك. يمكن للشبّاك أن يصنع لك واحدة. يمكنك أيضا الاشتراك على موقع Janus والتنقّل بهذا الهاتف.';

  @override
  String get cardLostTitle => 'البطاقة معطّلة نهائيا';

  @override
  String get cardLostText => 'توجّه إلى شبّاك ومعك وثيقة هوية: ستُنقل اشتراكاتك إلى بطاقة جديدة.';

  @override
  String get cardReplaced => 'بطاقتك الجديدة جاهزة.';

  @override
  String get cardStoppedTitle => 'بطاقتك موقوفة مؤقتا';

  @override
  String get cardStoppedText => 'اسأل عن السبب في أحد الشبابيك: يمكن إعادة تفعيلها.';

  @override
  String get contractNoneTitle => 'لا يوجد اشتراك سارٍ';

  @override
  String get contractNoneText => 'اشترِ اشتراكا من الشبّاك ومعك بطاقتك.';

  @override
  String get contracts => 'اشتراكاتي';

  @override
  String get wholeNetwork => 'كامل الشبكة';

  @override
  String get otherCards => 'بطاقاتي الأخرى';

  @override
  String get stateUsable => 'صالحة';

  @override
  String get stateStopped => 'موقوفة مؤقتا';

  @override
  String get stateLost => 'معطّلة نهائيا';

  @override
  String get lossOpen => 'أضعت بطاقتي';

  @override
  String get lossTitle => 'تعطيل بطاقتك نهائيا؟';

  @override
  String get lossText => 'هذا نهائي: لن تعمل البطاقة حتى لو وجدتها. ستُنقل اشتراكاتك إلى بطاقة جديدة في الشبّاك.';

  @override
  String get lossWhy => 'ماذا حدث لبطاقتك؟';

  @override
  String get lossLost => 'ضاعت';

  @override
  String get lossStolen => 'سُرقت';

  @override
  String get lossConfirm => 'عطّل بطاقتي';

  @override
  String get lossBusy => 'جارٍ التعطيل…';

  @override
  String get cancel => 'إلغاء';

  @override
  String get lossReason => 'أكّد هويتك قبل تعطيل البطاقة.';

  @override
  String get lossRefused => 'لم يتم التعرّف عليك: لم تُعطَّل البطاقة.';

  @override
  String get lossPassword => 'لا يستطيع هذا الهاتف التأكد من هويتك. أدخل كلمة سر Janus.';

  @override
  String get lossDone => 'تم تعطيل بطاقتك. لا يمكن لأحد استعمالها.';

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
  String get linesAll => 'عرض كامل الشبكة';

  @override
  String get remindersTitle => 'التذكيرات';

  @override
  String get remindersNone => 'لا شيء مطلوب الآن.';

  @override
  String get notifyTitle => 'ذكّرني على هذا الهاتف';

  @override
  String get notifyText =>
      'قبل ثلاثة أيام من نهاية اشتراكك، ثم في اليوم الأخير. وقبل ثلاثين يوما من نهاية التعريفة المخفّضة. يبقى التذكير على هاتفك فقط.';

  @override
  String get notifyRefused => 'يمنع أندرويد إشعارات Janus. اسمح بها في إعدادات الهاتف.';

  @override
  String get cardEndsTitle => 'بطاقتك تقترب من نهاية صلاحيتها';

  @override
  String get accessScan => 'صوّر الرمز الذي استلمته من الشبّاك';

  @override
  String get accessHint => 'ضع الرمز المطبوع على ورقة الشبّاك داخل الإطار.';

  @override
  String get accessWrong => 'هذا الرمز ليس رمز دخول Janus.';

  @override
  String get accessNoCamera => 'الكاميرا غير متاحة. انسخ المعرّف وكلمة السر من الورقة.';

  @override
  String get accessHelp => 'ليس لديك رمز بعد؟ اطلبه من الشبّاك ومعك بطاقتك ووثيقة هوية.';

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
    return 'صالحة إلى غاية $day';
  }

  @override
  String daysLeft(int count) {
    String _temp0 = intl.Intl.pluralLogic(count, locale: localeName, other: 'الأيام المتبقية', one: 'اليوم الأخير');
    return '$_temp0';
  }

  @override
  String until(String day) {
    return 'إلى نهاية يوم $day';
  }

  @override
  String untilShort(String day) {
    return 'إلى غاية $day';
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
      other: 'لديك $count تذكير',
      many: 'لديك $count تذكيرا',
      few: 'لديك $count تذكيرات',
      two: 'لديك تذكيران',
      one: 'لديك تذكير',
    );
    return '$_temp0';
  }

  @override
  String tripsAsOf(String time) {
    return 'آخر تحديث على الساعة $time. قد تظهر رحلاتك الأخيرة لاحقا.';
  }

  @override
  String stops(int count) {
    String _temp0 = intl.Intl.pluralLogic(
      count,
      locale: localeName,
      other: '$count محطة',
      many: '$count محطة',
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
    return 'لا يوجد اتصال. معلومات يوم $day على الساعة $time.';
  }

  @override
  String contractEndsTitle(int left, String day) {
    String _temp0 = intl.Intl.pluralLogic(
      left,
      locale: localeName,
      other: 'اشتراكك ينتهي يوم $day',
      one: 'اشتراكك ينتهي غدا',
      zero: 'اشتراكك ينتهي اليوم',
    );
    return '$_temp0';
  }

  @override
  String contractEndsText(String name, String day) {
    return 'اشتراك $name صالح إلى نهاية يوم $day. جدّده في الشبّاك.';
  }

  @override
  String fareEndsTitle(int left, String day) {
    String _temp0 = intl.Intl.pluralLogic(
      left,
      locale: localeName,
      other: 'تعريفتك المخفّضة تنتهي يوم $day',
      one: 'تعريفتك المخفّضة تنتهي غدا',
      zero: 'تعريفتك المخفّضة تنتهي اليوم',
    );
    return '$_temp0';
  }

  @override
  String get fareEndedTitle => 'انتهت تعريفتك المخفّضة';

  @override
  String fareEndsText(String name, String day) {
    return 'تعريفة $name صالحة إلى غاية $day. أحضر وثيقة إثبات جديدة إلى الشبّاك.';
  }

  @override
  String cardEndsText(String day) {
    return 'صالحة إلى غاية $day. استبدلها في الشبّاك.';
  }

  @override
  String holidayTitle(int left, String day) {
    String _temp0 = intl.Intl.pluralLogic(
      left,
      locale: localeName,
      other: 'عطلة رسمية يوم $day',
      one: 'عطلة رسمية غدا',
      zero: 'عطلة رسمية اليوم',
    );
    return '$_temp0';
  }

  @override
  String holidayText(String name) {
    return '$name. اشتراكات يوم الأحد صالحة أيضا في هذا اليوم.';
  }

  @override
  String lostOn(String day, String time) {
    return 'تم الإعلام بها يوم $day على الساعة $time.';
  }

  @override
  String modeAndStops(String mode, String stops) {
    return '$mode، $stops';
  }

  @override
  String get cardShowNumber => 'إظهار الرقم';

  @override
  String get cardShowFront => 'إظهار البطاقة';

  @override
  String contractLater(String day) {
    return 'يبدأ اشتراكك يوم $day.';
  }

  @override
  String get lossPasswordWrong => 'كلمة السر غير صحيحة. أعد المحاولة.';

  @override
  String get lossUsePassword => 'استعمال كلمة السر';

  @override
  String get lossUnknown => 'لا نعرف بعد هل تم تعطيل بطاقتك: لم يصل الرد. أعد المحاولة حالما تتوفر الشبكة.';

  @override
  String call(String number) {
    return 'اتصل بالرقم $number';
  }

  @override
  String get accessRefused =>
      'أندرويد لا يسمح لتطبيق Janus باستعمال الكاميرا. اسمح بها، أو انسخ المعرّف وكلمة السر من الورقة.';

  @override
  String get openSettings => 'فتح الإعدادات';

  @override
  String get forgotten => 'يسلّمك الشبّاك رمزا جديدا صالحا لمدة 72 ساعة.';

  @override
  String get suspended => 'الخدمة متوقفة حاليا. توجّه إلى أحد الشبابيك.';

  @override
  String get contractRenew => 'جدّده في الشبّاك.';

  @override
  String get fareRenew => 'أحضر وثيقة إثبات جديدة إلى الشبّاك.';

  @override
  String remindersCount(int count) {
    String _temp0 = intl.Intl.pluralLogic(
      count,
      locale: localeName,
      other: '$count تذكير',
      many: '$count تذكيرا',
      few: '$count تذكيرات',
      two: 'تذكيران',
      one: 'تذكير واحد',
    );
    return '$_temp0';
  }

  @override
  String get passTitle => 'تذكرتي';

  @override
  String get passShow => 'إظهار تذكرتي';

  @override
  String get passCode => 'رمز تذكرتك، أظهره للمراقب';

  @override
  String get passCodeHint => 'أظهر هذا الرمز للمراقب. يتغيّر وحده: صورة الشاشة لا تصلح.';

  @override
  String get passBlocked => 'هذه التذكرة معطّلة. اسأل عن السبب في الشبّاك.';

  @override
  String get passElsewhere => 'هذه التذكرة على هاتف آخر، أو سُحبت من هذا الهاتف.';

  @override
  String get passTake => 'استعمال هذا الهاتف';

  @override
  String get passTakeTitle => 'تثبيت التذكرة هنا؟';

  @override
  String get passTakeText => 'لن تعمل بعد ذلك على الهاتف الآخر. يمكنك تغيير الهاتف ثلاث مرات خلال ثلاثين يوما.';

  @override
  String get passTooMany => 'تغيّر هاتف هذه التذكرة مرات كثيرة. يمكن للشبّاك أن يطبعها لك.';

  @override
  String get passRenew => 'يجب تجديد تذكرتك. اربط الهاتف بالشبكة: يستغرق ذلك ثانية ويكفي ليومين.';

  @override
  String get passRenewNow => 'تجديد';

  @override
  String passEndsText(String name, String day) {
    return 'اشتراك $name صالح إلى غاية $day. جدّده على موقع Janus.';
  }

  @override
  String get passBuyAgain => 'جدّده على موقع Janus.';

  @override
  String get boardOpen => 'أصعد إلى حافلة';

  @override
  String get boardScan => 'صوّر ملصق الحافلة';

  @override
  String get boardHint => 'الملصق قرب الباب.';

  @override
  String get boardWrong => 'هذا ليس ملصق حافلة Janus.';

  @override
  String get boardWhy => 'يساعد صعودك على توزيع الحافلات بشكل أفضل. وهو مجاني.';

  @override
  String boardDone(String bus, String time) {
    return 'سُجّل صعودك على الساعة $time، حافلة $bus.';
  }

  @override
  String boardWaiting(String bus, String time) {
    return 'سُجّل صعودك على الساعة $time، حافلة $bus. سيُرسل حالما تتوفر الشبكة.';
  }

  @override
  String get boardUnknown => 'هذه الحافلة غير معروفة في الشبكة. تذكرتك تبقى صالحة.';

  @override
  String get boardRefused => 'تعذّر تسجيل الصعود. تذكرتك تبقى صالحة.';

  @override
  String get cameraRefused => 'اسمح لتطبيق Janus باستعمال الكاميرا في إعدادات أندرويد.';

  @override
  String get cameraMissing => 'كاميرا هذا الهاتف لا تستجيب.';
}
