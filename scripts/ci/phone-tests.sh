#!/usr/bin/env bash
# Lance les essais des deux applications sur l'émulateur déjà démarré. Depuis le dossier mobile/.
set -euo pipefail

adb wait-for-device
adb reverse tcp:4280 tcp:4280
for app in apps/*/; do
  echo "::group::$app"
  (cd "$app" && flutter test integration_test --dart-define-from-file=../../env.essai.json -d emulator-5554)
  echo "::endgroup::"
done
