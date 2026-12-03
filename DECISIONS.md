# Décisions

Une ligne par décision prise hors de la spec, la plus récente en bas.

## Étape 1 – Noyau DDC + CLI

- CLI dans l'exe WPF (WinExe) : `AttachConsole(ATTACH_PARENT_PROCESS)` si aucune sortie n'est héritée. Limite connue : lancé sans redirection depuis cmd/PowerShell, le shell n'attend pas un exe GUI (invite rendue tout de suite, `$LASTEXITCODE` inutilisable) ; avec un pipe ou une redirection (`| Out-String`, `> f.txt`, scripts), il attend et le code de sortie est fiable. À trancher avant l'étape 5 : stub console `screenpilot.com` à côté de l'exe ou acceptation de la limite.
- Sortie redirigée écrite en UTF-8 sans BOM (accents et `--json`) ; console réelle en Unicode natif, sans toucher à la page de code du terminal parent.
- Pas de named pipe à l'étape 1 : le CLI pilote le DDC lui-même (relais vers l'app à l'étape 5).
- « 3 essais avec backoff 100/200/400 ms » lu comme 1 tentative + 3 nouveaux essais (4 au total), puisqu'il y a trois délais.
- Détection DDC à la demande, une fois par énumération : capabilities en cache = écran pilotable sans échange ; sinon lecture des capabilities puis d'une luminosité. Un écran muet coûte ~1,4 s d'essais et ne doit pas retarder les commandes sur les autres.
- Clé d'écran : si l'EDID n'a pas de numéro de série (vide ou « 0 »), on prend l'UID de l'instance Windows (`GSM-5B7F-UID4357`), stable tant que l'écran reste sur le même port. Repli sans EDID du tout : `CAPS-<modèle>-<index>`.
- Caractères hors `[A-Za-z0-9_.]` remplacés par `_` dans la clé, le « - » étant le séparateur.
- Un code de source nu est toujours lu en hexa (`11` = HDMI1), comme les clés de la config ; un nom MCCS est aussi accepté (`HDMI1`).
- Source annoncée absente de la liste des capabilities : envoyée quand même, simplement loguée.
- Résolution d'écran : index, clé, nom EDID ou modèle, sans casse ; un nom porté par deux écrans est refusé (« ambigu ») et il faut passer la clé.
- `brightness <écran>` sans valeur = lecture ; valeur relative bornée à [0, max annoncé]. Les bornes min/max par écran de la config arrivent avec l'étape 3/4.
- Source courante : octet bas retenu, valeur brute conservée dans l'état et loguée si des bits de poids fort sont présents.
- Écran non pilotable visé par `input` / `brightness` : code 2 (pas de réponse DDC), comme un écran muet.
- Paramètres retirés de la fenêtre de réglages : « API locale, MQTT » (hors périmètre v1).
- Publication non compressée (155 Mo) : `EnableCompressionInSingleFile` diviserait la taille par ~2 mais décompresse à chaque lancement, ce qui pénalise le CLI. À réévaluer avec Velopack (étape 6).
- Dépendances ajoutées : Serilog (Core), Serilog.Sinks.File, System.CommandLine 2.0.0, System.Management ; xUnit pour les tests. Toutes listées dans la stack.

## Étape 2 – Zone de notification + flyout

