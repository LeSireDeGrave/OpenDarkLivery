# ODL-3D-HYBRID-017

## Résultat livré

La Release Windows x64 propose **017 · Reconstruction expérimentale du vitrage** dans le dialogue AutoMesh. Les contours latéraux gauche et droit se chargent par la commande existante d’import d’un contour de pièce. La lunette arrière utilise le contour défini depuis le lot 012. Il faut trois poses d’ajustement calibrées et des vues réservées pour chaque pièce. Les masques représentent le contour complet et respectent la résolution de l’ancre. Le mode 016 et les méthodes antérieures restent disponibles.

La méthode fabrique une nappe quadratique par pièce à partir des intervalles de profondeur contraints par les silhouettes, puis la découpe selon les contours calibrés. Elle retire les faces concurrentes non peintes après qualification. Les surfaces peinturables et leurs UV observés restent identiques. La comparaison du nouveau pare-brise avec le 016 teste un pas de triangulation réduit aux raccords. Le gain de recouvrement sur la GT est de 0,38 point, insuffisant pour retenir ce changement. Sur la berline, le recouvrement baisse de 0,03 point. Le pare-brise 016 a été conservé sur les deux.

| Composant | GT Race Car | Executive Sedan |
|---|---|---|
| Pare-brise plus fin | 93,43 % contre 93,05 % en 016. 016 retenu | 93,46 % contre 93,50 % en 016. 016 retenu |
| Lunette arrière | 86,22 % en moyenne. Perte dans les angles rasants | 71,74 %. Vue latérale à 15,0 % |
| Vitre latérale gauche | **92,10 %**, écart p95 de **9,22 mm**, 2 279 nouveaux triangles, 1 841 anciennes faces retirées | 71,91 %. Contour latéral correct de profil avec des zones manquantes sous plusieurs autres angles |
| Vitre latérale droite | 80,95 %. Contour du dessus trop mince et irrégulier | 64,33 %. Transitions et partie arrière incomplètes |

La vitre gauche de la GT est le seul nouveau remplacement qualifié. Elle supprime la majeure partie de l’aspect strié dans le gros plan, avec des marques résiduelles près du bord inférieur. La version 016 de cette zone reposait sur des compléments fragmentés sans pièce latérale individualisée, ce qui empêche un score comparable par primitive. La berline conserve son assemblage 016. Pneumatiques, jantes, optiques, rétroviseurs, aileron, splitter, diffuseur et pare-chocs n’ont pas reçu de nouveau remplacement dans cette livraison. [Gros plan GT](../artifacts/hybrid017-lab/verified/gt-race-car-ff04e5c7/composants-017/detail-piece-sidewindow-left.png) · [Contrôles des pièces GT](../artifacts/hybrid017-lab/verified/gt-race-car-ff04e5c7/composants-017/qualification-composants-017.json) · [Contrôles des pièces berline](../artifacts/hybrid017-lab/verified/executive-sedan-9ebe1895/composants-017/qualification-composants-017.json)

## TRELLIS hors ligne sur la RTX 5070

Le PC expose une RTX 5070 Blackwell SM 12.0, 12 227 Mio de VRAM et 31,06 Gio de RAM utilisable. Au relevé initial, le pilote 621.47 laissait 7 407 Mio de VRAM libre avec les applications présentes. Il annonce CUDA 13.5. Le banc utilise réellement **PyTorch 2.10.0+cu128 et CUDA 12.8**, avec Python 3.12. Le toolkit CUDA système `nvcc` et WSL n’étaient pas disponibles. L’espace libre mesuré avant essai était d’environ 130 Gio sur C: et 2 099 Gio sur E:.

Une seule installation de laboratoire sous C: réutilise le Python portable du lot 016. Les roues du laboratoire occupent 4,69 Gio, les poids TRELLIS nécessaires à la géométrie 2,48 Gio et DINOv2 1,13 Gio. Le premier essai GT à 12 étapes réservait 6 982 Mio de VRAM. La série comparative utilise 25 étapes pour chaque diffusion. Elle charge et libère successivement DINOv2, la diffusion d’occupation, le décodeur d’occupation, la diffusion du volume détaillé et FlexiCubes. Les poids sont chargés depuis le disque vers la RAM avant le transfert sur le GPU. Les vues multiples utilisent l’alternance stochastique fournie par TRELLIS. La berline a nécessité des entrées gris neutre et la normalisation DINOv2 identique à la méthode du dépôt après des résultats vides ou fragmentaires lors du premier essai.

| Véhicule | Entrées | Triangles du GLB brut | Durée des étapes | VRAM réservée max. | RAM résidente / mémoire engagée max. |
|---|---|---:|---:|---:|---:|
| GT | 1 | 439 124 | 27,1 s | 9 084 Mio | 5 166 / 15 612 Mio |
| GT | 3 | 415 426 | 27,6 s | 9 260 Mio | 4 344 / 13 110 Mio |
| Berline | 1 | 411 112 | 41,8 s | 9 342 Mio | 5 174 / 15 737 Mio |
| Berline | 3 | 402 112 | 27,5 s | 9 364 Mio | 4 345 / 13 193 Mio |

Les durées excluent l’import de Python et l’export GLB. Les pics CUDA proviennent de l’allocateur PyTorch. La mémoire résidente et engagée est mesurée par Windows pour le processus. La première exécution de la série inclut davantage de chargements à froid. [GT, 1 vue](../artifacts/hybrid017-lab/results/gt-one-v2.glb) · [GT, 3 vues](../artifacts/hybrid017-lab/results/gt-multi-v2.glb) · [Berline, 1 vue](../artifacts/hybrid017-lab/results/sedan-one-v2.glb) · [Berline, 3 vues](../artifacts/hybrid017-lab/results/sedan-multi-v2.glb)

