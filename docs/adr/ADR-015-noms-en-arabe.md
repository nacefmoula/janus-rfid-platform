# ADR-015 — Noms en arabe : un glossaire à côté du référentiel

- **Statut :** Accepté (24 décembre 2026), implémenté.
- **Complète :** l'[ADR-010](ADR-010-abonnements-sans-porte-monnaie.md) (référentiel en versions datées) et l'[ADR-014](ADR-014-applications-mobiles.md) (applications).

## 1. Contexte

Janus Voyageur se lit en français et en arabe, mais les arrêts, les abonnements, les tarifs et les jours fériés n'avaient qu'un nom français. Une application en arabe dont tous les noms sont en français n'est pas une application en arabe.

Le référentiel est en ajout seul et en versions datées : lignes, profils et jours fériés ont chacun leur table, les produits ne changent jamais, et ces versions partent signées vers les bornes.

## 2. Décision

Un **glossaire** par société : `ArabicNames` associe un nom français à un nom arabe. La table est en ajout seul, le dernier enregistrement l'emporte, un nom vide retire la traduction. L'écran « Tarifs et calendrier », onglet « Noms en arabe », montre les noms utilisés et ceux qui restent à traduire.

- La traduction est rattachée au **nom**, pas à l'objet : un arrêt cité par six lignes se traduit une fois, un jour férié sert chaque année.
- Un objet renommé perd sa traduction plutôt que d'en montrer une fausse.
- Un nom sans traduction s'affiche en français : rien ne s'arrête, et le réseau peut traduire peu à peu.
- Un nom arabe contient au moins une lettre arabe et aucun caractère invisible : une marque de sens d'écriture retournerait le texte autour.

## 3. Alternatives écartées

| Alternative | Raison |
|---|---|
| Une colonne arabe dans chaque table | Cinq tables, cinq écrans et les listes signées des bornes à changer ; une faute de traduction demanderait une nouvelle version de ligne, avec sa date d'effet |
| Traductions dans l'application | Une nouvelle version à publier à chaque arrêt ajouté, et une seule société possible |
| Traduction automatique | Des noms propres faux, sans personne pour en répondre |

## 4. Conséquences et limites

- Les bornes et les tickets restent en français.
- Dans la démonstration, les arrêts du métro et du TGM, les abonnements, les tarifs et les jours fériés ont un nom arabe ; 114 arrêts de bus sur 203 arrêts s'affichent encore en français. Ces noms, comme les textes arabes de l'application, doivent être relus par une personne arabophone du réseau.
