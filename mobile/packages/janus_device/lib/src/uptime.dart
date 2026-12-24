import 'dart:ffi';

import 'package:ffi/ffi.dart';

/// `struct timespec`.
final class _Timespec extends Struct {
  @Long()
  external int seconds;

  @Long()
  external int nanoseconds;
}

/// `CLOCK_BOOTTIME` : depuis l'allumage, veille comprise. Le chronomètre de Dart s'arrête pendant la veille du téléphone.
const int _sinceBoot = 7;

final _clockGetTime = DynamicLibrary.process()
    .lookupFunction<Int Function(Int, Pointer<_Timespec>), int Function(int, Pointer<_Timespec>)>('clock_gettime');

/// Temps écoulé depuis l'allumage du téléphone. Régler l'horloge ne le change pas.
Duration uptime() => using((arena) {
  final time = arena<_Timespec>();
  if (_clockGetTime(_sinceBoot, time) != 0) {
    throw StateError('clock_gettime');
  }
  return Duration(seconds: time.ref.seconds, microseconds: time.ref.nanoseconds ~/ 1000);
});
