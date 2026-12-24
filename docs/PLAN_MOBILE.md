# JANUS : plan des applications mobiles

> **Décision du propriétaire, 23 décembre 2026 :** deux applications Flutter, **Janus Contrôle** (contrôleur) et **Janus Voyageur** (voyageur), avec leur chaîne de construction, leurs tests et leur sécurité. Il n'y a pas encore de matériel : tout doit s'essayer en simulation, et accepter le vrai matériel sans réécriture.

## 1. Les trois règles

1. **Sans réseau, une carte n'est jamais « en règle ».** Bloquée : signalée tout de suite. Sinon : « à vérifier », et le serveur tranche plus tard, à l'heure réelle du contrôle.
2. **Dix heures** de connexion pour le contrôleur, **trente jours** pour le voyageur.
3. **Bloquer sa carte** demande l'empreinte ou le code du téléphone.

Raisons et limites : [ADR-014](adr/ADR-014-applications-mobiles.md).

## 2. Les lots

| Lot | Contenu | Preuve attendue | État |
|---|---|---|---|
| **M0. Serveur** | Sessions liées au téléphone, appareils connectés, contrôles différés, liste des cartes bloquées | exemples de la RFC, jeton volé, preuve rejouée, droits de chaque rôle sur toutes les routes, heure réelle du contrôle | fait |
| **M1. Socle** | Espace de travail Flutter, système visuel commun, client signé, coffre, file d'envoi | aucun envoi perdu ni doublé quand l'application est tuée (`kill -9`, douze fois) | fait |
| **M2 et M3. Janus Contrôle** | Lecture sans contact ou simulée, réponse, constat, signalement, journée, messages, hors réseau | mêmes réponses que la borne, contre la vraie API ; parcours complet sans réseau | fait |
| **M4 et M5. Janus Voyageur** | Premier accès, carte, trajets, lignes, rappels, perte, appareils ; français et arabe | un voyageur ne lit que sa carte ; écran lisible de droite à gauche | fait, arabe à relire par une personne dont c'est la langue |
| **Audits** | Sécurité (OWASP MASVS), interface et accessibilité, fonctions et serveur, par quatre relecteurs qui n'ont pas écrit le code | chaque défaut a son test, ou sa limite écrite dans l'[ADR-014](adr/ADR-014-applications-mobiles.md) | fait |

## 3. Architecture

```
mobile/
├── packages/
│   ├── janus_core      Client de l'API, preuve signée, session, file d'envoi
│   ├── janus_device    Coffre matériel, mémoire chiffrée, lecteur sans contact
│   ├── janus_scanner   Code QR du premier accès
│   ├── janus_testing   Doublures des tests
│   └── janus_ui        Couleurs, polices, composants, écrans du compte
└── apps/
    ├── controle        Janus Contrôle
    └── voyageur        Janus Voyageur
```

- **Deux couches**, comme le recommande le [guide d'architecture de Flutter](https://docs.flutter.dev/app-architecture/guide) : les données (services et dépôts) et l'interface (écrans et modèles de vue). Un écran ne parle jamais au réseau.
- **Le matériel derrière une interface.** Lecteur de cartes, clé du téléphone, biométrie, horloge et réseau ont chacun une version simulée : la même application s'essaie sans carte ni téléphone, et les tests ne dépendent d'aucun appareil.
- **La décision reste au serveur.** Les applications montrent sa réponse ; elles ne recalculent aucune règle de validation.

## 4. Essayer sans matériel

| Ce qui manque | Ce qui le remplace |
|---|---|
| Une carte Janus | Les cartes de démonstration du serveur, proposées par le lecteur simulé |
| Un téléphone | L'émulateur Android de la CI et d'Android Studio |
| Une borne | La borne simulée du site, avec le même programme que la vraie |

Une vraie carte sans contact à numéro fixe suffit pour essayer la lecture : on l'enregistre au guichet de démonstration avec son numéro.
