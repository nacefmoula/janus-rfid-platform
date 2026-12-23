# Site Janus

Application Angular 22 de la plateforme : une interface par rôle, sur ordinateur et téléphone.

```bash
npm ci
npm start                                               # http://localhost:4200, relié à l'API locale (port 5080)
npm test -- --watch=false                               # tests dans un navigateur
npm run build
```

| Dossier | Contenu |
|---|---|
| `src/app/core` | Session, appels à l'API, gardes, formats |
| `src/app/shell` | Cadre de bureau, et cadre de poche pour le contrôleur et le voyageur |
| `src/app/features` | Un dossier par écran |
| `src/app/city`, `src/app/objects` | Ville et objets en 3D |
| `src/app/shared` | Boîtes de dialogue, graphiques, composants communs |
| `src/styles` | Couleurs, typographie, mise en page |
| `src/testing` | Outils de test |
| `nginx` | Entrées HTTP, HTTPS et équipements, en-têtes de sécurité |
| `public` | Polices, images et données de la ville |

## Règles de l'interface

- Aucun texte sur une photo ou sur la 3D : un texte est toujours sur une surface opaque.
- Le contraste d'un texte est d'au moins 4,5:1 ; un état se lit sans la couleur.
- Le moteur 3D se charge après la première page et ne bloque rien. Sans WebGL ou avec un mouvement réduit, l'écran reste complet.
- Aucun chiffre inventé : un écran sans donnée le dit et propose quoi faire.
- Un numéro de carte ou un nom ne va jamais dans une adresse.
- Le mode de session est un cookie que la page ne peut pas lire ; rien de secret n'est gardé dans le navigateur.

L'image de production sert le site avec nginx, sans privilège et en lecture seule. Voir [ARCHITECTURE](../../docs/ARCHITECTURE.md) et [DEPLOIEMENT](../../docs/DEPLOIEMENT.md).
