# ADR-019 — Photo analysée et justificatifs

- **Statut :** Proposé le 25 décembre 2026 ; prototype. **À faire relire par un juriste avant toute mise en service** (§4).
- **Remplace :** pour les dossiers en ligne seulement, les décisions D2 et D3 du lot 7.1c (« ni photo, ni copie de document »).

## 1. Contexte

La photo permet au contrôleur de reconnaître la personne. Mais un formulaire ouvert à tous reçoit de tout : un animal, un paysage, une photo de groupe, une image explicite, un fichier piégé. Les justificatifs (scolaire, universitaire, militaire, handicap) sont, eux, des documents sensibles.

## 2. Décisions

| # | Décision | Pourquoi |
|---|---|---|
| 1 | L'analyse se fait **sur notre serveur**, avec deux petits modèles libres. Aucune image ne part chez un tiers. | Un transfert à l'étranger demande une autorisation, et la photo d'un mineur n'a rien à faire dans un service extérieur. |
| 2 | **Trois réponses, pas deux** : acceptée, refusée, à vérifier par un agent. | Un modèle se trompe. Il écarte les cas évidents ; le doute revient à une personne. |
| 3 | On vérifie : un seul visage, assez grand, entier et droit ; netteté ; lumière ; contenu explicite. | Ce sont les exigences usuelles d'une photo d'identité, en version simple. Un animal ou un paysage n'a pas de visage humain. |
| 4 | **Aucune reconnaissance** : on cherche s'il y a un visage, jamais à qui il est. Aucune empreinte de visage n'est calculée ni gardée. | Une empreinte de visage est une donnée biométrique. Nous n'en avons pas besoin. |
| 5 | Une image refusée est effacée tout de suite. Une image signalée comme explicite est **floutée** pour l'agent. | Ne pas garder ce qui ne sert pas, et ne pas l'imposer à un agent. |
| 6 | Dix essais de photo par jour. | Empêche de chercher à tâtons ce qui passe. |
| 6 bis | Deux images traitées à la fois, 16 millions de points au plus, vingt documents par jour. | Un fichier de 130 Ko peut prendre 400 Mo une fois ouvert, et quelques envois ensemble arrêteraient le serveur. |
| 7 | JPEG et PNG seulement. L'image est **décodée puis réécrite** ; l'original n'est jamais gardé. | Cela retire la position GPS et la plupart des contenus cachés. |
| 8 | **Pas de PDF** : on photographie le document, ou on en fait une capture d'écran. | Un PDF peut contenir du code. Le nettoyer demande un outil de plus à surveiller. |
| 9 | Les justificatifs sont **effacés dès la décision**. Restent la référence, l'émetteur, la date et l'agent. | Une carte de handicap est une donnée de santé. La seule façon sûre de ne pas la perdre est de ne pas la garder. |
| 10 | Images chiffrées en base (AES-256-GCM), liées à leur dossier. Chaque consultation par un agent est journalisée. | Une copie de la base ne montre rien, et une curiosité laisse une trace. |
| 11 | La photo vit autant que le titre, plus 30 jours. | Au-delà, elle ne sert plus. |
| 12 | L'agent compare le nom et la date de naissance avec le document et saisit sa référence. **Aucune lecture automatique du document.** | Une lecture automatique donne confiance à tort ; un faux bien imprimé passe. |
| 13 | Sans modèle de contenu explicite, le système fonctionne mais **n'accepte plus aucune photo seul**. | Une panne doit rendre plus prudent, pas moins. |

### 2.1 Quels documents
| Tarif | Documents acceptés |
|---|---|
| Scolaire | Certificat de présence avec photo et cachet |
| Universitaire | Attestation d'inscription ou carte d'étudiant de l'année |
| Gratuité, militaire | Carte de service |
| Gratuité, handicap | Carte de handicap |

La liste vient de ce qui est demandé aujourd'hui en Tunisie ; la société peut l'ajuster.

## 3. Alternatives écartées

| Alternative | Raison |
|---|---|
| Service d'analyse en ligne (nuage) | Transfert de photos à l'étranger, prix à l'image, panne avec Internet |
| Refus ou accord automatique, sans agent | Des erreurs sans recours, plus fréquentes pour certains visages que pour d'autres |
| Comparer la photo au document par reconnaissance faciale | Biométrie, disproportionnée pour un abonnement de bus |
| Garder les documents « au cas où » | Le premier vol de données exposerait des cartes de handicap |

## 4. Obligations à vérifier avec un juriste

La loi organique n° 2004-63 est citée ici d'après des résumés publics, pas d'après son texte :
- **déclaration** préalable à l'INPDP pour tout traitement, et **autorisation** pour les données de santé ;
- consentement écrit, information avant la collecte, droit d'accès, de rectification et d'effacement ;
- pour un **mineur**, accord du tuteur et, selon ces résumés, autorisation du juge de la famille : ce point peut décider de garder le guichet pour les élèves ;
- autorisation pour tout hébergement hors de Tunisie.

Une réforme de cette loi est en discussion.

## 5. Limites connues

- Le modèle ne voit pas qu'une photo est celle d'une **autre personne**, ni qu'elle est fabriquée par une intelligence artificielle : c'est le travail de l'agent et du contrôleur.
- Une image effacée reste dans les sauvegardes chiffrées jusqu'à la fin de leur durée de garde (35 jours par défaut). Elle n'y est lisible qu'avec la clé des sauvegardes et celle des comptes.
- Un dessin réaliste peut être pris pour un visage. Il finit devant un agent ou un contrôleur.
- Les seuils ont été réglés sur peu d'images. Avant une mise en service, il faut les mesurer sur des photos variées (teint, voile, lunettes, âge, téléphone modeste) et publier le taux d'erreur.

## 6. Sources
- OWASP : [File Upload Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/File_Upload_Cheat_Sheet.html)
- BSI : [OFIQ, qualité d'une photo de visage](https://www.bsi.bund.de/dok/OFIQ1-e) (norme ISO/IEC 29794-5)
- INPDP : [procédures préalables](https://www.inpdp.tn/Procedures.pdf) ; NovaHoster : [résumé de la loi](https://www.novahoster.tn/blog/protection-donnees-personnelles-entreprise-tunisienne/)
- Modèles : [YuNet](https://github.com/opencv/opencv_zoo/tree/main/models/face_detection_yunet) (visages, MIT), [OpenNSFW](https://github.com/yahoo/open_nsfw) (contenu explicite, BSD) par le paquet [opennsfw-standalone](https://pypi.org/project/opennsfw-standalone/) (MIT)
