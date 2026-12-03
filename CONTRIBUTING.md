# Contribuer à ScreenPilot

Merci de votre intérêt pour ScreenPilot ! Une question de sécurité ? Ne
l’ouvrez pas en public : suivez la [politique de sécurité](SECURITY.md).

## Licence des contributions

ScreenPilot est distribué sous licence
[PolyForm Noncommercial 1.0.0](LICENSE). En proposant une contribution, vous
confirmez avoir le droit de la soumettre et acceptez :

1. qu’elle soit distribuée sous la licence du projet ;
2. d’accorder en plus au mainteneur (LFPoulain) une licence mondiale, gratuite,
   non exclusive, perpétuelle et irrévocable pour utiliser, reproduire,
   modifier et distribuer votre contribution sous d’autres conditions, y
   compris commerciales, et pour en accorder des sous-licences.

Vous restez titulaire de vos droits. Si vous ne pouvez pas accorder cette
licence (code repris d’un autre projet par exemple), signalez-le dans la pull
request.

## Environnement

Windows 11, SDK .NET 8. Pour compiler le lanceur `screenpilot.com`
(NativeAOT), il faut aussi les outils C++ de Visual Studio (Build Tools,
charge de travail « Développement Desktop en C++ »).

```powershell
dotnet test
dotnet run --project src/ScreenPilot.App -- --fake-monitors
```

`--fake-monitors` lance l’app ou la ligne de commande avec trois écrans
simulés (un ProArt, un LG à codes non standard qui disparaît en changeant de
source, un écran sans DDC/CI) : tout se développe sans matériel. La variable
`SCREENPILOT_CONFIG` désigne un autre fichier de configuration que le vôtre.

## Règles d’architecture

- `ScreenPilot.Core` ne dépend pas de WPF ; il est entièrement testable avec
  `FakeDdcBackend`.
- **Aucun appel DDC sur le thread de l’interface**, jamais : tout passe par la
  `MonitorQueue` de l’écran.
- Le callback du hook souris ne fait que poster un événement.
- Toute hypothèse non couverte par les documents va dans
  [DECISIONS.md](DECISIONS.md), une ligne par décision.
- Pas de nouvelle dépendance sans la justifier dans `DECISIONS.md`.

## Style

- Code, commentaires et messages de commit en français.
- Textes de l’interface en français dans le XAML et le code ; pour la version
  anglaise, ajoutez la traduction dans `src/ScreenPilot.Core/Localization/L.English.cs`
  (le texte français est la clé) et passez les chaînes du code par `L.T` ou
  `L.F`.
- Chaque commande DDC est journalisée au niveau Debug.

## Pull requests

1. Une modification par pull request, avec ses tests.
2. `dotnet test` vert ; la CI le vérifie.
3. Pour une modification visible, une capture avant/après (le mode Debug
   propose `--render-flyout <png>`, `--render-settings <png>`…).
4. Pour une modification qui touche le matériel, suivez le
   [guide de test](docs/TESTING.md) et indiquez les écrans utilisés.
