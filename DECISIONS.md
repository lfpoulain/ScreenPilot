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

## Matériel constaté sur le poste de dev

- ASUS PA27A : clé `AUS-2760-<série>` (code produit 2760, pas 27A1), sources `0F 10 11 12 13`, source courante `0x0F` (max annoncé 0x14), luminosité 50/100. Lectures et écritures OK.
- ViewSonic VX3276-QHD : `VSC-E635-<série>`, capabilities en minuscules (`0a 0c`), modèle annoncé « RTK ».
- KNH monitor : `KNH-2A3B-<série>`, aucune réponse DDC (Win32 0xC0262582) → non pilotable.
