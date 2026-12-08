# ODL-3D-MESH-015

## Origine des défauts

Les mêmes GLB gris opaques reproduisent les stries du pare-brise, les bords troués et les marches du splitter de la GT dans ODL GPU, ODL CPU et Blender. Le changement de moteur modifie l’ombrage et la visibilité de quelques fragments. Le tampon de capture GPU utilise 24 bits de profondeur, tandis que le moteur CPU compare des profondeurs réciproques en virgule flottante. La répétition des défauts avec ces deux méthodes et dans Blender situe leur cause principale dans la géométrie. Le vitrage du GLB de travail est en mode `BLEND` avec un alpha de 0,78. Le diagnostic supprime cette variable en utilisant des matériaux gris opaques et laisse le matériau de travail dans le modèle livrable.

Les vues par provenance isolent les observations UV, les panneaux interpolés, les raccords, les enveloppes et les composants calibrés. Le pare-brise du 012 contient plusieurs couches issues du volume d’intersection des silhouettes. Ses surfaces extérieures gardent les marches de l’échantillonnage et les limites fragmentées de ce volume. Autour des roues, les enveloppes de repli subsistent à côté des pneus et jantes calibrés. Le classement sémantique du 012 répartit les fragments entre roues, ailes et pièces indéterminées. Les compléments du splitter et de l’aileron sont eux aussi issus de silhouettes. Les stries dans ces zones survivent aux rendus opaques et au changement de profondeur.

Les JSON de topologie comptent les faces dégénérées, les doublons géométriques dans chaque provenance, les sommets coïncidents, la fragmentation, les arêtes non-manifold, les orientations incohérentes et les intersections avec la surface peignable. Les bords ouverts incluent les limites de pièces et d’îlots légitimes. Les rapports de correction indiquent les faces effectivement retirées et les normales corrigées, par primitive.

## Nettoyage natif

Le choix **015 · Contrôle et nettoyage des compléments** dans le dialogue de reconstruction applique une passe au résultat de la reconstruction calibrée. Les maillages UV et leurs triangles, normales, coordonnées et affectations de matériau sont conservés à l’identique. Le 015 retire les doubles faces non peintes et les faces dégénérées au sein d’une primitive. Pour les compléments concurrents, il exige quatre sondes couvertes par un composant mieux documenté. La projection directionnelle vérifie aussi la roue depuis l’extérieur de l’essieu et les vitrages depuis le côté exposé. Les suppressions près de la peinture exigent à la fois un recouvrement local et une intersection ou une occultation constatée.

Le nettoyage retire les faces du revers d’un vitrage lorsqu’une couche antérieure les masque sur toutes les sondes. Une passe de retopologie locale échantillonne la première surface du composant, estime une tendance quadratique robuste et construit un maillage de l’enveloppe extérieure. Le candidat doit conserver au moins 98 % de la couverture projetée de la surface extérieure source à une distance d’au plus un demi-pas du volume. Les faces qui croisent la peinture ou contredisent la visibilité des mesures sont écartées. Le journal rapporte le taux de couverture du candidat. Les corrections de normales n’affectent que les compléments et gardent les discontinuités de sommets et de matériaux existantes.

