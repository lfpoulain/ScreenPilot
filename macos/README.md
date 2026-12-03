# ScreenPilot pour macOS

Version Mac de ScreenPilot (Apple Silicon, macOS 13 ou plus récent) : source d'entrée et luminosité des écrans
externes en DDC/CI, depuis la barre des menus. Même configuration, mêmes profils et mêmes commandes `screenpilot`
que la version Windows. Les choix techniques sont dans [DECISIONS.md](../DECISIONS.md).

## Fonctions

- **Panneau** dans la barre des menus : une carte par écran (luminosité, sources), « Tous les écrans »
  (identique ou proportionnel), profils en un clic, écrans sans DDC/CI grisés, écran parti sur une autre source
  avec un bouton pour le ramener.
- **Raccourcis globaux** : `⌃⌥↑` / `⌃⌥↓` luminosité, `⇧` en plus pour le pas fin, `⌃⌥P` sélecteur de profils,
  et ceux que vous ajoutez (source d'un écran, profil, touches F1 à F20 seules).
- **Molette** avec `⌃⌥` n'importe où (autorisation « Accessibilité » à donner une fois).
- **OSD** façon macOS pour la luminosité, les sources et les profils.
- **Retour automatique** par écran : sans confirmation, l'écran revient sur la source précédente.
- **Réglages** : écrans (noms, sources, retour automatique, plancher et plafond), luminosité, profils,
  raccourcis, avancé (lecture et écriture VCP), général (ouverture de session, commande Terminal, mises à jour).
- **Ligne de commande** `screenpilot` (`list`, `input`, `brightness`, `caps`, `vcp`, `profile`, `--json`) ;
  quand l'app tourne, la commande passe par elle.
- **Mises à jour automatiques** (Sparkle) depuis les releases GitHub.

## Essayer

Avec Xcode ou les outils en ligne de commande (`xcode-select --install`) :

```sh
git clone -b macos https://github.com/lfpoulain/ScreenPilot.git   # ou, déjà cloné : git pull
cd ScreenPilot/macos
./scripts/build-app.sh
open dist/ScreenPilot.app                          # écrans réels
open dist/ScreenPilot.app --args --fake-monitors   # écrans simulés
```

Quitter l'app (bouton « Quitter » du panneau) avant de la relancer avec d'autres options. Journal :
`~/Library/Logs/ScreenPilot/screenpilot.log`. L'image disque de chaque build est aussi dans l'onglet
[Actions](https://github.com/lfpoulain/ScreenPilot/actions/workflows/macos.yml) (non signée :
`xattr -dr com.apple.quarantine ScreenPilot.app` après l'avoir copiée).

### À vérifier

Avec les écrans simulés (`--fake-monitors`) :

1. Panneau : sliders, sources, « Tous les écrans » identique puis proportionnel, profils.
2. Réglages (roue dentée) : renommer un écran et une source, masquer une source, créer un profil depuis l'état
   actuel, l'appliquer, le renommer.
3. Raccourcis : `⌃⌥↑` / `⌃⌥↓` sur l'écran sous le curseur, OSD en haut à droite ; `⌃⌥P` puis flèches et Entrée.
   Dans la page Raccourcis, cliquer une combinaison et en taper une autre ; ajouter une source ou un profil.
4. Molette : activer dans Réglages > Luminosité, autoriser ScreenPilot dans Accessibilité, puis `⌃⌥` + molette.
5. Retour automatique : l'activer sur un écran (Réglages > Écrans), changer de source, laisser le délai passer.
6. Ligne de commande pendant que l'app tourne :
   `dist/ScreenPilot.app/Contents/Helpers/screenpilot list` (pas de `--fake-monitors` : la commande passe par l'app,
   qui doit alors être lancée sans simulation).

Avec un vrai écran branché sans dock : `screenpilot list`, `brightness`, `input`, et le retour d'un écran parti
sur une autre source.

Limites du DDC sur Mac : les docks (USB-C à hub vidéo, DisplayLink) et certains adaptateurs ne le transmettent pas ;
le port HDMI intégré de certains Mac non plus. L'USB-C / Thunderbolt direct est le cas le plus sûr.

## Publier

Le job `macos` du workflow [release.yml](../.github/workflows/release.yml) ajoute `ScreenPilot-mac.dmg` et
`appcast.xml` à chaque release (tag `vX.Y.Z` sur `main`). Secrets du dépôt (Settings > Secrets and variables >
Actions) ; sans eux, l'image est publiée signée ad hoc et sans mises à jour :

| Secret | Contenu |
|---|---|
| `MACOS_CERTIFICATE` | certificat « Developer ID Application » exporté en `.p12` depuis Trousseaux d'accès, en base64 (`base64 -i certificat.p12 \| pbcopy`) |
| `MACOS_CERTIFICATE_PASSWORD` | mot de passe choisi à l'export du `.p12` |
| `APPLE_ID` | identifiant Apple du compte développeur |
| `APPLE_TEAM_ID` | identifiant d'équipe (10 caractères, developer.apple.com > Membership) |
| `APPLE_APP_PASSWORD` | mot de passe pour app créé sur account.apple.com (notarisation) |
| `SPARKLE_PRIVATE_KEY` | clé des mises à jour : `openssl rand -base64 32 \| gh secret set SPARKLE_PRIVATE_KEY -R lfpoulain/ScreenPilot` |

La clé Sparkle ne doit jamais changer ensuite : les apps installées refuseraient les mises à jour signées avec une
autre clé.

## Développement

```sh
swift test                                  # tests du noyau
swift run screenpilot list --fake-monitors
```

Fichiers : `~/Library/Application Support/ScreenPilot/config.json` (même format que
`%APPDATA%\ScreenPilot\config.json` sous Windows, `SCREENPILOT_CONFIG` pour en choisir un autre),
`~/Library/Caches/ScreenPilot/capabilities/`, `~/Library/Logs/ScreenPilot/`.