TRELLIS.2 officiel demande Linux et 24 Go de VRAM dans sa configuration documentée. Les forks proposent des modes plus sobres. La configuration des poids Microsoft appelle toujours DINOv3, dont le téléchargement anonyme répond HTTP 401 et demande l’acceptation d’une licence séparée. Le code et les licences ont été examinés. L’essai local de TRELLIS.2 et sa comparaison GLB restent bloqués par cet accès. Aucune chaîne alternative sans DINOv3 n’a été qualifiée. [Dépôt TRELLIS.2](https://github.com/microsoft/TRELLIS.2) · [Registre des licences](ODL-3D-HYBRID-017-LICENSES.md) · [SBOM](ODL-3D-HYBRID-017.cdx.json)

## Recalage, assemblage hybride et UV

Le banc ajuste l’orientation et l’échelle des trois axes sur le volume AutoMesh 016 issu de la calibration. Les dimensions `largeur × hauteur × longueur` après recalage sont 2,167 × 1,497 × 4,875 m pour la GT et 2,164 × 1,511 × 5,000 m pour la berline. Le recalage impose ces cotes globales, ce qui réserve la comparaison indépendante aux silhouettes et aux écarts de surface. Les JSON de recalage consignent les proportions brutes et les facteurs d’échelle.

| Méthode | Silhouette GT | Écart p95 GT, référence vers modèle | Silhouette berline | Écart p95 berline, référence vers modèle |
|---|---:|---:|---:|---:|
| AutoMesh 016 | 95,25 % | 169 mm | 95,95 % | 495 mm |
| TRELLIS, 1 vue | 81,33 % | 256 mm | 93,89 % | 253 mm |
| TRELLIS, 3 vues | 82,76 % | 252 mm | 90,18 % | 206 mm |
| Hybride expérimental | 82,86 % | 218 mm | 96,54 % | 253 mm |

Les scores de silhouette couvrent quatre vues réservées. Les distances p95 comprennent les zones occultées de l’actif autorisé, particulièrement l’intérieur de la berline. Les mesures en sens inverse, la topologie et les résultats par vue figurent dans les fichiers de qualification. Les trois vues aident la GT dans cette expérience. Sur la berline, une seule image donne un meilleur contour malgré un p95 supérieur. [Mesures GT](../artifacts/hybrid017-lab/results/gt/qualification-ia.json) · [Mesures berline](../artifacts/hybrid017-lab/results/sedan/qualification-ia.json)

Le candidat hybride utilise le volume généré et recalé comme support, écarte les zones en conflit avec les observations disponibles et reconstruit le pare-brise si ses contours le permettent. Les surfaces observées gardent leurs triangles et coordonnées UV à l’identique. Les volumes TRELLIS complémentaires portent la provenance `EstimatedAi`, les raccords `ReconstructedJoin` et le vitrage reconstruit `SegmentedComponent`. Les fichiers d’essai avec UV interpolés sont exportés séparément. UV Match par coïncidence de faces n’a accepté aucune face. La projection contrôlée sur le relevé mesuré a accepté entre **0,42 % et 3,41 %** des triangles selon l’essai. Elle ne fournit pas un atlas simulateur utilisable. Les raccords et chevauchements du candidat hybride restent visibles au gros plan. La comparaison visuelle ne justifie pas son usage dans une livrée de production.

Pour chaque véhicule, les planches en gris neutre couvrent l’avant, l’arrière, les deux profils, le dessus, les deux trois-quarts et deux gros plans. Les caméras restent identiques entre les méthodes de chaque planche. [Planches GT](../artifacts/hybrid017-lab/results/gt/) · [Planches berline](../artifacts/hybrid017-lab/results/sedan/) · [Candidat hybride GT](../artifacts/hybrid017-lab/results/gt/candidat-hybride-017.glb) · [Candidat hybride berline](../artifacts/hybrid017-lab/results/sedan/candidat-hybride-017.glb)

## Reproduction et livraison

Sur le poste de développement, le champ `root` de `artifacts/hybrid017-lab/model-root.local.json` désigne la racine des modèles. Passer ses sous-dossiers `weights1` et `dinov2` aux options `--weights` et `--dino`. En l’absence du fichier local, les outils d’inventaire utilisent la disposition historique.

Utiliser `Scripts/automesh_trellis_local.py` dans l’environnement disposant des révisions épinglées au registre. L’argument `--source` pointe sur le dépôt Microsoft avec son sous-module FlexiCubes, `--weights` sur `pipeline.json` et les quatre checkpoints de géométrie, et `--dino` sur la configuration et le safetensors DINOv2 à registres. Le script accepte une ou plusieurs vues RGBA authentiquement détourées et `--output` désigne le GLB. Le recalage utilise `Scripts/automesh_trellis_align.py`. Blender a seulement servi à préparer les photographies d’entrée de la recette. Les contrôles et planches finaux emploient le moteur diagnostique ODL.

Le filtre `ReconstructIndependentVehicleFromRenderedCalibrationOnly` avec `ODL_HYBRID_BENCHMARK=1` produit les planches des composants. Le filtre `QualifyLocalTrellisAgainstIndependentVehicleViews` utilise le dossier indiqué par `ODL_TRELLIS_QUALIFICATION` avec les quatre GLB recalés. La Release x64 a été construite sans avertissement. Les sept contrôles ciblés, la recette Windows native, les deux qualifications de vitrage et l’essai hybride ont réussi. L’unique installation de référence E: contient les mêmes binaires que la Release vérifiée.

Le travail sur le fournisseur de modèles et les demandes préparées pour les éditeurs figurent dans la [note Simulator Model Provider](ODL-3D-HYBRID-017-PROVIDERS.md).