- Versions : WPF-UI 4.0.3 et H.NotifyIcon.Wpf 2.3.0 (versions établies, pas les toutes dernières).
- Mode app si aucun argument ou seulement `--fake-monitors` ; tout autre argument = CLI. `App.xaml` compilé en Page pour que `Program.Main` reste le seul point d'entrée.
- Instance unique : mutex `Local\ScreenPilot.Instance` (`ScreenPilot.Fake` en mode simulé, pour pouvoir les lancer côte à côte). Un second lancement sans argument ouvre le flyout de la première instance via un événement nommé, puis quitte. Le relais des arguments CLI attend le named pipe (étape 5) : d'ici là, CLI et app parlent DDC chacun de leur côté.
- Icônes générées (glyphe écran + soleil) : blanche ou foncée selon le thème de la barre des tâches (`SystemUsesLightTheme`), mise à jour sur `WM_SETTINGCHANGE`/`ImmersiveColorSet`. Entrées .ico en DIB 32 bits (PNG seulement en 256 px) car System.Drawing ne lit pas les petites entrées PNG.
- Flyout : `FluentWindow` acrylique, 380 px, ancré dans le coin de la zone de travail de l'écran sous le curseur, côté barre des tâches (bas, haut, gauche gérés). Positionné en pixels physiques puis une seconde fois après le changement de DPI éventuel.
- Clic sur l'icône pendant que le flyout est ouvert : la perte de focus le ferme d'abord ; un clic dans les 300 ms suivant une fermeture ne le rouvre pas (sinon il clignote).
- Slider : écriture fusionnée via `CommandService.SetBrightnessLiveAsync`, état mis à jour tout de suite ; pas de relecture après chaque geste (seulement à l'ouverture). Pendant 1 s après un geste, une relecture n'écrase pas le slider.
- Slider « tous les écrans » : moyenne des pourcentages. Mode identique = même pourcentage partout. Mode proportionnel = chaque écran garde son rapport au pourcentage moyen, mesuré au début du geste (instantané remis à zéro après 1 s d'inactivité). Réglage non persisté avant l'étape 3.
- Molette au-dessus d'une carte = ±5 (accélération et bornes à l'étape 4).
- Chips de source : sources annoncées dans l'ordre de l'écran ; une source active hors liste (codes constructeur) reçoit sa propre chip. Changement optimiste, annulé si l'écran ne répond pas.
- Écran qui disparaît après un changement de source : sa carte disparaît à la ré-énumération suivante. La carte « sur autre source » avec bouton retour est reportée à l'étape 5, avec le retour automatique (il faut garder le handle de l'ancien écran au-delà de la ré-énumération).
- Ré-énumération sur `WM_DISPLAYCHANGE` et réveil (`WM_POWERBROADCAST`, PBT_APMRESUMEAUTOMATIC/SUSPEND) reçus par une fenêtre top-level cachée, debounce 2 s ; aussi depuis le menu « Rafraîchir les écrans ».
- RAM : objectif < 60 Mo atteint en compactant le GC et en rendant la plage de travail 5 s après fermeture du flyout ou fin d'énumération. Mesuré en Release : 2 Mo au repos, 36 Mo flyout ouvert (plage de travail privée, colonne du Gestionnaire des tâches). CPU au repos : 0 ms sur 10 s.
- `--render-flyout <png> [--theme light|dark]` (Debug uniquement) : rend le flyout hors écran pour vérifier la mise en page sans cliquer.
- Menu clic droit réduit à : rafraîchir, ouvrir les logs, quitter. Profils et réglages arriveront avec leurs étapes.

## Étape 3 – Réglages + config

- Modèle de config complet dès maintenant (profils, raccourcis, luminosité, molette), conforme à l'exemple de la spec ; seuls les noms, sources et la bascule proportionnelle du flyout sont utilisés à cette étape.
- Source en config : chaîne (« "Mac" ») si seul le nom est défini, objet sinon (`hidden`, `manual`). `manual` ajouté pour distinguer une source saisie à la main d'une source annoncée renommée. Les entrées sans effet (nom vide, visible, non manuelle) sont retirées à l'écriture.
- Clés de source normalisées en hexa majuscule sur deux chiffres (`0x12`, `12`, `0c` → `12`, `0C`).
- Config illisible : copiée en `config.invalide-<date>.json`, valeurs par défaut utilisées, rien d'écrasé avant la première modification.
- Config d'une version plus récente (`schemaVersion` > 1) : lue, jamais réécrite (lecture seule signalée dans les réglages).
- Fichier sans `schemaVersion` = version 0, migré en 1 et réécrit. Les migrations agissent sur le JSON brut, version par version.
- Pas d'écriture tant que l'utilisateur ne modifie rien : le fichier n'est créé qu'à la première modification.
- Saisie de nom enregistrée 400 ms après la dernière frappe (et à la fermeture de la fenêtre) ; cases et ajouts enregistrés tout de suite. Pas de bouton Enregistrer, comme dans les Paramètres de Windows.
- Pas de rechargement si le JSON est modifié à la main pendant que l'app tourne : relancer l'app. Le CLI relit la config à chaque appel.
- Le CLI ne modifie jamais la config. Résolution d'écran : index, clé, nom choisi, puis nom EDID ou modèle. Résolution de source : nom choisi, nom MCCS, puis code hexa.
- Une source active masquée reste affichée (chip active) tant que l'écran est dessus.
- « Lancer avec Windows » : valeur `ScreenPilot` sous `HKCU\…\Run` pointant vers l'exe courant ; le registre est la seule source de vérité. Si l'entrée vise un autre exe (app déplacée, build de dev), la page Général le signale.
- Réglages : pages Écrans et Général. Bornes min/max de luminosité, raccourcis, profils, langue et API viendront avec leurs étapes. Pages fournies à la NavigationView par un `IServiceProvider` minimal, sans conteneur d'injection.
- `SCREENPILOT_CONFIG` : chemin de config alternatif (tests, démos) ; `--render-settings` / `--render-general` (Debug) rendent les réglages dans un PNG.

