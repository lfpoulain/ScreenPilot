namespace ScreenPilot.Core;

public static partial class L
{
    /// <summary>Traductions anglaises, clé = texte français exact (XAML et code).</summary>
    private static readonly Dictionary<string, string> English = new(StringComparer.Ordinal)
    {
        // Fenêtres et navigation
        ["Écrans"] = "Displays",
        ["Luminosité"] = "Brightness",
        ["Profils"] = "Profiles",
        ["Raccourcis"] = "Shortcuts",
        ["Avancé"] = "Advanced",
        ["Général"] = "General",
        ["Réglages – ScreenPilot"] = "Settings – ScreenPilot",
        ["ScreenPilot – Garder la source ?"] = "ScreenPilot – Keep this input?",
        ["ScreenPilot – Profils"] = "ScreenPilot – Profiles",

        // Flyout et OSD
        ["Tous les écrans"] = "All displays",
        ["Proportionnel"] = "Proportional",
        ["Garder l'écart de luminosité entre les écrans"] = "Keep the brightness gap between displays",
        ["Aucun écran externe détecté."] = "No external display found.",
        ["Cet écran ne répond pas en DDC/CI."] = "This display does not respond over DDC/CI.",
        ["Détection…"] = "Detecting…",
        ["Non pilotable : DDC/CI désactivé dans le menu de l'écran, ou bloqué par un adaptateur, un dock ou un hub."] =
            "Not controllable: DDC/CI is off in the display menu, or blocked by an adapter, dock or hub.",
        ["Sans réponse. Rafraîchir les écrans depuis le menu pour réessayer."] = "No response. Refresh displays from the menu to retry.",
        ["Sur une autre source."] = "On another input.",
        ["Retour impossible depuis ce PC : l'écran n'écoute plus sur l'entrée qu'il a quittée. Revenez-y depuis son menu."] =
            "Cannot switch back from this PC: the display no longer listens on the input it left. Use its own menu.",
        ["Revenir"] = "Switch back",
        ["DDC/CI indisponible : activez-le dans le menu de l'écran, et évitez adaptateurs et docks."] = "DDC/CI unavailable: enable it in the display menu, and avoid adapters and docks.",
        ["Sans réponse. Rafraîchissez les écrans pour réessayer."] = "No response. Refresh displays to retry.",
        ["Réglages"] = "Settings",
        ["Revenir sur {0}"] = "Switch back to {0}",
        ["Source : {0}"] = "Input: {0}",
        ["Profil « {0} »"] = "Profile “{0}”",
        ["Profil « {0} » introuvable"] = "Profile “{0}” not found",
        ["Appliqué"] = "Applied",
        ["{0}/{1} écran(s) : "] = "{0}/{1} display(s): ",
        ["Aucun profil"] = "No profile",
        ["Créez-en dans Réglages > Profils."] = "Create one in Settings > Profiles.",
        ["Ne change rien"] = "Changes nothing",
        ["Retour impossible : écran introuvable."] = "Cannot switch back: display not found.",
        ["Retour sur {0}"] = "Back to {0}",
        ["Retour impossible depuis ce PC : l'écran n'écoute plus sur l'entrée qu'il a quittée."] =
            "Cannot switch back from this PC: the display no longer listens on the input it left.",
        ["Pas de réponse de l'écran."] = "The display did not respond.",
        ["Écran « {0} » introuvable"] = "Display “{0}” not found",
        ["Source « {0} » inconnue"] = "Unknown input “{0}”",
        ["Écran interne"] = "Built-in display",

        // Retour automatique
        ["Garder cette source ?"] = "Keep this input?",
        ["Garder"] = "Keep",
        ["Revenir maintenant"] = "Switch back now",
        ["{0} : {1} (était {2})"] = "{0}: {1} (was {2})",
        ["Retour automatique dans 1 seconde."] = "Switching back in 1 second.",
        ["Retour automatique dans {0} secondes."] = "Switching back in {0} seconds.",

        // Sélecteur de profils
        ["↑ ↓ ou le raccourci pour choisir · Entrée ou 1-9 pour appliquer · Échap pour annuler"] =
            "↑ ↓ or the shortcut to choose · Enter or 1-9 to apply · Esc to cancel",

        // Menu de l'icône
        ["Réglages…"] = "Settings…",
        ["Aucun profil (Réglages > Profils)"] = "No profile (Settings > Profiles)",
        ["Rafraîchir les écrans"] = "Refresh displays",
        ["Ouvrir les logs"] = "Open logs",
        ["Quitter"] = "Quit",

        // Réglages : écrans
        ["Nommez vos écrans et leurs sources ; ces noms servent dans le flyout, les profils et la ligne de commande. Les modifications sont enregistrées automatiquement."] =
            "Name your displays and their inputs; these names are used in the flyout, profiles and command line. Changes are saved automatically.",
        ["Aucun écran détecté."] = "No display found.",
        ["Configuration en lecture seule"] = "Read-only configuration",
        ["Le fichier de configuration vient d'une version plus récente de ScreenPilot : vos modifications ne seront pas enregistrées."] =
            "The configuration file comes from a newer ScreenPilot: your changes will not be saved.",
        ["Nom"] = "Name",
        ["Retour automatique"] = "Automatic switch-back",
        ["Après un changement de source, demande confirmation et revient sur la source précédente sans réponse, comme le changement de résolution de Windows. Utile si l'écran choisi n'affiche rien."] =
            "After an input change, asks for confirmation and switches back without an answer, like Windows resolution changes. Useful if the chosen input shows nothing.",
        ["Délai"] = "Delay",
        ["Luminosité au clavier et à la molette"] = "Keyboard and wheel brightness",
        ["En % du maximum de l'écran. Le plancher évite de tomber au noir ; le slider du flyout n'est pas borné."] =
            "In % of the display maximum. The floor avoids going black; the flyout slider is not limited.",
        ["Plancher"] = "Floor",
        ["Plafond"] = "Ceiling",
        ["Sources d'entrée"] = "Inputs",
        ["Décochez une source pour la masquer du flyout. Un nom vide garde le nom standard et son code."] =
            "Uncheck an input to hide it from the flyout. An empty name keeps the standard name and code.",
        ["Visible"] = "Visible",
        ["Code"] = "Code",
        ["manuelle"] = "manual",
        ["Retirer cette source manuelle"] = "Remove this manual input",
        ["Source absente de la liste (codes non standard LG, Dell…) : ajoutez son code hexa."] =
            "Input missing from the list (non-standard LG, Dell… codes): add its hex code.",
        ["Code hexa, ex. 1B"] = "Hex code, e.g. 1B",
        ["Ajouter"] = "Add",
        ["Capabilities (MCCS)"] = "Capabilities (MCCS)",
        ["Lire capabilities"] = "Read capabilities",
        ["Copier"] = "Copy",
        ["Cet écran ne répond pas en DDC/CI. Activez DDC/CI dans son menu, ou branchez-le sans adaptateur ni dock. Le renommage reste possible."] =
            "This display does not respond over DDC/CI. Enable DDC/CI in its menu, or connect it without adapter or dock. Renaming still works.",
        ["Cet écran n'a pas répondu à la dernière commande."] = "This display did not answer the last command.",
        ["Code invalide : un octet hexa, par exemple 1B ou 0x90."] = "Invalid code: one hex byte, for example 1B or 0x90.",
        ["La source {0} est déjà dans la liste."] = "Input {0} is already in the list.",
        ["Pas de réponse de l'écran ({0})."] = "No response from the display ({0}).",

        // Réglages : luminosité
        ["Réglage au clavier et à la molette. Les raccourcis se choisissent dans la page Raccourcis ; le plancher et le plafond de chaque écran dans la page Écrans."] =
            "Keyboard and wheel control. Shortcuts are set in the Shortcuts page; each display's floor and ceiling in the Displays page.",
        ["Écran visé"] = "Target display",
        ["Pour les raccourcis sans écran précis et pour la molette."] = "For shortcuts without a specific display, and for the wheel.",
        ["Pas"] = "Step",
        ["Par appui ou par cran de molette."] = "Per key press or wheel notch.",
        ["Pas fin"] = "Fine step",
        ["Avec Maj en plus (raccourci ou molette)."] = "With Shift added (shortcut or wheel).",
        ["Accélération"] = "Acceleration",
        ["Touche maintenue ou molette rapide (plus de 3 crans en 300 ms) : pas doublé."] =
            "Held key or fast wheel (more than 3 notches in 300 ms): double step.",
        ["Molette"] = "Wheel",
        ["Modificateur + molette, n'importe où"] = "Modifier + wheel, anywhere",
        ["La molette ne fait alors pas défiler la fenêtre dessous. Sans le modificateur, elle se comporte normalement."] =
            "The wheel then does not scroll the window below. Without the modifier, it behaves normally.",
        ["Molette sur l'icône de la zone de notification"] = "Wheel over the tray icon",
        ["Sans modificateur."] = "No modifier.",
        ["Fenêtres lancées en administrateur"] = "Windows run as administrator",
        ["Quand une fenêtre lancée en administrateur a le focus, Windows ne transmet pas la molette à ScreenPilot (protection UIPI). Les raccourcis clavier, eux, fonctionnent toujours."] =
            "When a window run as administrator has focus, Windows does not pass the wheel to ScreenPilot (UIPI). Keyboard shortcuts always work.",
        ["Écran sous le curseur"] = "Display under the cursor",
        ["Écran de la fenêtre active"] = "Display of the active window",
        ["Toujours : {0}"] = "Always: {0}",
        ["{0} (non connecté)"] = "{0} (not connected)",
        ["Ctrl + Maj"] = "Ctrl + Shift",
        ["Alt + Maj"] = "Alt + Shift",

        // Réglages : profils
        ["Un profil règle d'un coup la source et la luminosité de plusieurs écrans (« Jour », « Soir », « Mac sur ProArt »). Activable depuis le flyout, le menu de l'icône, un raccourci ou « screenpilot profile <nom> »."] =
            "A profile sets the input and brightness of several displays at once (“Day”, “Evening”, “Mac on ProArt”). Apply it from the flyout, the tray menu, a shortcut or “screenpilot profile <name>”.",
        ["Nouveau profil depuis l'état actuel"] = "New profile from the current state",
        ["Enregistre la source et la luminosité actuelles de chaque écran ; ajustez ensuite."] =
            "Saves each display's current input and brightness; adjust afterwards.",
        ["Nom du profil"] = "Profile name",
        ["Créer"] = "Create",
        ["Aucun profil pour l'instant."] = "No profile yet.",
        ["Écran"] = "Display",
        ["Source"] = "Input",
        ["Appliquer maintenant"] = "Apply now",
        ["Supprimer"] = "Delete",
        ["Donnez un nom au profil."] = "Give the profile a name.",
        ["Un profil « {0} » existe déjà."] = "A profile “{0}” already exists.",
        ["1 écran"] = "1 display",
        ["{0} écrans"] = "{0} displays",
        ["Ne pas changer"] = "Don't change",

        // Réglages : raccourcis
        ["Raccourcis globaux, actifs dans toutes les applications. Cliquez dans un champ puis appuyez sur la combinaison voulue (Retour arrière pour effacer). Une touche de fonction seule (F1 à F24, utile pour un clavier macro ou un Stream Deck) est acceptée. Chaque raccourci règle la luminosité, change la source d'un écran ou applique un profil."] =
            "Global shortcuts, active in every application. Click a field then press the combination (Backspace to clear). A function key alone (F1 to F24, handy for a macro pad or Stream Deck) is accepted. Each shortcut sets brightness, switches a display's input or applies a profile.",
        ["Combinaison"] = "Combination",
        ["Action"] = "Action",
        ["Paramètres"] = "Parameters",
        ["Appuyez sur une combinaison"] = "Press a combination",
        ["Supprimer ce raccourci"] = "Delete this shortcut",
        ["Ajouter un raccourci"] = "Add a shortcut",
        ["Rétablir les raccourcis par défaut"] = "Restore default shortcuts",
        ["Luminosité +"] = "Brightness +",
        ["Luminosité −"] = "Brightness −",
        ["Luminosité + fin"] = "Brightness + fine",
        ["Luminosité − fin"] = "Brightness − fine",
        ["Sélecteur de profils"] = "Profile picker",
        ["Profil précis"] = "Specific profile",
        ["Cible par défaut"] = "Default target",
        ["(profil inexistant)"] = "(missing profile)",
        ["Cliquez dans le champ puis appuyez sur la combinaison"] = "Click the field then press the combination",
        ["Choisissez l'écran et la source"] = "Choose the display and input",
        ["Choisissez un profil (créez-en dans la page Profils)"] = "Choose a profile (create one in the Profiles page)",
        ["Action incomplète"] = "Incomplete action",
        ["Actif · touche réservée à ScreenPilot dans toutes les applications"] = "Active · key reserved for ScreenPilot in every application",
        ["Actif"] = "Active",
        ["Déjà utilisé par une autre application"] = "Already used by another application",
        ["En double"] = "Duplicate",
        ["Commande invalide"] = "Invalid command",
        ["Combinaison refusée par Windows"] = "Combination refused by Windows",
        ["En pause pendant la saisie"] = "Paused while typing",

        // Réglages : avancé
        ["Lire ou écrire un code VCP quelconque (MCCS), pour diagnostiquer un écran. Équivalent en ligne de commande : screenpilot vcp <écran> get|set <code> [valeur]."] =
            "Read or write any VCP code (MCCS) to diagnose a display. Command-line equivalent: screenpilot vcp <display> get|set <code> [value].",
        ["Prudence en écriture"] = "Careful when writing",
        ["Écrire un code mal connu peut changer des réglages de l'écran (couleurs, mode, réinitialisation d'usine avec 0x04). Préférez la lecture, et notez la valeur d'origine avant d'écrire."] =
            "Writing an unfamiliar code can change display settings (colours, mode, factory reset with 0x04). Prefer reading, and note the original value before writing.",
        ["Lire"] = "Read",
        ["Valeur"] = "Value",
        ["Écrire"] = "Write",
        ["50 ou 0x11"] = "50 or 0x11",
        ["Capabilities inconnues."] = "Unknown capabilities.",
        ["Codes annoncés : "] = "Announced codes: ",
        ["Choisissez un écran pilotable."] = "Choose a controllable display.",
        ["Code invalide : un octet hexa, par exemple 10 ou 0x60."] = "Invalid code: one hex byte, for example 10 or 0x60.",
        ["Valeur invalide : un entier (70) ou de l'hexa (0x11)."] = "Invalid value: an integer (70) or hex (0x11).",
        ["l'écran n'a pas accepté la source"] = "the display did not accept the input",
        ["l'écran n'a pas accepté la commande"] = "the display did not accept the command",
        ["{0} : 0x{1:X2} = {2} (0x{2:X}), maximum {3}, {4}."] = "{0}: 0x{1:X2} = {2} (0x{2:X}), maximum {3}, {4}.",
        ["Écrit puis relu"] = "Written then read back",
        ["Lu"] = "Read",
        ["momentané"] = "momentary",
        ["paramètre"] = "parameter",
        ["Pas de réponse : "] = "No response: ",

        // Réglages : général
        ["Lancer avec Windows"] = "Start with Windows",
        ["Démarre en silence dans la zone de notification à l'ouverture de session."] = "Starts silently in the tray when you sign in.",
        ["L'entrée de démarrage vise un autre emplacement de ScreenPilot : désactivez puis réactivez pour la corriger."] =
            "The startup entry points to another ScreenPilot location: turn it off and on again to fix it.",
        ["Fichier de configuration"] = "Configuration file",
        ["Ouvrir le dossier"] = "Open folder",
        ["Journaux"] = "Logs",
        ["Chaque commande DDC y est tracée ; utile pour signaler un écran récalcitrant."] = "Every DDC command is logged there; useful to report a stubborn display.",
        ["Impossible de modifier le démarrage automatique : "] = "Cannot change startup: ",
        ["Langue"] = "Language",
        ["Appliquée au prochain démarrage."] = "Applied at next start.",
        ["Redémarrer"] = "Restart",
        ["Préférences"] = "Preferences",
        ["Diagnostic"] = "Diagnostics",
        ["Mises à jour"] = "Updates",
        ["Version {0}"] = "Version {0}",
        ["Commande screenpilot dans les terminaux"] = "screenpilot command in terminals",
        ["Ajoute ScreenPilot au PATH de votre compte. Ouvrez un nouveau terminal ensuite."] = "Adds ScreenPilot to your account PATH. Open a new terminal afterwards.",
        ["Redémarrer pour installer"] = "Restart to install",
        ["Rechercher"] = "Check now",
        ["Mises à jour automatiques disponibles dans la version installée."] = "Automatic updates are available in the installed version.",
        ["Recherche de mises à jour…"] = "Checking for updates…",
        ["Téléchargement de la mise à jour…"] = "Downloading the update…",
        ["ScreenPilot est à jour."] = "ScreenPilot is up to date.",
        ["Version {0} prête : installée à la fermeture, ou tout de suite en redémarrant."] = "Version {0} is ready: installed when you quit, or right away by restarting.",
        ["Vérification impossible : {0}"] = "Could not check: {0}",
        ["Vérification automatique toutes les 6 heures."] = "Checked automatically every 6 hours.",
        ["ScreenPilot {0} est prêt"] = "ScreenPilot {0} is ready",
        ["Installé à la fermeture, ou tout de suite depuis Réglages > Général."] = "Installed when you quit, or right away from Settings > General.",

        // Profils (noyau)
        ["écran non connecté"] = "display not connected",
        ["non pilotable en DDC/CI"] = "not controllable over DDC/CI",
        ["luminosité {0}"] = "brightness {0}",
        ["source « {0} » inconnue"] = "unknown input “{0}”",
        ["rien à changer"] = "nothing to change",
        ["pas de réponse DDC"] = "no DDC response",
    };
}
