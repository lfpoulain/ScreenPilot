# Politique de sécurité

## Versions prises en charge

| Version | Correctifs de sécurité |
|---|---|
| Dernière version (marquée « Latest » sur la page [Releases](https://github.com/lfpoulain/ScreenPilot/releases)) | Oui |
| Versions précédentes | Non : installez la dernière version (les mises à jour sont automatiques) |
| Forks et builds modifiés | Non |

## Signaler une vulnérabilité

**N’ouvrez pas d’issue publique** et ne décrivez pas la faille dans une pull
request ou un commentaire.

Utilisez le signalement privé de GitHub : onglet **Security** du dépôt, puis
**Report a vulnerability**
([lien direct](https://github.com/lfpoulain/ScreenPilot/security/advisories/new)).
Seul le mainteneur voit votre rapport.

Un rapport utile indique la version de ScreenPilot et de Windows, le composant
concerné et l’impact possible, les étapes pour reproduire le problème et, si
possible, une piste de correction. N’y joignez pas de données personnelles.

## Délais indicatifs

ScreenPilot est maintenu par une seule personne, sur son temps libre :
accusé de réception sous 7 jours, première évaluation sous 14 jours, correctif
selon la gravité. Merci d’attendre la publication du correctif, ou 90 jours
sans réponse, avant toute divulgation publique.

## Périmètre

Sont concernés en priorité :

- **mise à jour et installation** : téléchargement et application des
  mises à jour (Velopack, releases GitHub), installeur, workflows de
  publication ;
- **named pipe de la ligne de commande** : accès depuis un autre compte ou une
  autre session, commandes injectées ;
- **raccourcis et hook souris** : capture de frappes ou de clics au-delà de ce
  qui est documenté ;
- **fichiers locaux** : configuration, cache et journaux (contenu, droits,
  écriture hors des dossiers prévus).

Sont hors périmètre : le comportement des écrans eux-mêmes face aux commandes
DDC/CI, les failles d’une dépendance sans impact démontré sur ScreenPilot, et
les attaques qui supposent une session ou une machine déjà compromise.
