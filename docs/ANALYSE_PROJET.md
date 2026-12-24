# Janus : analyse de l'état du projet

> **Date :** 23 décembre 2026, après la refonte complète ([plan](PLAN_REFONTE.md)).
> **Remplace** l'analyse du début de décembre (avant les abonnements, les comptes et la nouvelle interface), qui reste dans l'historique git.
> **Méthode :** les chiffres viennent de tests relancés sur cette version ; le détail est dans le [rapport de vérification](RAPPORT_VERIFICATION.md).
> **Documents liés :** [ARCHITECTURE](ARCHITECTURE.md) · [REGLES_METIER](REGLES_METIER.md) · [DEPLOIEMENT](DEPLOIEMENT.md) · [décisions](adr/README.md).

---

## 1. Résumé

Janus couvre toute la vie d'un abonnement de transport : vente signée au guichet, contrôle sans réseau par la borne, règlement, suivi en direct, caisse, banque et comptabilité. Six métiers ont chacun leur interface. La démonstration montre le Grand Tunis.

**Ce qui est solide.** Les ventes et les passages sont prouvés par des signatures et des sceaux, et la base refuse de les réécrire. Les identités sont nominatives. Les échanges sont chiffrés de bout en bout, avec un certificat par équipement. La règle de validation est un seul code, partagé entre la borne, le contrôleur et la plateforme.

**Ce qui manque pour un vrai réseau.** Le matériel, d'abord : la carte et le module de sécurité sont simulés. Le programme de la borne est prêt et sait déjà se servir d'un lecteur PC/SC ; il reste à écrire le pilote des vraies cartes ([MISE_EN_SERVICE_BORNE.md](MISE_EN_SERVICE_BORNE.md) §5). Le poste de guichet n'a pas encore son programme : seul le serveur de démonstration le fait tourner. Ensuite, l'environnement d'un exploitant : clés dans un module matériel, copie des journaux hors du serveur, test d'intrusion par un tiers et essai de charge à l'échelle.

## 2. Ce que la refonte a changé

| Avant | Maintenant |
|---|---|
| Un jeton d'administration partagé | Comptes nominatifs, six rôles, double vérification ([ADR-011](adr/ADR-011-comptes-nominatifs-et-sessions.md)) |
| Un tableau de bord commun à tous | Une interface par métier, sur ordinateur et téléphone, avec une ville en 3D facultative |
| Aucune statistique de fréquentation | Heures, lignes, sections, titres, refus et comparaisons, calculés sur les passages |
| Recette sans caisse ni banque | Caisse à l'aveugle, rapprochement, étalement, compensation, écritures chaînées ([ADR-013](adr/ADR-013-comptabilite-calculee-des-ventes-signees.md)) |
| HTTP partout, équipements reconnus à un jeton | TLS, certificats clients, listes signées, TLS vers la base ([ADR-012](adr/ADR-012-transport-et-identite-des-equipements.md)) |
| Migrations avec le superutilisateur | Rôle propriétaire sans administration |
| Aucune sauvegarde | Sauvegarde chiffrée, restauration vérifiée table par table |
| Ni contrôleur, ni voyageur | Contrôle à bord, constats, messages ; carte, trajets et perte en ligne |

## 3. Risques ouverts

| # | Gravité | Risque | Suite proposée |
|---|---|---|---|
| 1 | 🔴 Critique pour une exploitation | **Matériel simulé.** Aucune preuve sur une vraie carte ou un vrai lecteur. Hors Development, aucune clé de sceau n'est chargée | Adaptateurs DESFire EV3 et SAM derrière les interfaces existantes, avec le kit de conformité |
| 2 | 🟠 Élevé | **Clés d'autorité et clé des listes dans des fichiers** lisibles par l'API | Coffre-fort de clés ou module matériel |
| 3 | 🟠 Élevé | **Journaux d'audit sur le même serveur que la base.** Un administrateur de la machine peut tout effacer | Copie continue vers un stockage non modifiable |
| 4 | 🟠 Élevé | **Séparation des sociétés faite par l'application.** Des tests couvrent chaque route, mais la base ne la garantit pas | Un déploiement par société, ou Row-Level Security ([ADR-007](adr/ADR-007-isolation-multi-organisation-rls.md)) avant d'en héberger plusieurs |
| 5 | 🟡 Moyen | **Une seule instance de base**, sans bascule | Réplication et archivage continu ; la sauvegarde quotidienne limite la perte à un jour |
| 6 | 🟡 Moyen | **Charge non mesurée à l'échelle** d'un réseau | Essai avec des volumes réels ; agrégats préparés si les statistiques ralentissent |
| 7 | 🟡 Moyen | **Données personnelles :** déclaration à l'INPDP et textes d'information à faire par la société | À lancer avant la première vraie vente |
| 8 | 🟡 Moyen | **Numéro de carte unique sur toute la plateforme** : deux sociétés ne peuvent pas émettre le même | À trancher avant une deuxième société sur la même base |
| 9 | 🟠 Élevé | **Aucun programme de guichet.** Journal du guichet simulé en mémoire : une vente hors réseau pas encore envoyée est perdue au redémarrage. Celui de la borne est sur disque (lot 6C) | Un programme de guichet sur le modèle de celui de la borne, avec le même stockage |
| 10 | 🟢 Faible | Les listes de colonnes modifiables existent en deux exemplaires (script et provisionneur) | Liées par un test ; à réunir si une troisième copie apparaît |

## 4. Tests

| Suite | Nature |
|---|---|
| `Janus.Domain.Tests` | Règles pures, sans base |
| `Janus.Edge.Tests` | Borne et guichet simulés, kit de conformité, identité, mémoire durable, programme de la borne et lecteur PC/SC virtuel |
| `Janus.Api.Tests` | API sur PostgreSQL réel : concurrence, droits, attaques, requêtes mal formées |
| `Janus.Web` | Écrans, services et moteur 3D dans un vrai navigateur |
| `mobile` | Cœur, écrans et images de référence des deux applications, puis essais sur Android 8 et 15 |
| `tests/test_api.py` | HTTP de bout en bout |
| `tests/test_terminal.py` | La borne livrée, installée, coupée du réseau et tuée |
| `tests/test_transport_security.py` | TLS, certificats, base, sauvegardes, vus de l'extérieur |

Le nombre de tests de chaque suite est tenu à jour dans le [README](../README.md#tester).

La suite d'intégration demande une **base jetable**, jamais celle de la pile locale. Pas encore couvert : coupures réseau réelles entre l'API et la base, charge soutenue, matériel.

## 5. Suite recommandée

1. **Matériel :** une carte, un lecteur et un SAM de développement, et le kit de conformité rejoué dessus.
2. **Pilote** sur une ligne, avec une vraie société : numéros de compte, taux et textes légaux validés par elle.
3. **Exploitation :** coffre-fort de clés, copie des journaux, réplication, test d'intrusion.
4. **Plusieurs sociétés :** choisir entre un déploiement par société et l'isolation par la base.

## 6. Dette connue

- Les ADR 001 à 005 et 007 ont été écrits après coup.
- Les tables de l'ancien porte-monnaie restent en lecture seule : preuve de ce qui a été payé, sans usage dans l'application.
- La raison `ACTIVE_CARD` d'anciens passages est ambiguë, mais figée par contrat.
- Le site n'est qu'en français ; seule l'application du voyageur existe aussi en arabe.
