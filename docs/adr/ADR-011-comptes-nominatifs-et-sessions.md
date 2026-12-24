# ADR-011 — Comptes nominatifs, sessions et droits par rôle

- **Statut :** Accepté par le propriétaire le 22 décembre 2026 (refonte complète, [plan](../PLAN_REFONTE.md) lot R1), implémenté.
- **Complète :** l'[ADR-005](ADR-005-organisations-et-bornes-enrolees.md) (équipements enrôlés, inchangés) et l'[ADR-007](ADR-007-isolation-multi-organisation-rls.md) : l'isolation entre sociétés est faite par l'application. La Row-Level Security reste suspendue (ADR-010 §2.8).

## 1. Contexte

Jusqu'ici, une seule identité humaine existait : le jeton d'administration de configuration, partagé et tout-puissant. Le journal ne pouvait donc pas dire **qui** avait bloqué une carte ou publié une grille. Une plateforme de billettique a au contraire des métiers séparés, dont certains ne doivent pas se mélanger : celui qui encaisse n'est pas celui qui valide la caisse.

## 2. Décisions

### 2.1 Six rôles, un seul par compte
`MANAGER` (exploitation), `COUNTER_CLERK` (guichet), `INSPECTOR` (contrôle), `ACCOUNTANT` (comptabilité), `TRAVELLER` (sa propre carte), `PLATFORM` (sociétés clientes et leurs responsables, sans accès aux données d'exploitation). Un compte appartient à une société, sauf `PLATFORM`. Le rôle, la société et l'identifiant ne changent jamais : on désactive et on crée un autre compte, pour que le journal reste lisible.

### 2.2 Des droits nommés, pas des noms de rôle
Chaque route demande un droit (`sales:read`, `cards:manage`…). La table des droits par rôle est dans [`AccountPermissions`](../../src/Janus.Domain/Accounts/AccountPermissions.cs), et nulle part ailleurs. Un test parcourt **toutes** les routes montées avec chaque rôle, et une liste fermée nomme les routes ouvertes sans identité : une route ajoutée sans droit fait échouer la construction.

### 2.3 Mot de passe
Règles du [NIST SP 800-63B-4](https://pages.nist.gov/800-63-4/sp800-63b.html) : 15 caractères au moins, 128 au plus, liste de refus, ni règle de composition ni changement périodique. Empreinte PBKDF2-HMAC-SHA512 à 220 000 itérations ([OWASP](https://cheatsheetseries.owasp.org/cheatsheets/Password_Storage_Cheat_Sheet.html)), fournie par .NET sans dépendance, renforcée automatiquement à la connexion si le nombre d'itérations augmente. Le responsable remet un mot de passe provisoire, montré une seule fois, qui n'ouvre rien tant qu'il n'est pas remplacé.

### 2.4 Second facteur
Code à usage unique (TOTP, RFC 6238), exigé hors Development pour les rôles qui touchent à l'argent ou aux droits (`MANAGER`, `ACCOUNTANT`, `PLATFORM`). Un code ne sert qu'une fois. Son secret est chiffré en base (AES-256-GCM, lié à l'identifiant du compte) par `Accounts:SecretKey`, obligatoire hors Development.

### 2.5 Session côté serveur, cookie illisible par la page
Le navigateur reçoit un jeton aléatoire de 256 bits dans un cookie `__Host-janus` (`HttpOnly`, `Secure`, `SameSite=Strict`) ; la base n'en garde que l'empreinte. Une session expire après **30 minutes** sans activité et **10 heures** au plus, une journée de travail. Se déconnecter, changer de mot de passe, être désactivé ou voir sa société suspendue la ferme aussitôt : c'est la raison de préférer une session en base à un JWT, qui resterait valable jusqu'à son échéance.

### 2.6 Protection contre les requêtes forgées
En plus de `SameSite=Strict`, toute écriture faite avec le cookie doit porter l'en-tête `X-Janus-Csrf`, dérivé du jeton de session, et `Sec-Fetch-Site: same-origin` quand le navigateur l'envoie. Les jetons d'équipement ne sont pas concernés : aucun navigateur ne les envoie de lui-même.

### 2.7 Essais répétés
Cinq échecs imposent une minute d'attente, doublée ensuite jusqu'à quinze minutes, même avec le bon mot de passe. Il n'y a jamais de blocage définitif, qui permettrait à un inconnu de fermer le compte d'un agent. Un compte inconnu, désactivé, en attente ou un mauvais mot de passe donnent la même réponse dans le même temps.

**Précision du 24 décembre 2026 (audit indépendant).** Une attente posée sur le compte entier laissait quand même un inconnu tenir un agent dehors, en se trompant exprès toutes les quinze minutes. L'attente dépend maintenant de **l'origine** de l'essai :

- un appareil qui a déjà ouvert ce compte (cookie `__Host-janus-device` sur le site, clé matérielle sur téléphone) a son propre compteur : les erreurs des autres ne le ralentissent jamais ;
- les appareils inconnus se comptent par réseau (adresse IPv4 ou réseau /64 en IPv6), et cent échecs d'inconnus, tous réseaux réunis, imposent quinze minutes à tous les inconnus.

S'y ajoutent, par adresse d'origine et par minute, 60 essais sur le site, 120 depuis les applications (un opérateur mobile partage une adresse entre beaucoup de clients) et 10 changements de mot de passe. Un mot de passe provisoire ne sert que 72 heures.

### 2.8 Frontière entre sociétés
Une adresse qui nomme une autre société répond `404 organization_not_found`, comme une société inexistante. Une route sans société dans l'adresse (cartes, anomalies, bornes) filtre par la société de la session. Un compte sans société ne voit rien par défaut.

### 2.9 Jeton d'administration
Il reste pour l'automatisation, les tests et la création du **premier** compte `PLATFORM` (`POST /api/platform/accounts`, que lui seul peut appeler). `AdminAuth:Enabled=false` le coupe ensuite.

## 3. Alternatives écartées

| Alternative | Raison |
|---|---|
| ASP.NET Core Identity | Sept tables, des règles de mot de passe d'un autre temps et une moitié de fonctions inutiles ici ; le modèle retenu tient en trois tables, dont un journal en ajout seul |
| JWT dans le navigateur | Lisible par un script injecté si on le stocke, et non révocable avant son échéance |
| Fournisseur externe (OpenID Connect) | Dépendance et coût hors du périmètre ; reste possible plus tard, la session ne changerait pas |
| Argon2id | Meilleur contre le matériel dédié, mais absent de .NET : une bibliothèque native tierce pour la partie la plus sensible |

## 4. Conséquences et limites

- Le journal nomme désormais la personne, dans toutes les tables d'audit existantes.
- La base refuse de changer l'identité d'un compte, de rouvrir une session fermée, de supprimer un compte ou de réécrire son journal, même pour le rôle propriétaire.
- L'isolation entre sociétés repose sur l'application et ses tests, pas sur la base.
- Un attaquant qui connaît un identifiant peut ralentir la connexion de cette personne, quinze minutes au plus par essai.
- Perdre `Accounts:SecretKey` oblige à remettre à zéro les seconds facteurs (`POST …/access-reset`).
