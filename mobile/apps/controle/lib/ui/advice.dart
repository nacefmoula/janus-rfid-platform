import 'package:intl/intl.dart';
import 'package:janus_core/janus_core.dart';

import '../data/inspection.dart';
import '../src/l10n/texts.dart';

/// Ce que le contrôleur peut dire à la personne, dans les mots d'un réseau de transport.
String adviceOf(Texts texts, Inspection inspection) => switch (inspection.verdict) {
  Verdict.valid when inspection.isPass =>
    inspection.holder?.hasPhoto ?? false ? texts.advicePass : texts.advicePassOffline,
  Verdict.blocked when inspection.isPass => texts.advicePassBlocked,
  Verdict.unverified when inspection.isPass && inspection.holder != null => texts.advicePassOldList,
  Verdict.unverified when inspection.isPass && inspection.waiting => texts.advicePassWaiting,
  Verdict.valid => texts.adviceValid,
  Verdict.blocked => texts.adviceBlocked,
  Verdict.unverified when inspection.error == OutboxItem.unreadable => texts.adviceUnreadable,
  // Le premier envoi n'a pas encore échoué : le réseau est lent, il n'est pas absent.
  Verdict.unverified when inspection.waiting && !inspection.late => texts.adviceSlow,
  Verdict.unverified => texts.adviceUnverified,
  Verdict.refused => inspection.error == 'too_old' ? texts.tooOld : texts.checkError(inspection.error ?? '?'),
  Verdict.invalid => reasonText(texts, inspection.reason ?? inspection.answer?.reason ?? '', inspection.answer),
};

String reasonText(Texts texts, String reason, [CheckAnswer? answer]) => switch (reason) {
  'OUTSIDE_PERIMETER' => texts.adviceOutside,
  'SUBSCRIPTION_NOT_IN_PERIOD' when answer?.lastServiceDay != null =>
    answer!.isOver
        ? texts.adviceEnded(DateFormat.yMMMMd(texts.localeName).format(answer.lastServiceDay!.forDisplay))
        : texts.adviceNotStarted,
  'SUBSCRIPTION_NOT_IN_PERIOD' => texts.advicePeriod,
  'CARD_OPPOSED' => texts.adviceBlocked,
  'PROFILE_EXPIRED' => texts.adviceProfile,
  'NO_SUBSCRIPTION' => texts.adviceNone,
  'DAY_NOT_COVERED' => texts.adviceDay,
  'CARD_EXPIRED' => texts.adviceExpired,
  'CARD_NOT_AUTHENTICATED' => texts.adviceUnknown,
  'UNREADABLE' => texts.advicePassUnreadable,
  'OTHER_ORGANIZATION' => texts.advicePassOrganization,
  'FORGED' => texts.advicePassForged,
  'BLOCKED' => texts.advicePassBlocked,
  'CREDENTIAL_EXPIRED' => texts.advicePassRenew,
  'WRONG_DEVICE' => texts.advicePassDevice,
  'STALE' => texts.advicePassStale,
  'NOT_STARTED' => texts.adviceNotStarted,
  'EXPIRED' => texts.advicePassEnded,
  'PLACE_NOT_COVERED' => texts.adviceOutside,
  _ => texts.adviceOther,
};

/// Ce qui a été contrôlé, en quelques mots.
String supportText(Texts texts, Inspection inspection) =>
    inspection.isPass ? inspection.holder?.name ?? texts.passShort : texts.cardEnd(inspection.cardEnd);

String verdictText(Texts texts, Verdict verdict, {bool isPass = false}) => switch (verdict) {
  Verdict.blocked when isPass => texts.verdictPassBlocked,
  Verdict.valid => texts.verdictValid,
  Verdict.invalid => texts.verdictInvalid,
  Verdict.blocked => texts.verdictBlocked,
  Verdict.unverified => texts.verdictUnverified,
  Verdict.refused => texts.verdictRefused,
};

String reportText(Texts texts, ReportKind kind) => switch (kind) {
  ReportKind.noValidTicket => texts.offenceNone,
  ReportKind.wrongLine => texts.offenceLine,
  ReportKind.otherPerson => texts.offenceOther,
  ReportKind.missingDocument => texts.offenceDocument,
  ReportKind.equipmentDown => texts.incidentDown,
  ReportKind.equipmentDamaged => texts.incidentDamaged,
  ReportKind.screenUnreadable => texts.incidentScreen,
  ReportKind.other => texts.incidentOther,
};
