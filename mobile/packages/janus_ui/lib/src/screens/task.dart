import 'package:flutter/foundation.dart';
import 'package:janus_core/janus_core.dart';

/// Une action en cours, sa réponse ou son échec : la « commande » du guide d'architecture de Flutter.
///
/// Un second appel pendant le premier est ignoré : un double appui n'envoie jamais deux fois.
class Task extends ChangeNotifier {
  bool _busy = false;
  Failure? _failure;
  bool _disposed = false;

  bool get busy => _busy;
  Failure? get failure => _failure;

  /// Exécute [work] ; rend vrai s'il a abouti.
  Future<bool> run(Future<void> Function() work) async {
    if (_busy) {
      return false;
    }
    _busy = true;
    _failure = null;
    _announce();
    try {
      await work();
      return true;
    } on Failure catch (failure) {
      _failure = failure;
      return false;
    } finally {
      _busy = false;
      _announce();
    }
  }

  void clear() {
    _failure = null;
    _announce();
  }

  void _announce() {
    if (!_disposed) {
      notifyListeners();
    }
  }

  @override
  void dispose() {
    _disposed = true;
    super.dispose();
  }
}

/// Une lecture : la dernière valeur connue reste visible pendant qu'on la relit, et après un échec.
class Loader<T> extends ChangeNotifier {
  Loader(this._read);

  final Future<T> Function() _read;
  T? _value;
  Failure? _failure;
  bool _busy = false;
  bool _disposed = false;
  int _rank = 0;

  T? get value => _value;
  Failure? get failure => _failure;
  bool get busy => _busy;

  /// Relit. Une réponse dépassée par une lecture plus récente est ignorée.
  Future<void> load() async {
    final rank = ++_rank;
    _busy = true;
    _announce();
    T? value;
    Failure? failure;
    try {
      value = await _read();
    } on Failure catch (caught) {
      failure = caught;
    }
    if (rank != _rank) {
      return;
    }
    _busy = false;
    _failure = failure;
    _value = value ?? _value;
    _announce();
  }

  /// Oublie tout : une autre personne arrive. Une lecture en cours est ignorée.
  void reset() {
    _rank++;
    _value = null;
    _failure = null;
    _busy = false;
    _announce();
  }

  /// Pose une valeur connue autrement, comme la dernière gardée dans le téléphone.
  void show(T value) {
    _value = value;
    _announce();
  }

  void _announce() {
    if (!_disposed) {
      notifyListeners();
    }
  }

  @override
  void dispose() {
    _disposed = true;
    super.dispose();
  }
}