Open3D fournit le diagnostic des auto-intersections, des bords et des composantes, la suppression de faces dégénérées ou dupliquées et la fusion de sommets. Le 015 utilise les opérations locales applicables aux compléments avec l’index spatial déjà présent dans ODL. La fusion globale et les suppressions automatiques par aire au voisinage d’une arête non-manifold peuvent modifier les coutures ou supprimer des ouvertures légitimes. Blender sert à la comparaison indépendante et reste facultatif. [API TriangleMesh d’Open3D](https://www.open3d.org/docs/release/python_api/open3d.geometry.TriangleMesh.html)

## Pourquoi d’autres outils présentent des modèles plus propres

ACE Livery Tool et Gonky Car Studio indiquent lire les voitures depuis l’installation locale du simulateur. Ils partent de la géométrie du jeu. AutoMesh reconstruit une surface à partir des contours, des captures et des points calibrés disponibles. Ces deux parcours fournissent au moteur de rendu des entrées différentes. Le 014 s’est concentré sur la construction paramétrique de nouveaux panneaux alors que les principales marques visibles provenaient encore des compléments du 012. [ACE Livery Tool](https://github.com/agastal/AceLiveryTool-Release) · [Gonky Car Studio](https://gonkyracing.com/fr/car-studio)

Model Finder et UV Match continuent de traiter les modèles importés indépendamment d’AutoMesh. Reiza publie le gabarit d’Automobilista 2 pour la BMW M Hybrid V8 et iRacing fournit les gabarits via son interface. Les pistes de maillage examinées demandent encore une provenance et des droits d’adaptation vérifiables avant de pouvoir contrôler leur correspondance avec ces gabarits. [Gabarits Reiza](https://forum.reizastudios.com/threads/ams2-user-livery-overrides.14819/) · [Gabarits iRacing](https://support.iracing.com/support/solutions/articles/31000133480)

## Recette

Les références GT Race Car et Executive Sedan de vinish.dev sont sous CC BY 4.0. Les sept planches à cadrage commun et les détails du pare-brise et de la roue comparent la référence, le 012 et le candidat 015 effectivement produit. Les versions 010, 011, 012 et le candidat 014 de la GT ont aussi un audit. Pour la berline, le 014 s’était replié sur le 012. Les quatre vues réservées servent à mesurer la silhouette, la visibilité de la peinture, le placement de la décoration et les coutures UV. [GT Race Car](https://vinish.dev/free-3d-models/racing) · [Executive Sedan](https://vinish.dev/free-3d-models/realistic-cars) · [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/)

Activer `ODL_CLEANUP_BENCHMARK=1` avec les dossiers d’actifs et de sortie de la recette FORM-014. La recette native `ODL_MESH_REVIEW` ouvre les mêmes `gris-012.glb` et `gris-015.glb` que `Scripts/automesh_review_blender.py`. Blender s’exécute en arrière-plan pour cette comparaison.

| Mesure | GT 012 → 015 | Berline 012 → 015 |
|---|---:|---:|
| Triangles totaux | 279 455 → 265 341 | 256 918 → 246 631 |
| Faces concurrentes retirées | 966 | 983 |
| Faces de revers retirées | 13 147 | 9 302 |
| Cellules UV occultées par les compléments, somme sur quatre vues | 856 → 852 | 393 → 392 |
| Cellules UV visibles, somme sur quatre vues | 57 002 → 57 007 | 42 954 → 42 954 |
| Placement RMS moyen sur quatre vues | 0,376 → 0,376 px | 0,444 → 0,444 px |
| Raccords vérifiés, p95 | 6,19 → 6,19 mm | 5,61 → 5,61 mm |
| IoU de silhouette moyenne | 94,58 → 94,51 % | 95,21 → 95,15 % |
| Arêtes ouvertes comptées par provenance | 94 103 → 100 031 | 95 830 → 99 335 |

Le 015 réduit les surfaces concurrentes avec une légère baisse de couverture de silhouette. Les maillages peignables des deux sorties 015 sont identiques à ceux des sorties 012. L’audit compte zéro face dégénérée, zéro doublon exact par provenance et zéro intersection transverse avec la peinture dans ces deux sorties. Le comptage des bords ouverts augmente après retrait des faces de revers.

La retopologie d’essai couvrait 71,1 % de l’extérieur du pare-brise de la GT et 62,6 % de celui de la berline. Avant application du contrôle de couverture, l’écart p95 au vitrage de référence passait de 11,1 à 101,6 mm sur la GT et de 17,7 à 76,8 mm sur la berline. Le 015 livré écarte ces remplacements et conserve les p95 du 012. Les stries du vitrage, les fragments autour des passages de roue, les contours des optiques et les marches des autres compléments volumétriques restent visibles. Le lot améliore le nettoyage local. Il reste en deçà de la qualité professionnelle demandée. Les données manquantes sont des masques distincts et cohérents pour les vitrages latéraux, les passages de roue, le splitter, l’aileron et le diffuseur, ainsi que des observations de profondeur ou des sections alignées sur leurs bords.

La recette Windows a validé le nettoyage sélectif, UV Match avec reprise hors ligne, l’accueil, les calques et les propriétés, ainsi que les captures GPU et CPU des deux modèles. La Release x64 a été installée et vérifiée dans `E:/OpenDarkLivery/Development/bin/OpenDarkLivery.Candidate/Release/net10.0`.
