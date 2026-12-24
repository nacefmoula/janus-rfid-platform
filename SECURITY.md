# Sécurité

## Signaler une faille

Utilisez **[Report a vulnerability](https://github.com/nacefmoula/janus-rfid-platform/security/advisories/new)** : le message reste privé jusqu'à la correction. N'ouvrez pas de ticket public et ne testez que votre propre installation.

Indiquez la version, ce que vous avez fait et ce que vous avez obtenu. Première réponse sous sept jours.

## Versions suivies

La dernière version publiée reçoit les corrections.

## Ce que ce dépôt garantit

- Aucun secret réel : les clés, jetons et mots de passe présents sont ceux de la démonstration, et la plateforme les refuse en production.
- Les images et les applications d'une version portent la preuve de leur origine : `gh attestation verify` ([docs/CI_CD.md](docs/CI_CD.md)).
- Le lecteur, la carte et le module de sécurité (SAM) sont simulés : la sécurité d'une vraie carte n'est pas démontrée.