### Correctifs après test

- Réglages qui ne défilaient pas : la NavigationView WPF-UI enveloppe déjà chaque page dans un `DynamicScrollViewer`. Le ScrollViewer de la page recevait une hauteur infinie, ne défilait jamais et captait pourtant la molette. Les pages n'ont plus de ScrollViewer propre ; la barre de défilement WPF-UI apparaît au survol.
- Flyout qui débordait sous la barre des tâches (≈ 80 px) : pendant `SizeChanged`, la fenêtre Windows n'est pas encore redimensionnée (SizeToContent), et sa hauteur périmée servait au calcul. La position utilise désormais la taille WPF convertie en pixels.
- Flyout : écran cible mémorisé à l'ouverture (il ne suit plus le curseur tant qu'il est ouvert), fenêtre cachée posée sur cet écran avant affichage, recalage sur `DpiChanged`, hauteur plafonnée à la zone de travail avec défilement de la liste au-delà. La molette au-dessus d'une carte reste réservée à la luminosité (spec) : on défile avec la barre ou entre les cartes.
- Largeur du flyout fixée à 460 DIP, celle qu'imposait déjà le style WPF-UI (largeur minimale) malgré les 380 demandés.

## Étape 4 – Luminosité clavier et molette

- Config v2 : migration 1 → 2 qui ajoute les quatre raccourcis de luminosité par défaut (Ctrl+Alt+Haut/Bas, avec Maj pour le pas fin) sans écraser une combinaison existante. Une config neuve les a d'office ; des raccourcis supprimés par l'utilisateur restent supprimés.
- Commandes de raccourci = syntaxe CLI : `brightness [écran] +step|-step|+fineStep|-fineStep|+N|-N`. L'écran est écrit par sa clé (stable même si on le renomme) quand on le choisit dans les réglages.
- `BrightnessController` dans le noyau (testable) : cible cumulée localement, oubliée après 2 s sans geste (on repart alors de l'état connu) ; lecture préalable seulement si la luminosité est inconnue ; un verrou par écran pour que deux crans rapides ne partent pas de la même base.
- Accélération : plus de 3 gestes en 300 ms, tous gestes confondus (répétition de touche ou crans de molette) = pas doublé. Le pas fin n'est jamais accéléré.
- Bornes min/max en % du maximum annoncé par l'écran, appliquées au clavier, à la molette et à la molette sur une carte du flyout. Un écran déjà hors bornes n'est jamais déplacé dans le sens contraire du geste. Le slider du flyout n'est pas borné (geste explicite). En butée, l'OSD s'affiche mais rien n'est écrit.
- Molette globale : modificateurs configurés exactement (Ctrl+Alt par défaut) ; Maj en plus = pas fin. Molettes haute résolution cumulées par crans de 120. Les crans captés sont consommés.
- Molette sur l'icône : rectangle de l'icône lu (`Shell_NotifyIconGetRect`, appel vers l'Explorateur) au survol de l'icône seulement, jamais dans le callback du hook ; oublié à chaque ré-énumération. Icône rangée dans le menu de débordement : non géré. Elle vise la même cible que les autres gestes (écran sous le curseur = celui de la barre des tâches).
- Hook installé seulement si la molette globale ou celle de l'icône est activée.
- Raccourcis : `RegisterHotKey` sur une fenêtre message-only, sans MOD_NOREPEAT. Une combinaison sans modificateur n'est acceptée que pour F13 à F24. Pendant la saisie d'une combinaison dans les réglages, tous les raccourcis sont suspendus (sinon Windows les intercepte avant la fenêtre).
- Raccourcis de source et de profil : analysés et conservés, affichés en lecture seule dans les réglages ; exécution à l'étape 5.
- OSD : fenêtre transparente non activable et traversée par la souris, une par écran (« tous les écrans » en montre une sur chacun), en bas au centre à 48 DIP de la zone de travail, masquée après 1,5 s. Fond plein (l'acrylique ne s'affiche pas sur une fenêtre jamais active). Pas d'OSD pour la molette sur une carte du flyout.

## Étape 5 – Profils, sources, retour automatique, named pipe

- Profils : luminosité appliquée avant la source (un changement de source peut faire disparaître l'écran) ; écran absent ou non pilotable ignoré et signalé ; source déjà active non renvoyée. « Créer depuis l'état actuel » relit d'abord chaque écran.
- Renommer un profil met à jour les raccourcis qui le visent. La page Raccourcis se recharge quand la liste des profils change ailleurs, sinon elle réécrirait les anciennes commandes.
- Retour automatique : par écran (`autoRevertSeconds`, 5 à 60 s, désactivé par défaut), appliqué à tout changement de source fait par l'app (flyout, raccourci, profil, CLI transmise à l'app), pas seulement à l'écran qui affiche l'app : c'est prévisible et c'est ce que vérifie le critère d'acceptation. Une seule fenêtre de confirmation pour tous les écrans en attente, sur un écran resté visible (le principal s'il n'a pas basculé, sinon un autre). La fermer par la croix = garder. Plusieurs bascules successives : retour vers la source d'origine.
- CLI sans app : pas de retour automatique ni d'OSD (pas d'interface pour confirmer).
- Écran détaché : un écran qui disparaît de l'énumération moins de 90 s après un changement de source fait d'ici garde son handle dxva2 (`Retain`/`Release` sur le backend) et sa file. Sa carte affiche « Sur une autre source » avec « Revenir sur <source> ». En cas d'échec : « Retour impossible depuis ce PC… ». Il disparaît quand il revient dans l'énumération ; sinon il reste jusqu'au redémarrage de l'app. Un écran simplement débranché n'est pas gardé.
- Source de retour : celle lue avant le changement (relue si inconnue, ce qui coûte une lecture DDC).
- Named pipe : `ScreenPilot.Cli.<utilisateur>.<session>`, `PipeOptions.CurrentUserOnly`, un message JSON préfixé par sa longueur dans chaque sens. Le CLI teste d'abord le mutex de l'app (aucune attente si elle ne tourne pas), sinon connexion en 1,5 s au plus ; en cas d'échec, exécution locale. L'aide, les erreurs de syntaxe et `--fake-monitors` restent locaux.
- Côté app, les commandes CLI s'exécutent sur le registre et les files de l'app, sans ré-énumération ; changement de source et profils passent par le thread UI (retour automatique, OSD).
- OSD de message (2 s, en bas au centre de l'écran sous le curseur) pour les changements de source et les profils déclenchés hors du flyout.
- Code de sortie du CLI lancé sans redirection : réglé à l'étape 6 par le lanceur `screenpilot.com`.
- Correctif : la source connue d'un écran est oubliée à chaque énumération (il a pu revenir seul, Mac débranché), et un profil dont la source semble déjà active la vérifie sur l'écran avant de ne rien envoyer.

## Étape 6 – Finitions

- Sélecteur de profils façon Win+P (commande `profiles`, Ctrl+Alt+P ajouté par la migration 2 → 3 si libre) : pas d'application au relâchement des touches (contrairement à Alt+Tab), pour éviter de changer de source par erreur ; Entrée, clic ou 1-9 appliquent. Le profil suivant le dernier appliqué est présélectionné. Les raccourcis directs vers un profil restent possibles.
- Touches de fonction seules (F1 à F24) acceptées comme raccourcis ; Windows refuse F12 seule (débogueur), signalé dans la page.
- Écran interne : décorateur `InternalPanelBackend` autour du backend DDC ; une dalle trouvée dans `WmiMonitorBrightness` répond aux lectures/écritures de 0x10 via WMI, refuse les autres codes et annonce des capabilities minimales. Même file, même cumul, même OSD que le DDC. Testé avec un faux WMI seulement (poste fixe sans dalle interne).
- Mode avancé : lecture/écriture de n'importe quel code VCP (page Avancé, `screenpilot vcp`). Une écriture de 0x60 ou 0x10 passe par les chemins habituels (retour automatique, état).
- Traduction : façon gettext, le texte français sert de clé (`L.T`, `L.F`), anglais dans `L.English`, retour au français si une traduction manque. Le XAML n'est pas modifié : en anglais, l'arbre de chaque fenêtre est parcouru après ses mises en page (WPF ne diffuse `Loaded` qu'aux éléments qui l'écoutent, et les valeurs posées par un DataTemplate ne sont pas « locales »). Langue appliquée au démarrage, bouton « Redémarrer ». La CLI reste en français.
- Mises à jour : Velopack 1.2.0, source = releases GitHub du dépôt (`UpdateRepository` dans le csproj, vide = désactivé). Vérification 1 min après le démarrage puis toutes les 6 h, téléchargement silencieux, installation à la fermeture (`WaitExitThenApplyUpdates`) ou tout de suite depuis Général. Inactif hors installation Velopack (build de dev).
- `screenpilot.com` : lanceur NativeAOT (1,7 Mo) qui relaie à `screenpilot.exe` et rend son code de sortie ; sans argument il lance l'app sans attendre. Option PATH dans Général, retirée à la désinstallation avec l'entrée de démarrage.
- Runtime embarqué épinglé au correctif 8.0.33 (`RuntimeFrameworkVersion`) : celui du SDK de la machine de build a une vulnérabilité connue.
- Release : `build/release.ps1` (tests, publication, `.com`, `vpk pack`, et avec `-Publish` deltas + `vpk upload`), lancé par le workflow sur un tag `vX.Y.Z`. Paquet `ScreenPilot` : installé dans `%LOCALAPPDATA%\ScreenPilot` (à côté des journaux et du cache, effacés à la désinstallation ; la config reste dans `%APPDATA%`).
- Exe non signé (pas de certificat Authenticode) : SmartScreen prévient au premier lancement, documenté dans le README.
- Thème des fenêtres : `WindowTheme.Attach` applique le mode sombre DWM à chaque `FluentWindow` (WPF-UI ne le fait que pour `Application.MainWindow`, absente ici) ; sans lui, Mica et acrylique sont calculés en clair sous une interface sombre.
- Fonds : Mica pour les réglages (fenêtre durable, comme les Paramètres de Windows), acrylique pour le flyout, le sélecteur et le retour automatique (fenêtres passagères).
- Pages des réglages : `Foreground` posé sur chaque `Page` (la Frame de la NavigationView coupe l'héritage, d'où des titres noirs). Couleurs pilotées par un style ou un trigger : `TextBlock` standard, le `ui:TextBlock` imposant la sienne.

## macOS – plan

Réécriture native (Swift, barre des menus), dans `macos/` ; même format de config, mêmes profils, mêmes commandes `screenpilot`. Mac Apple Silicon uniquement, app signée Developer ID et notarisée.

1. Noyau DDC (IOAVService) + CLI : `list`, `input`, `brightness`, `caps`, `vcp`.
2. App de barre des menus : panneau façon flyout (cartes, slider, sources, tous les écrans), config partagée.
3. Raccourcis globaux, molette avec modificateur, OSD.
4. Profils, sélecteur de profils, retour automatique.
5. Réglages, relais du CLI vers l'app.
6. Release : app signée et notarisée, `.dmg`, mises à jour Sparkle depuis les releases GitHub.

## macOS – Étape 1 – Noyau DDC + CLI

- Swift Package sans dépendance (`macos/Package.swift`) : bibliothèque `ScreenPilotCore`, exécutable `screenpilot`, tests XCTest ; macOS 13 minimum (MenuBarExtra à l'étape 2). Compilé et testé par un runner GitHub macOS : le poste de dev est sous Windows, les essais réels se font sur le Mac de l'utilisateur.
- DDC par `IOAVServiceCreateWithService` / `IOAVServiceReadI2C` / `IOAVServiceWriteI2C` (API privée d'IOKit, celle de MonitorControl, Lunar et m1ddc), déclarées dans une petite cible C (`CIOAVService`) pour un appel au format C.
- Écrans trouvés dans le registre IOKit : chaque `DCPAVServiceProxy` de `Location = External` est rattaché au framebuffer (`AppleCLCD2` / `IOMobileFramebufferShim`) qui le précède, dont `DisplayAttributes` donne fabricant, produit, série et nom. L'écran intégré d'un portable est ignoré (luminosité système, pas de DDC).
- Clé d'écran au format Windows : `AUS-2760-<série>` (code produit en hexa sur 4 chiffres, série alphanumérique de l'EDID, sinon série numérique, sinon `PORT<n>`), pour qu'une config se lise des deux côtés.
- Trames : lecture `82 01 code` avec somme de contrôle sur 0x6E seul, écriture `84 03 code hi lo` et capabilities `83 F3 off` sur 0x6E ^ 0x51 (spec) ; c'est la variante éprouvée par MonitorControl sur Apple Silicon. Réponse vérifiée (opcode, code, somme 0x50) avant d'être acceptée : une réponse invalide part en nouvel essai.
- Attente de 50 ms entre la demande et la lecture I2C, en plus des délais de la file (50 ms, 100 ms après écriture, essais à 100/200/400 ms), repris du noyau Windows.
- File par écran : un thread et une condition, ordre FIFO, écritures fusionnées ; l'appelant attend par `async/await` sans bloquer.
- Config lue dans `~/Library/Application Support/ScreenPilot/config.json` (`SCREENPILOT_CONFIG` pour en choisir une autre), mêmes noms de champs que sous Windows ; clés inconnues ignorées. Lecture seule à cette étape.
- Cache des capabilities dans `~/Library/Caches/ScreenPilot/capabilities/`, une entrée par clé d'écran.
- Journal DDC sur la sortie d'erreur avec `SCREENPILOT_DEBUG=1` (fichiers de journaux avec l'app, étape 2).
- Essai réel (MacBook Air Apple Silicon, PA27A derrière un dock USB-C) : écran trouvé et identifié, mais chaque écriture I2C est refusée par macOS (`0xE0114102`) : le dock ne transmet pas le DDC. Pas de branchement direct disponible ; la suite se développe sur écrans simulés, l'essai DDC réel reste à faire.
- La clé de l'écran diffère selon le branchement (`AUS-2762-…` sur ce Mac, `AUS-2760-…` sous Windows) : l'EDID annonce un code produit par entrée. Une config copiée de Windows ne retrouve donc pas forcément ses écrans ; rapprochement à voir avec les réglages (étape 5).

## macOS – Étape 2 – App de barre des menus

- SwiftUI `MenuBarExtra` en style fenêtre : panneau façon Centre de contrôle, sans icône dans le Dock (`LSUIElement`, et politique « accessory » quand l'exécutable est lancé hors paquet).
- Exécutable `ScreenPilotApp` : `ScreenPilot` et `screenpilot` se confondraient sur un disque insensible à la casse. Paquet `ScreenPilot.app` assemblé par `macos/scripts/build-app.sh` (signature ad hoc ; Developer ID et notarisation à l'étape 6), identifiant `io.github.lfpoulain.screenpilot`.
- Panneau : une carte par écran (nom, nom EDID s'il est renommé, slider de luminosité, chips de source), carte « Tous les écrans » (identique ou proportionnel, mêmes règles que sous Windows 1.0.2 : `ProportionalLink`), écrans sans DDC grisés avec la raison.
- Slider : écritures fusionnées à 10/s par la file de l'écran, la carte se met à jour tout de suite ; relecture de l'état à chaque ouverture du panneau.
- Écrans branchés ou débranchés : `CGDisplayRegisterReconfigurationCallback`, ré-énumération 1,5 s après le dernier changement.
- Bouton réglages provisoire : ouvre le dossier de la config dans le Finder (fenêtre de réglages à l'étape 5). Interface en français seulement pour l'instant.
- Config : écriture atomique (fichier temporaire puis remplacement) ; seule l'option « Proportionnel » est modifiée à cette étape.
- Journal dans `~/Library/Logs/ScreenPilot/screenpilot.log` pour l'app (en plus de `SCREENPILOT_DEBUG=1`).

## macOS – Étapes 3 à 6 (faites d'une traite, essais réels groupés à la fin)

- Ordre revu à la demande de l'utilisateur : tout est écrit puis testé en une fois sur le Mac. Chaque bloc est compilé et testé par le runner macOS avant le suivant.
- Raccourcis globaux par `RegisterEventHotKey` (Carbon) : aucune autorisation demandée. Format de la config Windows (`Ctrl+Alt+Up`) : Alt = ⌥ Option, `Win` lu comme ⌘. Touches par code physique (`kVK_*`) : les lettres suivent leur place sur un clavier QWERTY (A et Q, Z et W, M diffèrent en AZERTY) ; flèches, chiffres, F1-F20 sont sûrs. F1-F20 acceptées seules, comme sous Windows (F21-F24 n'existent pas sur Mac).
- Raccourci déjà pris par une autre app : refusé par Carbon, signalé dans la page Raccourcis. Un raccourci système peut aussi l'emporter sans erreur.
- Pendant la saisie d'une combinaison dans les réglages, tous les raccourcis sont désenregistrés, sinon ils captureraient la frappe.
- Molette avec modificateur : interception `CGEventTap` (autorisation « Accessibilité », redemandée par macOS à chaque nouvelle signature de l'app). Cran consommé ; Maj en plus = pas fin. Défilement continu (trackpad, Magic Mouse) : un cran tous les 24 points. Sens physique conservé même en défilement « naturel ».
- Molette sur l'icône de la barre des menus : pas reprise (MenuBarExtra ne reçoit pas la molette).
- Cible « sous le curseur » ou « fenêtre active » : écran DDC retrouvé côté CoreGraphics par fabricant, modèle et série numérique de l'EDID. Curseur sur l'écran du Mac (sans DDC) : tous les écrans externes pilotables. La luminosité de l'écran intégré reste aux touches du Mac.
- OSD en haut à droite de l'écran concerné, comme les notifications de macOS récents ; plusieurs écrans réglés d'un coup : un seul OSD « N écrans ».
- Écran détaché : gardé 90 s après un changement de source s'il disparaît de macOS, avec sa file et son service IOAV, pour le ramener depuis le panneau ou le CLI. Que le service IOAV d'un écran disparu accepte encore une écriture reste à vérifier sur un vrai Mac ; sinon le panneau dit « retour impossible depuis ce Mac ».
- Retour automatique et sélecteur de profils : fenêtres flottantes sans bordure, fond flouté, clavier comme sous Windows (Entrée garde, Échap revient ; flèches, Tab, 1-9, Échap dans le sélecteur).
- Réglages : fenêtre AppKit + SwiftUI ouverte par le panneau ; l'app prend une icône dans le Dock tant qu'elle est ouverte. Pas de scène SwiftUI `Settings` (l'ouvrir depuis une app de barre des menus est peu fiable selon les versions de macOS).
- Lancement à l'ouverture de session : `SMAppService.mainApp` (depuis ScreenPilot.app uniquement).
- Commande `screenpilot` : dans `ScreenPilot.app/Contents/Helpers/`. La mettre dans le PATH demande un lien dans `/usr/local/bin` (mot de passe administrateur) : la commande est proposée à copier plutôt que d'élever les droits depuis l'app.
- Relais du CLI vers l'app : socket Unix `~/Library/Application Support/ScreenPilot/cli.sock` (droits 600), trames longueur + JSON. Aide, `--version` et `--fake-monitors` restent locaux ; l'app simulée n'ouvre pas de socket.
- Une seule instance : une deuxième app lancée se retire.
- Interface en français seulement sur Mac pour l'instant (la version Windows a aussi l'anglais).
- Publication : job macOS ajouté au workflow de release, après la version Windows, dans la même release (`ScreenPilot-mac.dmg`, `appcast.xml`). App signée Developer ID avec runtime renforcé, image disque notarisée et agrafée. Sans les secrets, le job publie une image signée ad hoc, sans mises à jour.
- Mises à jour : Sparkle 2, flux `releases/latest/download/appcast.xml`. Clé EdDSA : graine de 32 octets en secret GitHub (`SPARKLE_PRIVATE_KEY`) ; clé publique calculée au build et inscrite dans l'Info.plist ; signature par CryptoKit (`scripts/ed25519.swift`), sans les outils de Sparkle. Build de développement sans clé : vérification coupée.
- Le code Mac vit sur la branche `macos` ; le job de release ne sert qu'une fois la branche fusionnée dans `main`.

## Matériel constaté sur le poste de dev

- ASUS PA27A : clé `AUS-2760-<série>` (code produit 2760, pas 27A1), sources `0F 10 11 12 13`, source courante `0x0F` (max annoncé 0x14), luminosité 50/100. Lectures et écritures OK.
- ViewSonic VX3276-QHD : `VSC-E635-<série>`, capabilities en minuscules (`0a 0c`), modèle annoncé « RTK ».
- KNH monitor : `KNH-2A3B-<série>`, aucune réponse DDC (Win32 0xC0262582) → non pilotable.
