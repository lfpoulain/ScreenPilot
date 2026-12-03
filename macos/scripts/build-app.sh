#!/bin/bash
# Assemble ScreenPilot.app dans macos/dist/ (Apple Silicon).
#
# Variables facultatives :
#   VERSION              version affichée et comparée par Sparkle (défaut : 0.0.0-dev)
#   SIGN_IDENTITY        identité Developer ID (« Developer ID Application: … ») ; sinon signature ad hoc
#   SPARKLE_PRIVATE_KEY  clé privée des mises à jour : sa clé publique est inscrite dans l'Info.plist
set -euo pipefail
cd "$(dirname "$0")/.."

VERSION="${VERSION:-0.0.0-dev}"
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
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Helpers" "$APP/Contents/Resources" "$APP/Contents/Frameworks"

cp "$BIN/ScreenPilotApp" "$APP/Contents/MacOS/ScreenPilot"
# Le CLI à part : « ScreenPilot » et « screenpilot » se confondraient dans le même dossier.
cp "$BIN/screenpilot" "$APP/Contents/Helpers/screenpilot"

# Sparkle (mises à jour) : framework à côté de l'exécutable, chargé par @executable_path/../Frameworks.
SPARKLE="$(find "$BIN" .build -maxdepth 6 -type d -name Sparkle.framework -not -path '*/dSYM*' 2>/dev/null | head -1)"
if [ -n "$SPARKLE" ]; then
  ditto "$SPARKLE" "$APP/Contents/Frameworks/Sparkle.framework"
else
  echo "Sparkle.framework introuvable : l'app ne pourra pas se lancer" >&2
  exit 1
fi

PUBLIC_KEY=""
if [ -n "${SPARKLE_PRIVATE_KEY:-}" ]; then
  PUBLIC_KEY="$(swift scripts/ed25519.swift pubkey)"
fi
sed -e "s/__VERSION__/$VERSION/g" -e "s|__SPARKLE_PUBLIC_KEY__|$PUBLIC_KEY|g" Resources/Info.plist > "$APP/Contents/Info.plist"

# Signature de l'intérieur vers l'extérieur. Developer ID : runtime renforcé et horodatage (notarisation).
if [ -n "${SIGN_IDENTITY:-}" ]; then
  SIGN=(codesign --force --sign "$SIGN_IDENTITY" --options runtime --timestamp)
else
  SIGN=(codesign --force --sign -)
fi
FW="$APP/Contents/Frameworks/Sparkle.framework/Versions/B"
for item in "$FW"/XPCServices/*.xpc; do
  if [ -e "$item" ]; then "${SIGN[@]}" --preserve-metadata=entitlements "$item"; fi
done
for item in "$FW/Autoupdate" "$FW/Updater.app"; do
  if [ -e "$item" ]; then "${SIGN[@]}" "$item"; fi
done
"${SIGN[@]}" "$APP/Contents/Frameworks/Sparkle.framework"
"${SIGN[@]}" "$APP/Contents/Helpers/screenpilot"
"${SIGN[@]}" "$APP"
codesign --verify --deep --strict "$APP"
echo "$APP"
