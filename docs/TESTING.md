# Guide de test manuel

À dérouler avant une release, sur un vrai poste. Les tests automatiques
(`dotnet test`) couvrent le noyau avec des écrans simulés ; ce guide couvre ce
qu’ils ne voient pas : le matériel, Windows et l’interface.

Écran de référence : **ASUS ProArt PA27A** (sources `0F 10 11 12 13`, sur DP1
`0F`). Adaptez les noms à vos écrans ; notez les écrans utilisés dans la
release ou la pull request.

Avant de commencer : quittez ScreenPilot s’il tourne, notez la source et la
luminosité de chaque écran pour les remettre à la fin.

## 1. Ligne de commande (app fermée)

| # | Action | Attendu |
|---|---|---|
| 1.1 | `screenpilot list` | Le PA27A apparaît avec ses 5 sources, source DP1 (0F), sa luminosité. Code 0. |
| 1.2 | `screenpilot brightness ProArt +10` puis `-10` | La luminosité monte puis revient. Code 0. |
| 1.3 | `screenpilot input ProArt HDMI9` | Message « Source invalide ». Code 3. |
| 1.4 | `screenpilot brightness Inexistant` | « Écran introuvable », liste des écrans. Code 1. |
| 1.5 | `screenpilot caps ProArt --json` | JSON avec `model` et la liste `vcp`. |

Le code de sortie se lit avec `$LASTEXITCODE` dans PowerShell, directement
(sans pipe) grâce à `screenpilot.com`.

## 2. Zone de notification et flyout

| # | Action | Attendu |
|---|---|---|
| 2.1 | Lancer ScreenPilot | Icône dans la zone de notification, adaptée au thème de la barre des tâches. |
| 2.2 | Clic gauche sur l’icône | Flyout au-dessus de la barre des tâches, sans la chevaucher, sur l’écran du curseur. |
| 2.3 | Cliquer ailleurs | Le flyout se ferme. Un nouveau clic sur l’icône le rouvre (pas de clignotement). |
| 2.4 | Glisser le slider du PA27A | La luminosité suit sans saccade, sans retard qui s’accumule. |
| 2.5 | Molette au-dessus de la carte du PA27A | ±5 par cran. |
| 2.6 | Cliquer HDMI1 puis DP1 | Bascule en moins d’1 s, puis retour. La chip active suit. |
| 2.7 | Écran sans DDC/CI (DisplayLink, TV…) | Carte grisée avec la raison, sans erreur. |
| 2.8 | Boutons Rafraîchir et Réglages de l’en-tête | Ré-énumération ; ouverture des réglages. |

## 3. Clavier et molette

| # | Action | Attendu |
|---|---|---|
| 3.1 | `Ctrl+Alt+Haut` / `Bas`, souris sur le PA27A | ±5 sur le PA27A, OSD en bas au centre de cet écran, masqué après 1,5 s. |
| 3.2 | Touche maintenue | Variation continue, accélérée, sans retard qui s’accumule ; s’arrête au plancher (5 %). |
| 3.3 | `Ctrl+Alt` + molette dans un navigateur | La luminosité change, la page ne défile pas. Sans `Ctrl+Alt`, la page défile normalement. |
| 3.4 | Molette sur l’icône de la zone de notification | La luminosité change (icône visible, pas dans le menu des icônes masquées). |
| 3.5 | Fenêtre lancée en administrateur au premier plan | La molette globale ne marche pas (limite UIPI documentée), les raccourcis clavier si. |

## 4. Profils, sources et retour automatique

| # | Action | Attendu |
|---|---|---|
| 4.1 | Réglages > Profils : créer « Test » depuis l’état actuel | Le profil reprend la source et la luminosité de chaque écran. |
| 4.2 | `Ctrl+Alt+P`, nouvel appui, `Entrée` | Sélecteur centré sur l’écran du curseur, passe au suivant, applique ; OSD de confirmation. |
| 4.3 | Réglages > Écrans > PA27A : retour automatique 10 s ; passer sur HDMI1 sans confirmer | Fenêtre « Garder cette source ? » sur un autre écran ; retour sur DP1 au bout de 10 s. |
| 4.4 | Même chose en cliquant **Garder** | Le PA27A reste sur HDMI1. Le remettre sur DP1. |
| 4.5 | Si le PA27A disparaît de Windows en changeant de source | Sa carte reste, « Sur une autre source », bouton **Revenir sur DP1** qui le ramène. |
| 4.6 | Raccourci de source (Réglages > Raccourcis, `Ctrl+Alt+1` → ProArt DP1) | Bascule et OSD. |
| 4.7 | Touche `F13` seule (clavier macro) liée à un profil | Le profil s’applique. |

## 5. Ligne de commande (app lancée)

| # | Action | Attendu |
|---|---|---|
| 5.1 | `screenpilot brightness ProArt +10` | Même résultat qu’en 1.2 ; le journal indique « CLI transmis à l’app ». |
| 5.2 | `screenpilot input ProArt HDMI1` (retour automatique actif) | Bascule, OSD, fenêtre de confirmation de l’app. |

## 6. Robustesse

| # | Action | Attendu |
|---|---|---|
| 6.1 | Débrancher puis rebrancher un écran | L’app ne plante pas ; la carte disparaît puis revient ; noms et réglages conservés. |
| 6.2 | Mise en veille puis réveil | Les écrans sont ré-énumérés ; tout fonctionne. |
| 6.3 | Gestionnaire des tâches au repos (flyout fermé depuis 10 s) | 0 % de processeur, moins de 60 Mo. |
| 6.4 | Lancer ScreenPilot une seconde fois | Pas de seconde instance : le flyout de la première s’ouvre. |

## 7. Réglages, langue, installation

| # | Action | Attendu |
|---|---|---|
| 7.1 | Renommer le PA27A et ses sources | Les noms suivent dans le flyout et la ligne de commande (`screenpilot input <nom> <source>`). |
| 7.2 | Général > Langue : English, **Redémarrer** | Interface en anglais après redémarrage. Revenir au français. |
| 7.3 | Général > Lancer avec Windows, puis ouvrir une session | ScreenPilot démarre en silence dans la zone de notification. |
| 7.4 | Installer `ScreenPilot-win-Setup.exe` | Installation sans droits administrateur, lancement, raccourci dans le menu Démarrer. |
| 7.5 | Publier une version supérieure, attendre ou **Rechercher** | Téléchargement, OSD « prêt », installation à la fermeture ou par **Redémarrer pour installer**. |
| 7.6 | Désinstaller | Plus d’entrée de démarrage ni d’entrée PATH ; la configuration reste dans `%APPDATA%\ScreenPilot`. |

Pour finir, remettez chaque écran sur sa source et sa luminosité d’origine.
