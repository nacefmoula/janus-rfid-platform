# JANUS : plan de la refonte complète

> **État :** lots R1 à R11 terminés le 23 décembre 2026.
>
> **Décision du propriétaire, 22 décembre 2026 :** la maquette « Grand Tunis » (version 4) est la base du développement. L'ouverture de la porte de la page de connexion est abandonnée : elle est trop lente au premier lancement. Tous les lots s'enchaînent sans nouvelle validation, puis le travail complet est testé.
>
> **Rôle de ce document :** la liste fermée de ce qui est construit, dans l'ordre, avec la preuve attendue pour chaque lot. Tout ce qui n'est pas écrit ici n'est pas fait dans cette refonte. Une décision qui change ce plan est ajoutée au §8, jamais appliquée en silence.

## 1. Ce que l'on construit

| Rôle | Ce qu'il voit | Serveur aujourd'hui |
|---|---|---|
| Tous | Connexion, changement de mot de passe, second facteur | rien : un seul jeton d'administration partagé |
| Responsable | En direct, Fréquentation, Anomalies, Recette, Cartes, Clients, Lignes, Tarifs et calendrier, Équipements, Borne, Équipe et terrain, Journal | anomalies, recette, cartes, clients, tarifs, équipements prêts ; le reste à écrire |
| Agent de guichet | Vente guidée, perte et remplacement, ventes du jour, fermeture de caisse | vente prête ; caisse à écrire |
| Comptable | Mois, Caisses, Rapprochement bancaire, Compensation, Étalement, Répartition par ligne, Écritures, Chaîne de preuve | seule la chaîne signée existe |
| Contrôleur | Contrôle d'une carte, sa journée, signalements, messages | à écrire |
| Voyageur | Sa carte, ses trajets, les lignes, ses rappels, déclaration de perte | déclaration de perte prête ; le reste à écrire |
| Plateforme | État du service, sociétés, clés, versions | création de société prête ; le reste à écrire |

## 2. Règles qui ne bougent pas

1. **La chaîne de vente signée ne change pas.** `JANUS-SALE/1`, l'empreinte et la signature ECDSA P-256 restent identiques à l'octet près. Une information nouvelle (espèces ou carte bancaire, fermeture de caisse) vit dans une autre table.
2. **La règle de validation ne change pas.** Le contrôle à bord appelle la même `SubscriptionValidationPolicy` que la borne.
3. **Aucune donnée n'est effacée.** Toute table nouvelle est append-only pour l'API ; une colonne modifiable est listée une par une dans les deux fichiers de droits, et testée.
4. **Les montants sont des entiers en millimes.** Une répartition arrondit au plus fort reste : la somme des parts est toujours égale au total.
5. **Aucun chiffre inventé à l'écran.** Un écran sans donnée le dit et propose l'action qui en crée.
6. **Aucun texte sur la 3D ni sur une photo.** Les textes sont sur des surfaces opaques ; les noms de la carte sont des pastilles opaques.
7. **Aucun paiement par le voyageur.** L'achat reste au guichet (ADR-010).

## 3. La page de connexion : « le plan de ligne »

La page s'affiche tout de suite, sans moteur 3D : le vrai tracé des douze lignes du Grand Tunis, dessiné en SVG (moins de 20 Ko), et le formulaire de connexion sur une surface opaque. Pendant la vérification du mot de passe, une rame parcourt la ligne ; elle s'arrête à la station quand la réponse arrive. Le moteur 3D se charge ensuite, en arrière-plan, quand la page est déjà utilisable.

**Preuve attendue :** premier affichage utile en moins d'une seconde sur une machine de bureau, aucune requête 3D avant la connexion, page complète sans JavaScript de carte.

## 4. Les lots, dans l'ordre

Chaque lot est une branche `feat/…` et une demande de fusion. Il n'est fusionné que si tous les contrôles sont verts.

