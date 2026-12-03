# ScreenPilot pour macOS

Version Mac de ScreenPilot, en cours d'écriture (Apple Silicon). Même configuration et mêmes commandes
`screenpilot` que la version Windows ; le plan par étapes est dans [DECISIONS.md](../DECISIONS.md).

État : **étape 2**, l'app de barre des menus (panneau façon Centre de contrôle) et la ligne de commande.

## Essayer l'app

Avec Xcode ou les outils en ligne de commande (`xcode-select --install`) :

```sh
git clone -b macos https://github.com/lfpoulain/ScreenPilot.git
cd ScreenPilot/macos
./scripts/build-app.sh
open dist/ScreenPilot.app                          # écrans réels
open dist/ScreenPilot.app --args --fake-monitors   # écrans simulés
```

Un soleil apparaît dans la barre des menus ; un clic ouvre le panneau. Pour la relancer avec d'autres options,
la quitter d'abord (bouton « Quitter » du panneau). Journal : `~/Library/Logs/ScreenPilot/screenpilot.log`.

## Essayer la ligne de commande

```sh
swift build -c release
.build/release/screenpilot list
```

Elle est aussi dans le paquet : `dist/ScreenPilot.app/Contents/Helpers/screenpilot`.

Sans compiler : l'artefact `ScreenPilot-macos-arm64` (app et CLI) est produit par chaque build de l'onglet
[Actions](https://github.com/lfpoulain/ScreenPilot/actions/workflows/macos.yml). Téléchargé par un navigateur,
il est marqué « quarantaine » : `xattr -dr com.apple.quarantine ScreenPilot.app` (ou `screenpilot`) après
l'avoir extrait. L'app signée et notarisée arrive avec l'étape 6.

## À vérifier sur un vrai Mac

```sh
screenpilot list                    # écrans, clé, source, luminosité, sources disponibles
screenpilot caps 0                  # chaîne capabilities du premier écran
screenpilot brightness 0 30         # puis +10, -10, et sans valeur pour relire
screenpilot input 0 HDMI1           # ou le nom choisi dans la config, ou un code (0x11)
screenpilot vcp 0 get 0x12          # contraste
screenpilot list --json
```

En cas de souci, relancer la commande avec `SCREENPILOT_DEBUG=1` devant : chaque échange DDC est tracé
sur la sortie d'erreur.

Limites connues du DDC sur Mac : les adaptateurs et docks DisplayLink ne le transmettent pas, et le port HDMI
intégré de certains Mac ne le fait pas non plus ; l'USB-C / Thunderbolt direct est le cas le plus sûr.

## Développement

```sh
swift test                          # tests du noyau
swift run screenpilot list --fake-monitors
```

Fichiers : `~/Library/Application Support/ScreenPilot/config.json` (même format que
`%APPDATA%\ScreenPilot\config.json` sous Windows, `SCREENPILOT_CONFIG` pour en choisir un autre) et
`~/Library/Caches/ScreenPilot/capabilities/`.
