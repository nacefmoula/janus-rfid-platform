#!/usr/bin/env bash
# Lance les essais des deux applications sur l'émulateur déjà démarré. Depuis le dossier mobile/.
set -euo pipefail

readonly PIN=1234

adb wait-for-device
adb reverse tcp:4280 tcp:4280
adb shell svc power stayon true

try_app() {
  echo "::group::$1"
  (cd "apps/$1" && flutter test integration_test --dart-define-from-file=../../env.essai.json -d emulator-5554)
  echo "::endgroup::"
}

# Le téléphone du voyageur n'a pas de code : bloquer sa carte passe alors par le mot de passe.
try_app voyageur
# Celui du contrôleur doit en avoir un, sinon l'application ne s'ouvre pas.
adb shell locksettings set-pin "$PIN"
try_app controle
adb shell locksettings clear --old "$PIN"
