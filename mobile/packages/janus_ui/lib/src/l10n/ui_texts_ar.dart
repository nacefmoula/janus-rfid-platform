// ignore: unused_import
import 'package:intl/intl.dart' as intl;

import 'ui_texts.dart';

// ignore_for_file: type=lint

/// The translations for Arabic (`ar`).
class UiTextsAr extends UiTexts {
  UiTextsAr([String locale = 'ar']) : super(locale);

  @override
  String get signInTitle => 'تسجيل الدخول';

  @override
  String get signInLogin => 'المعرّف';

  @override
  String get signInPassword => 'كلمة السر';

  @override
  String get signInCode => 'الرمز المكوّن من 6 أرقام من تطبيق المصادقة';

  @override
  String get signInEnter => 'دخول';

  @override
  String get signInChecking => 'جارٍ التحقق…';

  @override
  String get signInLoginMissing => 'أدخل المعرّف.';

  @override
  String get signInPasswordMissing => 'أدخل كلمة السر.';

  @override
  String get signInCodeMissing => 'أدخل أرقام الرمز الستة.';

  @override
  String get sessionEnded => 'انتهت مدة الدخول. سجّل الدخول من جديد.';

  @override
  String get showPassword => 'إظهار كلمة السر';

  @override
  String get hidePassword => 'إخفاء كلمة السر';

  @override
  String get planLabel => 'مخطط خطوط المترو وقطار TGM والحافلات في تونس الكبرى';

  @override
  String get passwordTitle => 'اختيار كلمة السر';

  @override
  String get passwordProvisional => 'كلمة السر الحالية مؤقتة. غيّرها للمتابعة.';

  @override
  String get passwordAdvice => 'أربع أو خمس كلمات تكفي: الجملة سهلة التذكّر وصعبة التخمين.';

  @override
  String get passwordCurrent => 'كلمة السر الحالية';

  @override
  String get passwordNew => 'كلمة السر الجديدة';

  @override
  String get passwordRepeat => 'أعد كتابة كلمة السر';

  @override
  String get passwordCurrentMissing => 'أدخل كلمة السر الحالية.';

  @override
  String get passwordDifferent => 'كلمتا السر غير متطابقتين.';

  @override
  String get passwordSave => 'حفظ كلمة السر';

  @override
  String get passwordSaving => 'جارٍ الحفظ…';

  @override
  String get passwordSaved => 'تم تغيير كلمة السر، وتم تسجيل خروج أجهزتك الأخرى.';

  @override
  String get accountTitle => 'حسابي';

  @override
  String get accountChangePassword => 'كلمة السر';

  @override
  String get accountSignOut => 'تسجيل الخروج';

  @override
  String get devicesTitle => 'الأجهزة المتصلة';

  @override
  String get devicesThis => 'هذا الجهاز';

  @override
  String get devicesWeb => 'متصفح الويب';

  @override
  String get devicesDisconnect => 'تسجيل خروجه';

  @override
  String get loading => 'جارٍ التحميل…';

  @override
  String get retry => 'إعادة المحاولة';

  @override
  String get failureNoConnection => 'لا يوجد اتصال. تحقّق من الشبكة ثم أعد المحاولة.';

  @override
  String get failureUntrusted => 'هذه الشبكة غير آمنة. استعمل شبكة أخرى.';

  @override
  String get failureVersion => 'هذا الإصدار من التطبيق قديم. ثبّت أحدث إصدار.';

  @override
  String get failurePhone => 'لم يتمكّن الهاتف من الحفظ. وفّر مساحة ثم أعد المحاولة.';

  @override
  String get failureBusy => 'الخادم مشغول. أعد المحاولة بعد لحظات.';

  @override
  String get failureCredentials =>
      'المعرّف أو كلمة السر غير صحيحة، أو تجاوزت العدد المسموح به من المحاولات. انتظر بضع دقائق.';

  @override
  String get failureCode => 'هذا الرمز غير صالح. انتظر الرمز التالي.';

  @override
  String get failureApplication => 'هذا الحساب مخصّص لتطبيق آخر من Janus.';

  @override
  String get failureSuspended => 'شركتك موقوفة. اتصل بالمسؤول.';

  @override
  String get failureClock => 'تعذّر التحقق من ساعة الهاتف. أعد المحاولة.';

  @override
  String get failureCurrentPassword =>
      'كلمة السر الحالية غير صحيحة، أو تجاوزت العدد المسموح به من المحاولات. انتظر بضع دقائق.';

  @override
  String get failurePasswordCommon => 'كلمة السر هذه شائعة جدا. اختر جملة.';

  @override
  String get failurePasswordLogin => 'يجب ألا تحتوي كلمة السر على المعرّف.';

  @override
  String get failurePasswordSimple => 'كلمة السر تكرّر الأحرف نفسها. اختر جملة.';

  @override
  String get failurePasswordSame => 'اختر كلمة سر مختلفة عن الحالية.';

  @override
  String get failurePasswordLong => 'كلمة السر طويلة جدا: 128 حرفا على الأكثر.';

  @override
  String get failureDevice => 'هذا الجهاز لم يعد متصلا.';

  @override
  String passwordTooShort(int count) {
    return 'يلزم $count حرفا على الأقل.';
  }

  @override
  String passwordLength(int length, int count) {
    return '$length من $count حرفا';
  }

  @override
  String devicesSeen(String date, String time) {
    return 'آخر استعمال يوم $date على الساعة $time';
  }

  @override
  String devicesDisconnected(String name) {
    return 'تم تسجيل خروج $name.';
  }

  @override
  String devicesDisconnectName(String name) {
    return 'تسجيل خروج $name';
  }

  @override
  String failureOther(String code) {
    return 'لم يكتمل الطلب ($code).';
  }

  @override
  String get demoAccount => 'حساب تجريبي';

  @override
  String get signInForgotten => 'نسيت كلمة السر؟';

  @override
  String get accessGivenAgain => 'تم تجديد دخولك. سجّل الدخول بكلمة السر الجديدة.';

  @override
  String get eraseIncomplete =>
      'لم يتمكّن هذا الهاتف من مسح كل شيء. لم يعد دخولك صالحا عليه. لإتمام المسح، امسح بيانات التطبيق من إعدادات أندرويد.';

  @override
  String get startProblem => 'لم يتمكّن الهاتف من فتح الذاكرة المحمية للتطبيق.';

  @override
  String get lockTitle => 'اقفل هذا الهاتف أولا';

  @override
  String get lockText => 'يعرض هذا التطبيق بيانات الشركة. اختر رمزا أو نمطا أو بصمة في الإعدادات.';

  @override
  String get lockOpen => 'فتح الإعدادات';

  @override
  String get lockAdvice => 'هذا الهاتف يُفتح دون رمز: من يجده يرى بطاقتك ورحلاتك.';

  @override
  String get signOutTitle => 'تسجيل الخروج؟';

  @override
  String get signOutText => 'ستحتاج إلى كلمة السر للعودة.';

  @override
  String get signOutStay => 'البقاء';

  @override
  String get failureExpired => 'لم تعد كلمة السر المؤقتة صالحة: كانت مدتها 72 ساعة. اطلب واحدة أخرى.';

  @override
  String get failureTooMany => 'طلبات كثيرة في وقت قصير. انتظر دقيقة ثم أعد المحاولة.';

  @override
  String lineSpoken(String code) {
    return 'الخط $code';
  }

  @override
  String get passwordUnknown =>
      'لم يصل الرد: ربما تغيّرت كلمة السر. أعد المحاولة. إذا طلب منك التطبيق تسجيل الدخول، جرّب كلمة السر الجديدة أولا.';
}
