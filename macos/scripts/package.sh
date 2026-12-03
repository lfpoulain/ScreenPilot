#!/bin/bash
# Image disque, notarisation et flux de mises à jour, à partir de dist/ScreenPilot.app.
#
#   VERSION              version publiée (sans « v »)
#   SIGN_IDENTITY        identité Developer ID : l'image est signée
#   APPLE_ID, APPLE_TEAM_ID, APPLE_APP_PASSWORD
#                        compte de notarisation (mot de passe d'application) : image notarisée et agrafée
#   SPARKLE_PRIVATE_KEY  clé des mises à jour : appcast.xml signé
#   REPOSITORY           dépôt GitHub des releases (défaut lfpoulain/ScreenPilot)
set -euo pipefail
cd "$(dirname "$0")/.."

VERSION="${VERSION:?VERSION manquante}"
REPOSITORY="${REPOSITORY:-lfpoulain/ScreenPilot}"
DMG=dist/ScreenPilot-mac.dmg

STAGE="$(mktemp -d)"
ditto dist/ScreenPilot.app "$STAGE/ScreenPilot.app"
ln -s /Applications "$STAGE/Applications"
rm -f "$DMG"
hdiutil create -volname "ScreenPilot" -srcfolder "$STAGE" -ov -format UDZO "$DMG" >/dev/null
rm -rf "$STAGE"

if [ -n "${SIGN_IDENTITY:-}" ]; then
  codesign --force --sign "$SIGN_IDENTITY" --timestamp "$DMG"
fi

if [ -n "${APPLE_ID:-}" ] && [ -n "${APPLE_TEAM_ID:-}" ] && [ -n "${APPLE_APP_PASSWORD:-}" ]; then
  xcrun notarytool submit "$DMG" --apple-id "$APPLE_ID" --team-id "$APPLE_TEAM_ID" --password "$APPLE_APP_PASSWORD" --wait
  xcrun stapler staple "$DMG"
else
  echo "Pas de compte de notarisation : image non notarisée" >&2
fi

if [ -n "${SPARKLE_PRIVATE_KEY:-}" ]; then
  SIGNATURE="$(swift scripts/ed25519.swift sign "$DMG")"
  LENGTH="$(stat -f%z "$DMG")"
  DATE="$(LC_ALL=C date -u '+%a, %d %b %Y %H:%M:%S +0000')"
  cat > dist/appcast.xml <<EOF
<?xml version="1.0" encoding="utf-8"?>
<rss version="2.0" xmlns:sparkle="http://www.andymatuschak.org/xml-namespaces/sparkle">
  <channel>
    <title>ScreenPilot</title>
    <link>https://github.com/$REPOSITORY</link>
    <item>
      <title>ScreenPilot $VERSION</title>
      <pubDate>$DATE</pubDate>
      <sparkle:version>$VERSION</sparkle:version>
      <sparkle:shortVersionString>$VERSION</sparkle:shortVersionString>
      <sparkle:minimumSystemVersion>13.0</sparkle:minimumSystemVersion>
      <sparkle:releaseNotesLink>https://github.com/$REPOSITORY/releases/tag/v$VERSION</sparkle:releaseNotesLink>
      <enclosure url="https://github.com/$REPOSITORY/releases/download/v$VERSION/ScreenPilot-mac.dmg"
                 length="$LENGTH" type="application/octet-stream" sparkle:edSignature="$SIGNATURE"/>
    </item>
  </channel>
</rss>
EOF
  echo "dist/appcast.xml"
else
  echo "Pas de SPARKLE_PRIVATE_KEY : pas d'appcast" >&2
fi
echo "$DMG"
