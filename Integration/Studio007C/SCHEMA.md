# Proposition documentaire 007C

Statut expérimental soumis à validation. Le fichier reste une archive ODL. La candidate réemploie le graphe du document natif et la sérialisation des objets ODL. Aucun nouveau numéro de schéma général n’est adopté. Les démonstrations utilisent le schéma interne 3 et le marqueur de manifeste OpenDarkLivery.007C-preview. Les projets 2D V6 suivent toujours le chemin normal. La présence d’un modèle 3D de référence en 2D ne suffit pas à activer le Studio.

## Propriété et reconstruction

| Emplacement | Rôle |
|---|---|
| manifest.json | Identité du document, version interne et empreinte du document. La marque expérimentale est réservée au Studio, même après retrait de la dernière projection. |
| document.json, livery | Véhicule studio3d, taille, modèle, empreinte du maillage, canal UV confirmé, identités des calques techniques, empreintes du guide et de la protection. |
| layers et objects | Calques et objets ODL, groupes, textes, tracés, dégradés, sources et clones liés. Pour les deux exemples, rendre visible « Sources et masques UV » afin de les éditer. |
| studio007B[] | Nom hérité pour relire B. Chaque relation v1 contient id, document, source, cache, vehicle, mesh, atlas, mask, material, channel et guard. |
| hit | Point, direction et UV, face et nœud du maillage. Width et Height en mètres, Angle en degrés, Distance, Perspective. |
| limits | Include et Exclude référencent des objets ODL sur le plan UV. Panels conserve des couples UV d’ancrage sur le modèle contrôlé. Les panneaux sont des composantes connexes du maillage. |
| sourceHash, limitHash, cacheHash | Empreintes du rendu de source, de la contrainte et de l’image dérivée. Aucune recette externe au projet. |
| assets | Ressources du document. Les fonds colorés intégrés sont des images. Le cartouche reste un groupe éditable indépendant dont les rendus projetés sont dérivés. |

Les coordonnées de visée proviennent du lancer de rayon dans la vue, relayé à l’atlas TEXCOORD_0. Le moteur de 007B conserve l’occlusion et la couverture UV unique. La restriction aux surfaces intersecte le résultat de projection visible. Une surface ambiguë est refusée. L’alpha des formes retenues multiplie la couverture, puis l’inverse de l’alpha des exclusions est appliqué. La protection est réappliquée au composite. Les sources liées et formes de masque sont exclues de la diffuse tant que les liens existent. Une forme ordinaire redevenue indépendante peut être visible dans l’atelier. 

La mise à jour conserve les identifiants et l’ordre des relations. Un cache RGBA manquant peut être remplacé provisoirement par une image transparente si ses références appartiennent exclusivement à des caches de projection et si les contrôles de taille et de ressource technique sont satisfaits. Le recalcul reprend les graphismes à l’ouverture du Studio et avant son export DDS. Une source absente ou corrompue ne doit pas être inventée. Le modèle et le moteur doivent être disponibles dans l’installation 007C. L’archive ne redistribue pas le véhicule.

## Commandes et compatibilité

- Le menu Projection permet d’inclure ou exclure la forme sélectionnée, d’ajouter une surface visée, de retirer le masque, de dupliquer ou de copier puis coller dans le document courant. La copie de relation est locale à cet atelier. Le presse-papiers générique reste celui d’ODL.
- Dissocier conserve l’image courante indépendamment de la source. Supprimer la projection retire son cache. La suppression en cascade cible la source, ses clones racines et les projections dépendantes. Les commandes utilisent l’historique ODL. Les objets verrouillés font obstacle à une suppression explicite.
- L’écriture filtre les références orphelines après une suppression générique. Un cache subsistant sans source devient une image indépendante. La suppression explicite du Studio est préférable pour contrôler le résultat.
- Les projets 007B sont lus avec leurs champs facultatifs absents. Une sauvegarde de ces documents Studio dans C utilise la marque C. Conserver l’original B. Les fichiers 2D ordinaires n’exigent aucune migration. Le banc de lecture de la DLL B accepte le témoin V6 Peugeot et refuse la démonstration C avec « Format ou version ODL non pris en charge ». Les autres lecteurs historiques n’ont pas tous été exécutés.
- Avant adoption, valider le nom et le versionnement de l’extension, la politique de dissociation, les groupes imbriqués et l’échange interdocuments. Prévoir une migration sur copie avec comparaison des identifiants et du rendu. Aucun déploiement de ce schéma dans la Release.
