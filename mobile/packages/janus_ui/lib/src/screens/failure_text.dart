import 'package:janus_core/janus_core.dart';

import '../l10n/ui_texts.dart';

/// Un échec dans les mots de la personne : ce qui bloque, puis ce qu'elle peut faire.
String failureText(UiTexts texts, Failure failure, [Map<String, String> own = const {}]) => switch (failure) {
  NoConnection() => texts.failureNoConnection,
  UntrustedServer() => texts.failureUntrusted,
  SessionEnded(:final givenAgain) => givenAgain ? texts.accessGivenAgain : texts.sessionEnded,
  Unreadable() => texts.failureVersion,
  PhoneFailure() => texts.failurePhone,
  Refused(:final code, :final canRetry) =>
    own[code] ??
        switch (code) {
          'invalid_credentials' => texts.failureCredentials,
          'invalid_second_factor_code' => texts.failureCode,
          'second_factor_code_required' => texts.signInCodeMissing,
          'wrong_application' => texts.failureApplication,
          'temporary_password_expired' => texts.failureExpired,
          'rate_limited' => texts.failureTooMany,
          'organization_suspended' => texts.failureSuspended,
          'proof_wrong_time' || 'proof_replayed' || 'invalid_proof' => texts.failureClock,
          'invalid_current_password' => texts.failureCurrentPassword,
          'password_too_common' => texts.failurePasswordCommon,
          'password_contains_login' => texts.failurePasswordLogin,
          'password_too_simple' => texts.failurePasswordSimple,
          'password_unchanged' => texts.failurePasswordSame,
          'password_too_long' => texts.failurePasswordLong,
          'device_not_found' => texts.failureDevice,
          _ => canRetry ? texts.failureBusy : texts.failureOther(code),
        },
};
