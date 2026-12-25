# ADR-018 — Abonnement en ligne : dossier, décision et paiement

- **Statut :** Proposé le 25 décembre 2026 ; prototype avec un paiement simulé. À valider par l'encadrant.
- **Remplace :** dans l'[ADR-010](ADR-010-abonnements-sans-porte-monnaie.md), le §2.6 (« vente au guichet uniquement »). Le guichet reste, sans changement.
- **Complète :** l'[ADR-013](ADR-013-comptabilite-calculee-des-ventes-signees.md) : les ventes en ligne entrent dans les mêmes écritures.

## 1. Contexte

Le voyageur doit pouvoir s'inscrire, prouver son droit à un tarif réduit et payer sans venir au guichet. Trois risques nouveaux : un faux dossier, un paiement annoncé mais jamais reçu, et des données personnelles qui s'accumulent.

## 2. Décisions

| # | Décision | Pourquoi |
|---|---|---|
| 1 | **Vérifier d'abord, payer ensuite.** | Un dossier refusé après paiement oblige à rembourser, ce qui coûte du temps, des frais et de la confiance. |
| 2 | Plein tarif avec une photo claire : accord **automatique**. Tarif réduit ou photo douteuse : un **agent** décide. | Le plein tarif n'a rien à prouver. Un tarif réduit est une perte pour le réseau : une personne en répond. |
| 3 | Un refus donne toujours un **motif simple**, et le dossier se corrige. | Un refus muet amène au guichet la personne qu'on voulait servir en ligne. |
| 4 | **La carte n'est jamais saisie chez nous.** Le voyageur paie sur la page du prestataire, puis revient. | Aucune donnée de carte ne touche nos serveurs : c'est le cas le plus simple de la norme PCI DSS (questionnaire SAQ A). |
| 5 | **Le retour du navigateur ne prouve rien.** Le serveur demande l'état et le montant au prestataire avant de délivrer. | L'adresse de retour se recopie à la main. |
| 6 | La notification du prestataire est signée, vérifiée, puis confirmée par la même question. Elle peut arriver deux fois sans effet. | Une notification se rejoue et se perd ; le résultat doit être le même. |
| 7 | Une tâche interroge le prestataire pour chaque paiement resté sans réponse. | Le voyageur a pu fermer son navigateur après avoir payé. |
| 8 | Un paiement reçu en double, ou pour un dossier annulé, est marqué **à rembourser** et ne délivre rien. | L'argent reste visible jusqu'à ce qu'une personne le rende. |
| 8 bis | Un agent rend l'argent chez le prestataire, puis le note dans Janus : son nom et l'heure restent. | Sans cela, deux agents peuvent rembourser deux fois. |
| 9 | Le prestataire est **interchangeable**. Livrés : un simulateur (développement seulement) et Flouci, écrit d'après sa documentation publique. | Le contrat marchand n'existe pas encore. Changer de prestataire ne doit pas changer le reste. |
| 10 | Le prix est fixé à l'accord et tient jusqu'à la fin du dossier (30 jours). | Le voyageur paie ce qu'on lui a montré. |
| 11 | Un seul dossier ouvert par personne. L'agent voit si le même nom et la même date de naissance existent déjà. | Le double dossier est la fraude la plus simple au tarif réduit. |
| 11 bis | Un accord se retire tant que rien n'est payé, et un justificatif retiré ferme le tarif. | Un faux document se découvre parfois après coup. |
| 12 | Une vente en ligne est gagnée jour après jour, comme au guichet. | Une seule règle de recette (ADR-013 §2.4). |

### 2.1 D17 et carte bancaire
D17 est l'application de La Poste. Deux chemins existent : le contrat marchand de La Poste (e-Dinar, D17, cartes), ou un prestataire qui accepte les cartes et le paiement mobile national. La Poste ne publie pas la documentation de son module : elle la remet avec le contrat. Flouci publie la sienne ; elle cite les cartes et le paiement mobile, sans nommer D17. **À confirmer par écrit avec le prestataire avant de signer.**

### 2.2 États d'un dossier
`DRAFT` → `SUBMITTED` → `APPROVED` → `ISSUED`. Un agent peut demander une correction (`TO_FIX`, qui revient à `SUBMITTED`) ou refuser (`REJECTED`). Le voyageur peut annuler (`CANCELLED`) tant qu'il n'a pas payé. Sans suite pendant 30 jours après la dernière étape : `EXPIRED`. Un tarif gratuit passe de `APPROVED` à `ISSUED` sans paiement.

## 3. Alternatives écartées

| Alternative | Raison |
|---|---|
| Formulaire de carte sur notre site | Nous mettrait au cœur de la norme PCI DSS, pour rien |
| Payer d'abord, vérifier après | Remboursements en série à chaque rentrée |
| Accepter tous les dossiers et contrôler dans le bus | Le contrôleur n'a ni le temps ni les moyens de juger un certificat |
| Porte-monnaie rechargeable | Écarté par l'ADR-010, et c'est une activité réglementée |

## 4. Conséquences et limites

- **Aucun vrai paiement n'est possible aujourd'hui.** Le module Flouci est testé contre un faux serveur, jamais contre le vrai.
- Le remboursement se fait à la main chez le prestataire ; Janus garde seulement la trace. Cet argent n'entre pas dans les comptes du mois : il n'a jamais été une vente.
- Une page abandonnée est classée après un jour. Un paiement que le prestataire ne reconnaît plus l'est après sept jours, avec une erreur au journal : une personne doit regarder. Une notification tardive peut encore le faire passer à « payé ».
- L'argent du prestataire arrive à la banque après quelques jours, moins ses frais : le rapprochement de ces virements reste à écrire.
- L'inscription ne vérifie ni téléphone ni adresse électronique : il faudrait un prestataire de SMS. Le voyageur garde son identifiant. Contre les robots : trente inscriptions par heure et par adresse, et une inscription sans dossier s'efface après sept jours. Une ouverture au grand public demanderait en plus une vérification par SMS.

## 5. Sources
- PCI SSC : [critères du questionnaire SAQ A](https://blog.pcisecuritystandards.org/faq-clarifies-new-saq-a-eligibility-criteria-for-e-commerce-merchants)
- Flouci : [notifications signées](https://docs.flouci.com/api-reference/payment-webhooks), [vérification](https://docs.flouci.com/api-reference/verify-transaction)
- NovaHoster : [paiement en ligne en Tunisie](https://www.novahoster.tn/blog/paiement-en-ligne-tunisie-site-web/) (blog d'un hébergeur : à recouper)
