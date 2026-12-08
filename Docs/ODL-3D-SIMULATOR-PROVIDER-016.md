# ODL-3D-SIMULATOR-PROVIDER-016

## Accès aux maillages de simulateur

| Outil | Méthode décrite par l’éditeur | Accès évalué pour ODL |
|---|---|---|
| ACE Livery Tool | Prépare les voitures depuis une installation Steam locale d’Assetto Corsa EVO et conserve un cache local. | Le SDK Kunos documente un parcours pour les véhicules créés par les moddeurs. Les conditions publiées du SDK encadrent l’usage personnel non commercial. Il faut une permission distincte pour les maillages d’origine des véhicules du jeu. [ACE Livery Tool](https://github.com/agastal/AceLiveryTool-Release) · [Conditions du SDK Kunos](https://store.steampowered.com/eula/4813350_eula_0) |
| ACR Livery Tool | Prépare les voitures depuis l’installation locale d’Assetto Corsa Rally. Son dépôt annonce un cache local et l’utilisation d’une bibliothèque de décompression. | 505 Games documente le parcours de livrées et ses gabarits. Les sources consultées ne fournissent pas d’interface d’export des géométries d’origine. [ACR Livery Tool](https://github.com/agastal/AcrLiveryTool-Release) · [Gabarits de 505 Games](https://support.505games.com/hc/en/assetto-corsa-rally/articles/assetto-corsa-rally-0-6-update-steam-6) |
| Gonky Car Studio | Lit l’installation locale d’Automobilista 2 et affiche les modèles installés, y compris les mods et les variantes. | Reiza fournit les gabarits et le format des livrées. Le site de Gonky décrit le fonctionnement de son application et ne publie pas d’interface de mise à disposition des maillages à ODL. [Gonky Car Studio](https://gonkyracing.com/fr/car-studio) · [Gabarits Reiza](https://forum.reizastudios.com/threads/ams2-user-livery-overrides.14819/) |

Model Finder et UV Match peuvent déjà recevoir un GLB ou glTF dont le droit d’usage local et d’adaptation a été établi. La qualification d’un vrai véhicule exige le modèle et la variante exacts, la version du jeu, le gabarit d’origine et les preuves de concordance UV. La qualification future d’un fournisseur natif dépend d’un export documenté ou d’une autorisation de l’éditeur qui couvre la lecture des données et l’utilisation de la géométrie dans ODL. Les documents consultés décrivent des pratiques de lecture locale, avec des droits et des interfaces à vérifier séparément pour ODL. Les travaux 016 n’embarquent aucun original de simulateur.

## Pare-brise indépendant

Le mode **016 · Reconstruction indépendante du pare-brise** construit une seule surface quadratique dans le repère calibré à partir de contours complets. L’intersection des silhouettes borne la profondeur. Les milieux des intervalles de profondeur guident la surface. Les triangles du vitrage du 015 servent de comparateur lors de la recette. La découpe projette le vitrage dans les vues d’ajustement, avec une tolérance de deux pixels. Les vues rasantes sont conservées dans la détermination du volume et le rapport. Elles sont écartées de la découpe quand trois vues à incidence suffisante sont disponibles. La forme est contrôlée dans des vues réservées avant assemblage. Les panneaux peignables bornent les intersections possibles et gardent leurs triangles et leurs coordonnées UV.

Les contrôles réservés mesurent l’IoU du contour du composant. Le moteur exige au moins deux masques indépendants. Avec un remplacement retenu, il retire l’ancienne primitive du pare-brise et les triangles non peignables qui se superposent localement au nouveau vitrage. Les vitrages latéraux, les roues, les optiques et les éléments aérodynamiques restent des candidats à une construction indépendante. La recette de ce complément commence par le vitrage avant.

Les masques restent des annotations de composant entier. Leur cohérence et la calibration des poses déterminent la qualité du résultat. Exécuter le banc avec `ODL_WINDSCREEN_BENCHMARK=1` et les sources de la recette MESH-015. Les fichiers `qualification-composant-016.json` donnent les scores par vue, les distances par rapport à la surface autorisée et le verdict. Le GLB de la pièce et le GLB assemblé sont exportés pour inspection.

| Mesure | GT Race Car | Executive Sedan |
|---|---:|---:|
| IoU du contour du pare-brise, moyenne sur quatre vues réservées | 52,5 → 93,1 % | 48,2 → 93,5 % |
| Erreur géométrique p95 du vitrage isolé | 11,1 → 10,3 mm | 27,3 → 10,5 mm |
| Triangles du vitrage 016 | 7 197 | 6 631 |
| Anciennes faces retirées à l’assemblage | 44 235 | 36 153 |
| IoU de silhouette du véhicule entier | 94,51 → 95,25 % | 95,15 → 95,95 % |
| Écart des raccords UV vérifiés, p95 | 6,19 → 6,19 mm | 5,61 → 5,61 mm |

Les deux pare-brise ont été remplacés dans les sorties qualifiées. Les gros plans montrent la disparition des stries sur la majeure partie de la surface centrale. Il reste des irrégularités au contact de la carrosserie, dont une bande supérieure visible sur la berline. Le résultat concerne le pare-brise avant. Les autres composants du véhicule restent au niveau de la reconstruction antérieure. Les tests comparent les triangles peignables et leurs coordonnées UV à l’identique avant et après l’assemblage.

## Expérimentations génératives

La même image de trois-quarts rendue sur fond transparent est utilisée pour la GT Race Car de vinish.dev sous CC BY 4.0. TRELLIS-image-large a généré un GLB sur le démonstrateur communautaire. La seconde génération, sur l’Executive Sedan, a reçu un refus du quota ZeroGPU. TripoSR a généré un GLB pour chaque véhicule en local sur CPU, avec les poids officiels Stability AI, le code VAST-AI figé à `107cefd` et l’extraction d’isosurface sur une grille de 192 par axe. Le rendu utilise le même matériau gris et un cadrage normalisé. Les GLB générés restent utilisables pour examiner les volumes. Leur correspondance avec les UV d’un template simulateur reste à établir. [TripoSR](https://github.com/VAST-AI-Research/TripoSR) · [Poids officiels TripoSR](https://huggingface.co/stabilityai/TripoSR) · [TRELLIS](https://github.com/microsoft/TRELLIS) · [Démonstrateur TRELLIS](https://huggingface.co/spaces/trellis-community/TRELLIS) · [GT Race Car](https://vinish.dev/free-3d-models/racing) · [Executive Sedan](https://vinish.dev/free-3d-models/realistic-cars) · [Licence CC BY 4.0](https://creativecommons.org/licenses/by/4.0/)

Les entrées et les vues sont reproductibles depuis Blender avec `Scripts/automesh_ai_review.py`. L’inférence locale utilise `Scripts/automesh_triposr_experiment.py` et un environnement Python séparé du produit. Le client de recette publique `Scripts/automesh_trellis_experiment.mjs` reçoit le dossier de l’image autorisée et consigne les résultats de la file de génération. Le lot conserve l’inférence facultative et le modèle est inspectable dans un GLB distinct.

Sur la GT, TRELLIS produit 10 438 triangles et restitue plus clairement la silhouette, l’aileron et les passages de roue. TripoSR produit 46 276 triangles sur la GT et 47 048 sur la berline. Les détails et les plans sont plus irréguliers sur ces deux sorties. Le recalage rigide pour les planches s’appuie sur la silhouette de l’image d’entrée et le sens de l’aileron de la GT. Il sert à la comparaison visuelle et laisse les fichiers générés tels qu’ils ont été exportés. Les cartes et cotes des simulateurs restent à vérifier séparément.

La Release Windows x64 est implantée sur l’installation de référence E:. La recette a validé les deux remplacements, les contrôles ciblés d’UV et de reconstruction et le contrôle natif de l’accueil, des calques et des propriétés.
