# ADR-012 — Transport chiffré et identité des équipements

- **Statut :** Accepté par le propriétaire le 22 décembre 2026 (refonte complète, [plan](../PLAN_REFONTE.md) lot R10), implémenté.
- **Complète :** l'[ADR-004](ADR-004-moindre-privilege-postgresql-et-migrateur-isole.md) (rôles PostgreSQL), l'[ADR-005](ADR-005-organisations-et-bornes-enrolees.md) (équipements enrôlés) et l'[ADR-010](ADR-010-abonnements-sans-porte-monnaie.md) §7.2 (paquet descendant signé).

## 1. Contexte

La plateforme parlait en clair : site, bornes, guichets et base de données. Un équipement n'était reconnu qu'à un jeton : le copier suffisait pour se faire passer pour lui. Les listes que les bornes appliquent hors réseau n'étaient pas signées, les migrations tournaient avec le superutilisateur de PostgreSQL, et rien ne sauvegardait la base.

## 2. Décisions

### 2.1 Trois entrées, trois usages
nginx termine TLS 1.2 et 1.3 (suites à confidentialité persistante seulement) et sépare les publics :

| Port | Usage |
| :---: | :--- |
| 8080 | HTTP, pour la machine locale seulement ; tout autre nom est renvoyé vers HTTPS (308) |
| 8443 | HTTPS du site et de son API ; `Strict-Transport-Security` d'un an, sauf pour `localhost` |
| 8444 | HTTPS des équipements, avec **certificat client** ; seules leurs routes « me » y répondent, et elles ne répondent que là |

### 2.2 Un certificat lié à l'équipement et à son jeton
- Une autorité privée ne signe que des bornes et des guichets (ECDSA P-256, usage « client », 90 jours, 397 au plus). Elle est distincte de l'autorité des serveurs.
- L'équipement tire sa clé lui-même et n'envoie qu'une demande signée (PKCS#10) à `POST /api/equipment/me/credentials`. Rien de la demande n'est repris, sauf la clé publique : le nom vient de l'enrôlement.
- L'empreinte SHA-256 du certificat est enregistrée **avec** le nouveau jeton remis en même temps. Les deux vont ensemble : un jeton volé, un certificat volé, ou la paire mélangée de deux équipements sont refusés, chacun avec sa raison (`client_certificate_missing`, `client_certificate_unknown`, `client_certificate_expired`, `superseded_token`).
- Où le certificat est exigé (partout sauf en Development), un jeton d'enrôlement ne permet qu'une chose : demander le premier certificat.

### 2.3 Renouvellement et remise à zéro
- L'équipement se renouvelle seul aux deux tiers de la vie de ses identifiants. Les précédents gardent 24 heures (10 minutes pour le jeton d'enrôlement) : une réponse perdue ne coupe pas une borne.
- Vingt demandes par heure et par équipement au plus depuis sa dernière clé (`429 too_many_renewals`) : un équipement qui boucle n'occupe pas l'autorité.
- La réponse donne le dernier numéro de passage reçu de l'équipement : une borne dont le disque a été remplacé reprend la numérotation après lui, en laissant un trou visible.
- Un responsable peut « donner une nouvelle clé » : tout ce qui précède est refusé aussitôt, sans délai. La révocation, elle, reste définitive.
- Les identifiants sont dans une table en ajout seul (`EquipmentCredentials`) : aucune ligne n'est modifiée, la suivante remplace. Chaque remise est au journal d'audit.

### 2.4 Qui croit quoi
nginx vérifie la chaîne et transmet le certificat à l'API dans `X-Janus-Client-Certificate`. L'API ne lit cet en-tête que si la **connexion** vient du proxy de confiance, et le retire de toute requête ; nginx l'écrase sur les autres entrées ([RFC 9440 §4](https://www.rfc-editor.org/rfc/rfc9440.html)). Une API qui terminerait TLS elle-même prendrait le certificat de sa propre connexion.

### 2.5 Listes signées
`GET /api/terminals/me/lists` remet un instantané complet : cartes bloquées, équipements révoqués, jours fériés, fin de la journée de service. Ni nom, ni prix, ni solde. C'est un JWS compact ES256 signé par une clé qui ne sert qu'à cela, remise à la borne avec son certificat. La borne refuse une autre signature, une autre société, une version plus ancienne que la sienne ou une date future, et garde alors les listes qu'elle a ; au-delà de 24 heures, la règle passe en mode dégradé (ADR-010).

### 2.6 Base de données
- TLS 1.3 obligatoire (`hostssl` seulement, `scripts/postgres/pg_hba.conf`). L'API et les migrations vérifient le certificat **et** le nom du serveur (`SSL Mode=VerifyFull`) ; hors Development, l'API refuse de démarrer sans cela pour une base jointe par le réseau.
- Le superutilisateur ne sert qu'à l'initialisation. Le rôle des migrations est propriétaire de la base, sans aucun droit d'administration ; il vérifie que le rôle de l'API existe et n'en a pas non plus, mais ne peut pas le créer.

### 2.7 Pages
Politique de contenu sans script en ligne ; les feuilles de style écrites par Angular portent une valeur unique par réponse ; Trusted Types activés, donc aucun HTML écrit hors des gabarits d'Angular. La page d'accueil et les réponses de l'API ne sont jamais gardées par un cache.

### 2.8 Sauvegardes
`scripts/backup.sh` copie la base dans une seule image et la chiffre à la volée (CMS, AES-256-GCM) pour un destinataire dont la clé privée n'a pas à se trouver sur le serveur. `scripts/restore-check.sh` restaure la copie dans une base jetable, sans réseau, et compare chaque table (nombre de lignes et empreinte) à la liste prise au moment de la copie.

### 2.9 Conteneurs
Systèmes de fichiers en lecture seule, aucune capacité Linux inutile, `no-new-privileges`. `compose.production.yaml` retire les ports de la base et de l'API et n'a aucun secret par défaut.

## 3. Alternatives écartées

- **Certificat seul, sans jeton.** Plus simple, mais une clé extraite d'une borne suffirait. La paire oblige à voler les deux, et le jeton se remplace sans autorité.
- **JWT signés par l'équipement.** Ils auraient évité TLS mutuel, au prix d'un protocole maison pour la relecture et l'horloge.
- **Liste de révocation (CRL) dans nginx.** La révocation est déjà immédiate en base ; une CRL aurait ajouté un second état à tenir à jour.
- **Paquet descendant par différences, avec `ETag`** (ADR-010 §7.2). L'instantané complet tient en quelques kilo-octets pour des milliers de cartes ; les différences attendront un vrai besoin.

## 4. Conséquences et limites

- Un certificat arrivé à terme sans renouvellement demande un responsable : c'est voulu, un équipement muet depuis 90 jours doit être revu.
- Tant que le matériel est simulé, la clé privée d'une borne vit dans son logiciel. Sur une vraie borne, elle doit naître dans son module de sécurité et ne pas en sortir.
- L'autorité des équipements et la clé des listes sont des fichiers lisibles par l'API. Un module matériel ou un coffre-fort de clés est l'étape suivante d'un vrai déploiement.
- Une base créée avant ce changement garde ses rôles : pour séparer le superutilisateur, sauvegarder puis restaurer dans un volume neuf.

## 5. Vérification

`EquipmentIdentityRulesTests` (règles), `EquipmentIdentityTests` (API, dont une vraie connexion TLS), `PostgresSecurityTests`, et `tests/test_transport_security.py`, qui attaque de l'extérieur la pile de développement et celle de production, dans la CI.
