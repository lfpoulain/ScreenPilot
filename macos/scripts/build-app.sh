#!/bin/bash
# Assemble ScreenPilot.app dans macos/dist/ (Apple Silicon, signature ad hoc).
# La signature Developer ID et la notarisation arrivent avec l'étape 6.
set -euo pipefail
cd "$(dirname "$0")/.."

VERSION="${VERSION:-0.2.0}"
swift build -c release --arch arm64 --product ScreenPilotApp
swift build -c release --arch arm64 --product screenpilot

# Dossier des produits demandé à SwiftPM : il change selon la version et le système de build.
BIN="$(swift build -c release --arch arm64 --show-bin-path)"
if [ ! -x "$BIN/ScreenPilotApp" ]; then
  # Repli : l'exécutable compilé le plus récent, où qu'il soit sous .build.
  found="$(find .build -type f -name ScreenPilotApp -perm -u+x -path '*elease*' -print0 2>/dev/null | xargs -0 ls -t 2>/dev/null | head -1)"
  [ -n "$found" ] && BIN="$(dirname "$found")"
fi
for product in ScreenPilotApp screenpilot; do
  if [ ! -x "$BIN/$product" ]; then
    echo "Produit introuvable : $BIN/$product" >&2
    exit 1
  fi
done
APP=dist/ScreenPilot.app
rm -rf "$APP"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Helpers" "$APP/Contents/Resources"

cp "$BIN/ScreenPilotApp" "$APP/Contents/MacOS/ScreenPilot"
# Le CLI à part : « ScreenPilot » et « screenpilot » se confondraient dans le même dossier.
cp "$BIN/screenpilot" "$APP/Contents/Helpers/screenpilot"
sed "s/__VERSION__/$VERSION/g" Resources/Info.plist > "$APP/Contents/Info.plist"

codesign --force --sign - "$APP/Contents/Helpers/screenpilot"
codesign --force --sign - "$APP"
echo "$APP"