| Lot | Contenu | Preuve attendue |
|---|---|---|
| **R1. Comptes et sessions** | Table `Accounts`, sessions, journal ; mots de passe PBKDF2-HMAC-SHA512 (220 000 tours) ; second facteur TOTP ; verrouillage ; cookie `__Host-` `HttpOnly` `Secure` `SameSite=Strict` et jeton anti-CSRF ; rôles et droits par route ; chaque compte enfermé dans sa société | tests de rôle sur toutes les routes, tests d'attaque (force brute, rejeu, CSRF, fixation, énumération) |
| **R2. Socle web** | Identité visuelle de la maquette, connexion « plan de ligne », navigation par rôle, moteur 3D chargé à la demande, images fixes de secours, plan accessible sans 3D | tests de composants, contrôle automatique des chevauchements sur ordinateur et téléphone |
| **R3. Exploitation** | Réseau du Grand Tunis en démonstration, statistiques de passages (heure, ligne, section, titre, refus, jour, année, comparaison) ; écrans En direct, Fréquentation, Lignes | chiffres des écrans égaux à un calcul direct sur les passages |
| **R4. Suivi** | Recette, Anomalies, Équipements, Équipe et terrain, Journal de la société | tests d'API et d'écran |
| **R5. Voyageurs et tarifs** | Cartes, Clients, Tarifs et calendrier, Borne, avec les actions manquantes (rectification, retrait d'un justificatif, effacement) | anciens tests conservés, nouveaux écrans testés |
| **R6. Guichet et caisse** | Guichet dans la nouvelle identité, fond de caisse, comptage à l'aveugle, écart, encaissement espèces et carte | un écart ne peut pas être masqué ; une caisse fermée ne se modifie plus |
| **R7. Comptabilité** | Validation des caisses, versements, relevé bancaire et rapprochement, étalement des abonnements, compensation du transport scolaire et gratuit, répartition par ligne, écritures équilibrées et export, vérification de la chaîne | débit = crédit, somme des parts = total, relecture complète de la chaîne |
| **R8. Contrôleur et voyageur** | Contrôle d'une carte sans l'écrire, constats, signalements, messages ; carte, trajets, lignes et rappels du voyageur ; perte déclarée par lui-même | un voyageur ne lit que sa carte ; un contrôleur ne lit aucun nom |
| **R9. Plateforme** | Suspension et réactivation d'une société, versions de clés, versions d'équipements | une société suspendue est refusée tout de suite, comptes compris |
| **R10. Sécurité du transport** | TLS 1.2 et 1.3 avec HSTS, politique de contenu sans script en ligne, **mTLS** des bornes et des guichets (autorité dédiée, certificat lié à l'équipement), TLS vers PostgreSQL, rotation des jetons, rôle de migration non superutilisateur, sauvegarde et restauration testées, listes d'opposition signées pour les bornes | un équipement sans certificat, avec un certificat volé, expiré ou d'un autre équipement est refusé |
| **R11. Vérification finale** | Test complet par un expert indépendant du code : chaque fonction, cas aberrants, attaques, charge ; corrections ; documentation à jour | rapport dans `docs/`, tous les contrôles verts |

## 5. Sécurité : les choix

| Sujet | Choix | Source |
|---|---|---|
| Mot de passe | 15 caractères au moins, 128 au plus, liste de mots de passe refusés, aucune règle de composition, aucun changement périodique | NIST SP 800-63B-4 |
| Empreinte | PBKDF2-HMAC-SHA512, 220 000 tours, sel de 16 octets, format versionné pour pouvoir durcir plus tard | OWASP Password Storage |
| Échecs | 5 échecs : attente de 1 minute, doublée à chaque échec suivant, 15 minutes au plus ; même réponse et même durée pour un compte inconnu | OWASP Authentication |
| Second facteur | TOTP (RFC 6238), chaque code accepté une seule fois ; obligatoire hors Development pour responsable, comptable et plateforme | NIST SP 800-63B-4 |
| Session | jeton de 256 bits, seule son empreinte est en base ; 30 minutes d'inactivité, 10 heures au plus ; nouvelle session à chaque connexion ; révocation immédiate | OWASP Session Management |
| CSRF | `SameSite=Strict`, en-tête secret propre à la session et contrôle de `Sec-Fetch-Site` sur toute écriture | OWASP CSRF Prevention |
| Équipement | certificat client **et** jeton : le vol d'un seul des deux ne suffit pas | ADR-012 |

Le jeton d'administration de configuration reste pour l'automatisation et les tests. Il peut être coupé (`AdminAuth:Enabled=false`) dès que les comptes existent.

## 6. Ce qui n'est pas fait, et pourquoi

- **Isolation par la base (RLS, ADR-007) :** l'ADR-010 §2.8 l'a suspendue, avec un déploiement par société. Chaque compte est enfermé dans sa société par le serveur, avec des tests sur chaque route.
- **Vraies cartes et vrais modules de sécurité :** le matériel est toujours simulé.
- **Paiement en ligne et taux de change :** hors du périmètre fixé par l'ADR-010.
- **Taux de remboursement de l'État et plan de comptes :** ce sont des réglages. Les valeurs de démonstration sont marquées comme telles ; la société saisit les siennes.

## 7. Fin de la refonte

1. Chaque écran de la maquette existe dans l'application et lit le serveur.
2. Aucune route n'est accessible à un rôle qui n'en a pas besoin ; un test parcourt toutes les routes et tous les rôles.
3. Le rapport de vérification finale ne contient plus de défaut ouvert grave ou moyen.
4. `README.md`, `ARCHITECTURE.md`, `REGLES_METIER.md` et `ANALYSE_PROJET.md` décrivent l'application telle qu'elle est.

## 8. Écarts décidés en cours de route

| Prévu | Fait | Raison |
|---|---|---|
| Répartition par ligne | Selon les passages acceptés seulement | La distance n'est pas mesurée ; aucun chiffre n'est supposé |
| TVA | Un taux par mois | C'est un réglage versionné de la société ; plusieurs taux attendront un besoin |
| Accueil du guichet | Le lecteur et la carte en 3D ; la caisse montre le nombre de ventes, pas le montant | Montrer le montant attendu fausserait le comptage à l'aveugle |
| Recomptage par le comptable | Le total seulement | Le détail des coupures est déjà dans la fermeture |
| Vente avec une caisse fermée | Refusée à l'écran, acceptée par le serveur | Une vente signée peut venir d'un guichet hors réseau ; la refuser perdrait de l'argent encaissé |
| Listes signées des bornes | Instantané complet à chaque appel | Quelques kilo-octets : les différences et l'`ETag` attendront un besoin |
| Clés des cartes et versions des équipements (plateforme) | Lues dans les ventes et les lots reçus | Aucun équipement ne les déclare encore de lui-même |
| Une demande de fusion par lot | R1 à part, R2 à R11 ensemble | La vérification finale a corrigé écrans, routes et transport à la fois : les séparer aurait livré des versions aux défauts déjà connus |
| Page de la plateforme | Une seule couleur de ligne pour toutes les sociétés | La plateforme ne lit pas le réseau de ses clients |
