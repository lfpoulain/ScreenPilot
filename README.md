<p align="center">
  <img src="docs/assets/screenpilot-hero.png" alt="ScreenPilot — la source et la luminosité de vos écrans, en un clic, un raccourci ou une commande" width="100%">
</p>

<p align="center">
  <a href="https://github.com/lfpoulain/ScreenPilot/actions/workflows/ci.yml"><img src="https://github.com/lfpoulain/ScreenPilot/actions/workflows/ci.yml/badge.svg" alt="CI"></a>
  <a href="https://github.com/lfpoulain/ScreenPilot/releases/latest"><img src="https://img.shields.io/github/v/release/lfpoulain/ScreenPilot?display_name=tag&amp;sort=semver&amp;label=version" alt="Dernière version"></a>
  <img src="https://img.shields.io/badge/Windows-11-0078D4" alt="Windows 11">
  <img src="https://img.shields.io/badge/.NET-8-512BD4" alt=".NET 8">
  <a href="LICENSE"><img src="https://img.shields.io/badge/licence-PolyForm%20Noncommercial%201.0.0-6f42c1" alt="Licence PolyForm Noncommercial 1.0.0"></a>
</p>

<p align="center">
  <strong>Français</strong> · <a href="README.en.md">English version</a>
</p>

**Passez votre écran du PC au Mac, baissez la luminosité de tous vos écrans le
soir : d’un clic dans la zone de notification, d’un raccourci clavier, d’un
coup de molette ou d’une commande.**

ScreenPilot est une application Windows qui pilote vos écrans externes en
**DDC/CI**, le protocole que les écrans comprennent sur leur câble HDMI,
DisplayPort ou USB-C. Plus besoin de chercher les boutons sous l’écran ni de
naviguer dans son menu : la source d’entrée et la luminosité se règlent depuis
Windows.

