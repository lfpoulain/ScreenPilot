# Journal des modifications

Le format suit [Keep a Changelog](https://keepachangelog.com/fr/1.1.0/) et les
versions suivent [SemVer](https://semver.org/lang/fr/).

## [Non publié]

### Ajouté

- **Version macOS** (Apple Silicon, dossier `macos/`) : panneau dans la barre des menus, raccourcis, molette,
  OSD, profils et sélecteur, retour automatique, réglages, ligne de commande, mises à jour Sparkle. Même
  configuration et mêmes commandes que sous Windows.

## [1.0.2] – 2026-12-03

### Corrigé

- Slider « tous les écrans » en mode proportionnel : les écarts entre écrans
  fondaient à chaque geste jusqu’à disparaître. Les proportions sont désormais
  gardées, même en passant par 0 ou 100 %, jusqu’au réglage d’un écran à part.

## [1.0.1] – 2026-12-03

### Modifié

- Réglages sur fond Mica sombre, comme les Paramètres de Windows ; fenêtre un
  peu plus large.
- Raccourcis : une carte par raccourci, colonnes alignées, erreurs en rouge.
- Sélecteur de profils : sélection discrète avec barre d’accent au lieu d’un
  aplat bleu.
- Général : avertissements de démarrage en bandeaux.

### Corrigé

- Titres des pages de réglages presque noirs sur fond sombre.
- Fonds acrylique et Mica gris clair délavé en thème sombre : le mode sombre
  n’était appliqué qu’à une fenêtre principale, que ScreenPilot n’a pas.
- Textes d’erreur des raccourcis et de la page Avancé qui restaient blancs.

## [1.0.0] – 2026-12-03

Première version publique.

### Ajouté

- **Noyau DDC/CI** : énumération des écrans (dxva2), identification stable par
  l’EDID, lecture des capabilities MCCS (mises en cache), une file de commandes
  par écran avec délais minimaux, nouveaux essais et écritures fusionnées.
- **Zone de notification et flyout** façon Windows 11 : une carte par écran,
  slider de luminosité, chips de source, slider « tous les écrans »
  (identique ou proportionnel), profils en un clic, écrans sans DDC/CI grisés.
- **Luminosité au clavier et à la molette** : `Ctrl+Alt+Haut/Bas`, `Maj` pour
  le pas fin, `Ctrl+Alt` + molette n’importe où, molette sur l’icône,
  accélération, plancher et plafond par écran, OSD façon Windows.
- **Profils** (source + luminosité par écran), **sélecteur de profils** façon
  `Win+P` (`Ctrl+Alt+P`), raccourcis de source et de profil, touches `F1` à
  `F24` seules acceptées.
- **Retour automatique** par écran avec confirmation et compte à rebours ;
  carte « sur une autre source » avec bouton de retour quand l’écran disparaît
  de Windows.
- **Réglages** : écrans (noms, sources masquées ou manuelles, capabilities),
  luminosité, profils, raccourcis, avancé (lecture et écriture VCP), général.
- **Ligne de commande** `screenpilot` (`list`, `input`, `brightness`,
  `profile`, `vcp`, `caps`, `--json`, codes de sortie), transmise à l’app par
  named pipe quand elle tourne ; lanceur console `screenpilot.com` et option
  PATH.
- **Écran interne** d’un portable : luminosité via WMI.
- **Interface en français ou en anglais.**
- **Mises à jour automatiques** depuis les releases GitHub (Velopack, paquets
  différentiels), installeur sans droits administrateur et version portable.

[1.0.2]: https://github.com/lfpoulain/ScreenPilot/releases/tag/v1.0.2
[1.0.1]: https://github.com/lfpoulain/ScreenPilot/releases/tag/v1.0.1
[1.0.0]: https://github.com/lfpoulain/ScreenPilot/releases/tag/v1.0.0