[Installation](#installation) · [Fonctionnalités](#fonctionnalités) ·
[Raccourcis](#raccourcis-par-défaut) · [Ligne de commande](#ligne-de-commande) ·
[Écrans compatibles](#écrans-compatibles) · [Confidentialité](#confidentialité) ·
[Développement](#développement) · [Licence](#licence)

## Pourquoi ScreenPilot

- **Un écran, plusieurs machines.** PC sur DisplayPort, Mac sur HDMI, console
  sur un autre port : une chip par source, nommée comme vous voulez, et un
  raccourci par source si vous le souhaitez.
- **La luminosité au bout des doigts.** `Ctrl+Alt+Haut/Bas`, ou `Ctrl+Alt` +
  molette n’importe où : l’écran sous la souris suit, avec un OSD façon Windows.
- **Des profils.** « Jour », « Soir », « Mac sur ProArt » : la source et la
  luminosité de plusieurs écrans d’un seul geste, choisis dans un sélecteur
  façon `Win+P`.
- **Sûr.** Si la nouvelle source n’affiche rien, ScreenPilot revient sur la
  précédente au bout de quelques secondes, comme un changement de résolution
  de Windows.
- **Léger.** Un seul exécutable, pas de service ni de droits administrateur,
  0 % de processeur et quelques Mo de mémoire au repos.

## Comment ça marche

1. **Cliquez** sur l’icône de ScreenPilot dans la zone de notification : une
   carte par écran, avec un slider de luminosité et les sources disponibles.
2. **Choisissez** une source ou un profil, ou faites glisser la luminosité.
3. **Allez plus vite** avec les raccourcis, la molette, ou la commande
   `screenpilot` dans un terminal.

L’interface est en français, ou en anglais (Réglages > Général).

## Fonctionnalités

<p align="center">
  <img src="docs/assets/flyout-light.png" alt="Flyout en thème clair" width="32%">
  <img src="docs/assets/picker-dark.png" alt="Sélecteur de profils" width="32%">
</p>

### Dans la zone de notification

- **Flyout façon Windows 11** : une carte par écran, slider de luminosité,
  chips de source, slider « tous les écrans » (identique ou proportionnel).
- **Molette au-dessus d’une carte** : luminosité de cet écran.
- **Écran sans DDC/CI** affiché grisé, avec la raison.
- **Menu du clic droit** : profils, réglages, rafraîchir, journaux.

### Luminosité au clavier et à la molette

- `Ctrl+Alt+Haut/Bas` ±5, avec `Maj` ±1. Touche maintenue ou molette rapide :
  pas doublé.
- `Ctrl+Alt` + molette n’importe où (modificateur au choix), sans faire défiler
  la fenêtre dessous. Molette sur l’icône de la zone de notification.
- Écran visé : celui sous le curseur, celui de la fenêtre active, tous, ou un
  écran fixe.
- Plancher et plafond par écran (5 % par défaut, pour ne jamais tomber au noir).
- Écran interne d’un portable piloté par Windows (WMI).

### Sources, profils et sécurité

- Sources renommables et masquables ; codes non standard (LG, Dell…) ajoutés à
  la main.
- Profils (source + luminosité par écran) créés depuis l’état actuel.
- Sélecteur de profils (`Ctrl+Alt+P`) : flèches ou nouvel appui pour choisir,
  `Entrée` ou `1`-`9` pour appliquer.
- Retour automatique par écran, avec fenêtre de confirmation et compte à
  rebours.
- Écran qui disparaît de Windows en changeant de source : sa carte reste, avec
  un bouton pour le ramener.

### Réglages

<p align="center">
  <img src="docs/assets/profiles-dark.png" alt="Réglages : profils" width="49%">
  <img src="docs/assets/shortcuts-dark.png" alt="Réglages : raccourcis" width="49%">
</p>

Écrans (noms, sources, plancher et plafond, retour automatique, capabilities),
Luminosité, Profils, Raccourcis (saisie au clavier, touches `F1` à `F24` seules
acceptées pour un clavier macro ou un Stream Deck), Avancé (lecture et écriture
de n’importe quel code VCP), Général (lancement avec Windows, langue, commande
dans les terminaux, mises à jour).

## Installation

Tous les fichiers sont publiés sur la page
[Releases](https://github.com/lfpoulain/ScreenPilot/releases/latest).

| Fichier | Pour qui |
|---|---|
| `ScreenPilot-win-Setup.exe` | **Recommandé.** Installe ScreenPilot pour votre compte (sans droits administrateur) et le lance. Mises à jour automatiques. |
| `ScreenPilot-win-Portable.zip` | Sans installation : décompressez et lancez `screenpilot.exe`. Se met aussi à jour. |

Il faut **Windows 11** 64 bits (Windows 10 n’est pas testé) et des écrans
avec **DDC/CI activé** dans leur menu (c’est souvent le cas par défaut).

> [!NOTE]
> Les fichiers ne sont pas signés avec un certificat Authenticode. Windows
> SmartScreen peut afficher « Windows a protégé votre ordinateur » : cliquez
> sur **Informations complémentaires** puis **Exécuter quand même**.

Pour lancer ScreenPilot à l’ouverture de session : Réglages > Général >
**Lancer avec Windows**.

### Mises à jour

ScreenPilot vérifie les nouvelles versions une minute après son démarrage puis
toutes les 6 heures, les télécharge en arrière-plan (paquets différentiels) et
les installe quand vous le quittez. Un OSD vous prévient ; **Redémarrer pour
installer** (Réglages > Général) l’applique tout de suite. Seul GitHub est
contacté.

## Raccourcis par défaut

| Action | Raccourci |
|---|---|
| Luminosité +5 / −5 (écran sous le curseur) | `Ctrl+Alt+Haut` / `Ctrl+Alt+Bas` |
| Luminosité +1 / −1 | `Ctrl+Alt+Maj+Haut` / `Ctrl+Alt+Maj+Bas` |
| Luminosité à la molette | `Ctrl+Alt` + molette, ou molette sur l’icône |
| Sélecteur de profils | `Ctrl+Alt+P` |
| Changer de source, appliquer un profil précis | à définir dans Réglages > Raccourcis |

Un raccourci déjà pris par une autre application est signalé dans les réglages.

## Ligne de commande

Activez **Commande screenpilot dans les terminaux** (Réglages > Général), puis
ouvrez un nouveau terminal :

```powershell
screenpilot list                         # écrans, clé, source, luminosité, sources disponibles
screenpilot input ProArt Mac             # nom d’écran, clé ou index ; source par nom, nom MCCS ou code hexa
screenpilot input 0 0x11
screenpilot brightness ProArt 70         # ou +10 / -10 ; sans valeur : lecture
screenpilot profile "Mac sur ProArt"
screenpilot vcp ProArt get 0x60          # mode avancé
screenpilot caps ProArt                  # chaîne capabilities brute
```

`--json` est disponible partout. Codes de sortie : `0` OK, `1` écran
introuvable, `2` pas de réponse DDC, `3` argument invalide. Si l’application
tourne, la commande lui est transmise (named pipe réservé à votre session) pour
respecter sa file DDC et son retour automatique ; sinon la commande pilote les
écrans elle-même.

## Écrans compatibles

ScreenPilot pilote les écrans qui répondent en DDC/CI, en HDMI, DisplayPort ou
USB-C. Testé avec un ASUS ProArt PA27A et un ViewSonic VX3276-QHD.

- **Pas de DDC/CI** : la plupart des TV, les adaptateurs DisplayLink, beaucoup
  de docks, hubs MST et KVM. L’écran apparaît grisé.
- **Codes de source non standard** (LG, certains Dell) : ajoutez le code dans
  Réglages > Écrans ; le mode Avancé aide à le trouver.
- **Écran qui n’écoute plus après avoir quitté une entrée** : ScreenPilot le
  signale (« retour impossible depuis ce PC ») ; revenez-y par son menu.
- **Fenêtre lancée en administrateur au premier plan** : Windows ne transmet
  pas la molette (protection UIPI) ; les raccourcis clavier fonctionnent.

## Confidentialité

- **Rien ne quitte votre PC**, sauf la vérification des mises à jour auprès de
  GitHub. Pas de compte, pas de télémétrie.
- **Réglages** : `%APPDATA%\ScreenPilot\config.json`, lisible et modifiable
  (un fichier illisible est mis de côté, jamais écrasé).
- **Journaux et cache** : `%LOCALAPPDATA%\ScreenPilot\` ; ils décrivent les
  commandes DDC (écran, code, valeur, durée), rien d’autre.

## Développement

Il faut le SDK .NET 8. Le lanceur console `screenpilot.com` est compilé en
NativeAOT et demande en plus les outils C++ de Visual Studio (Build Tools).

```powershell
git clone https://github.com/lfpoulain/ScreenPilot.git
cd ScreenPilot
dotnet test
dotnet run --project src/ScreenPilot.App                     # l’app dans la zone de notification
dotnet run --project src/ScreenPilot.App -- --fake-monitors  # sans matériel, avec trois écrans simulés
dotnet run --project src/ScreenPilot.App -- list --fake-monitors
```

Une release se construit avec `./build/release.ps1 -Version 1.2.0` (paquets
locaux dans `artifacts/releases`). Pousser un tag `vX.Y.Z` lance le workflow
**Release**, qui publie l’installeur, la version portable et les paquets de
mise à jour sur GitHub.

```text
ScreenPilot/
├── src/
│   ├── ScreenPilot.Core/     # DDC/CI (dxva2, WMI), file par écran, registre, config, profils, traduction
│   ├── ScreenPilot.App/      # WPF : zone de notification, flyout, OSD, réglages, raccourcis, molette, CLI, pipe
│   └── ScreenPilot.Shim/     # screenpilot.com : lanceur console natif
├── tests/                    # xUnit, backend DDC simulé, capabilities réelles en fixtures
├── build/release.ps1         # publication + Velopack
├── docs/                     # guide de test, images
└── .github/workflows/        # CI, Release
```

Toute la valeur de l’app tient dans `ScreenPilot.Core` : une seule file DDC par
écran, des délais minimaux entre commandes, des nouveaux essais, et jamais
d’appel DDC sur le thread de l’interface.

## Documentation

| Document | Contenu |
|---|---|
| [Guide de test](docs/TESTING.md) | vérifications manuelles avant une release |
| [Décisions](DECISIONS.md) | choix techniques et leurs raisons, étape par étape |
| [Journal des modifications](CHANGELOG.md) | nouveautés de chaque version |
| [Contribuer](CONTRIBUTING.md) | environnement, tests, style, pull requests |
| [Sécurité](SECURITY.md) | signalement privé d’une faille |
| [Composants tiers](THIRD_PARTY_NOTICES.md) | bibliothèques incluses et leurs licences |

## Licence

ScreenPilot est distribué sous la licence
**[PolyForm Noncommercial 1.0.0](LICENSE)**. En résumé, le texte de la licence
faisant foi :

**Autorisé, pour tout usage non commercial** : l’utiliser à titre personnel ou
au sein d’un organisme non lucratif, d’enseignement ou public ; étudier le
code, le modifier et le redistribuer, avec les termes de la licence et la ligne
`Required Notice:` du fichier [LICENSE](LICENSE).

**Non autorisé sans accord séparé de l’auteur** : tout usage commercial
(vente, intégration à un produit ou service payant, usage pour l’activité
d’une entreprise), sous-licence ou transfert de licence.

Le logiciel est fourni tel quel, sans garantie. ASUS, ProArt, ViewSonic, LG et
Dell sont des marques de leurs propriétaires respectifs ; ScreenPilot n’est
affilié à aucun d’eux.
