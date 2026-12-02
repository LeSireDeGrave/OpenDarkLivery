# Techniques ArmorPaint dans le Studio 3D

ODL utilise la révision `f6b4bbe6fe6526a24308961884adb684a33f868f` du dépôt officiel `https://git.armorpaint.org/armorpaint.git`. Le miroir GitHub et le site public servent de références complémentaires. La licence zlib est conservée à l’identique dans [ArmorPaint-license.md](Licenses/ArmorPaint-license.md). Les portages sont marqués dans leurs fichiers source. Le projet ODL et sa distribution restent sous GPL v3. Les bibliothèques, binaires, textures de bruit et modèles d’ArmorPaint ne font pas partie du portage. [Dépôt officiel](https://git.armorpaint.org/) · [Licence](https://git.armorpaint.org/blob/license.md) · [Miroir GitHub](https://github.com/armory3d/armorpaint)

## Code réutilisé

| Fichier à la révision étudiée | Fonction d’origine | Intégration dans ODL |
|---|---|---|
| [paint/sources/io/import_envmap.c](https://git.armorpaint.org/blob/paint/sources/io/import_envmap.c) | `import_envmap_get_spherical_harmonics`, projection RGB sur neuf harmoniques et préparation de la radiance | Portage C# dans `ShowroomEnvironmentLight`. Intégration par angle solide du texel Radiance, avec le repère Y vertical d’ODL. |
| [paint/shaders/deferred_light.shader](https://git.armorpaint.org/blob/paint/shaders/deferred_light.shader) | `sh_irradiance` et `mip_from_roughness` | Évaluation de l’irradiance diffuse en GLSL et C#. Radiance filtrée à un niveau choisi par la rugosité. Le vernis utilise une réflexion plus étroite. |
| [paint/shaders/prefilter_envmap.shader](https://git.armorpaint.org/blob/paint/shaders/prefilter_envmap.shader) | Échantillonnage de l’hémisphère pondéré par le cosinus et mélange des directions | Portage C# avec 32 directions déterministes à la place de l’image de bruit. La radiance native constitue le niveau zéro. Les niveaux filtrés sont mis en cache et transférés dans la même texture OpenGL. |
| [paint/sources/render/make_paint.c](https://git.armorpaint.org/blob/paint/sources/render/make_paint.c) | Hermite cubique du masque de pinceau | Portage C# dans `RasterPaintStroke` pour les marques projetées. La forme reste réglable par la dureté et la marge d’anticrénelage d’ODL. Les pixels produits passent par les mêmes calques UV, protections et exports. |

Le calcul des harmoniques et du préfiltrage s’exécute une fois par HDRI. La surcouche GPU utilise les fonctions OpenGL ES 3 et OpenGL 3.3 déjà requises par le showroom. Le repli CPU exploite les mêmes données de radiance. L’orientation de l’environnement est définie dans le repère du modèle, avec la rotation d’éclairage du showroom. Les scènes sans HDRI gardent l’éclairage direct et les réglages de présentation existants. Les textures et cartes exportées au simulateur suivent les contrats de livraison du jeu.

## Revue des autres composants

| Domaine | Sources examinées et dépendances | Décision |
|---|---|---|
| Rasterisation et plateformes | `base/sources/backends/vulkan_gpu.c`, `metal_gpu.m`, `paint/project.c` et `base/tools/kong/kong_spirv.c`, `kong_metal.c`. Backends du moteur natif et compilateur Kong, dont les notices sont dans `base/assets/licenses`. | ODL garde son backend Avalonia/OpenGL. La recette Windows passe par ANGLE et Direct3D 11. Vulkan et Metal sont des backends natifs dans le code étudié. Leur adoption impliquerait de gérer surfaces, synchronisation et ressources en parallèle du moteur actuel. |
| Matériaux, HDR, reflets | `paint/shaders/deferred_light.shader`, `world_pass.shader`, `compositor_pass.shader`, `paint/sources/render/make_mesh.c`. G-buffer, textures et paramètres générés par Kong. | Intégration ciblée de l’irradiance et de la radiance HDRI. Le G-buffer différé et le tonemapping filmique restent dans ArmorPaint. |
| Peinture, projection, logos et coutures | `paint/sources/render/make_brush.c`, `make_paint.c`, `render_path_paint.c`, `paint/shaders/compute/dilate_index.shader`, `dilate.shader`, `blur_seam.shader`. Directions de caméra, masques du G-buffer, espace UV et textures de calques. | Le masque cubique est porté sur la projection d’ODL. Profondeur, UV partagés, symétrie, historique et raccords suivent les outils natifs. La dilation export d’ODL remplit déjà les marges en protégeant les pixels réservés. |
| Calques, mises à jour et mémoire | `paint/sources/slots/slot_layer.c`, `paint/sources/util/util_layer.c`, `paint/shaders/layer_merge.shader`. Textures et historique résidents du moteur natif. | La composition d’ODL continue à alimenter les mises à jour partielles existantes par rectangles. Le stockage de l’historique natif d’ArmorPaint dépend de son moteur et de ses formats. |
| Matériaux procéduraux | `paint/sources/nodes_material/checker_texture_node.c`, `wave_texture_node.c`, `gabor_texture_node.c`. Génération de shader via le parseur de nœuds. Les sources dérivées de Cycles ont une notice Apache 2.0 distincte dans `paint/assets/licenses/license_cycles_nodes.md`. | Les préréglages existants bénéficient de la radiance filtrée. Une bibliothèque de graphes indépendante du format des simulateurs et un éditeur de nœuds restent à développer. |
| Anticrénelage et ray tracing | `paint/shaders/taa_pass.shader`, `supersample_resolve.shader`, `paint/sources/render/render_path_raytrace.c`, `render_path_raytrace_bake.c`. Historique temporel, G-buffer et backend de rayons. | Le MSAA actuel reste actif. Aucun compilateur de shader ni backend de rayons supplémentaire dans la Release. |
| Sculpture et normales | `paint/sources/render/make_sculpt.c`, `paint/sources/nodes_mesh/mesh_smooth_node.c`, `paint/sources/util/util_mesh.c`. Déformation GPU par couches, lissage et agrégation de normales. | Les normales peuvent être recalculées sur une géométrie inchangée. Le lissage de positions nécessite des contraintes aux bords, aux coutures et sur les points mesurés. AutoMesh garde ses correspondances UV mesurées et exporte l’enveloppe approximée à part. |

## Recette

Le banc Windows ouvre les mêmes trois projets ODL avant et après. Il utilise un HDRI de référence 128 × 64 généré pour cette recette, une caméra identique, la même texture embarquée et des captures de 960 × 540. Les finitions brillante, mate et métallique sont vérifiées sur GPU et CPU. Le temps GPU de la capture inclut lecture et encodage PNG. L’occupation RAM relevée est le working set du processus. Le pilote ANGLE de la recette ne communique pas la mémoire vidéo libre à cette interface. Les journaux, captures et JSON de temps se trouvent sur E: dans `OpenDarkLivery/Development/qualification/ODL-3D-ARMORPAINT-001`.

Les tests vérifient la conservation d’une radiance uniforme, la différence de couleur entre hémisphères et la diminution du pic de réflexion pour une surface rugueuse. Un test de pinceau vérifie les valeurs d’alpha des mêmes texels dans la trajectoire 3D et dans l’atelier UV. La recette native de peinture contrôle aussi l’historique, les mises à jour partielles et l’export de la carrosserie de Car Concept. [Crédits de Car Concept](https://github.com/KhronosGroup/glTF-Sample-Assets/blob/main/Models/CarConcept/LICENSE.md) · [Modèles indépendants](https://vinish.dev/free-3d-models/realistic-cars#licence-free-with-credit-cc-by-40)

### Résultats Windows 11

| Véhicule | Capture GPU avant → après | Capture CPU avant → après | RAM avant → après |
|---|---:|---:|---:|
| Car Concept | 66,8 → 72,0 ms | 2 319 → 2 440 ms | 995 → 989 Mio |
| Executive Sedan | 42,6 → 44,2 ms | 371,0 → 372,3 ms | 1 130 → 1 216 Mio |
| Boxy Off-Roader | 38,2 → 37,5 ms | 272,0 → 280,7 ms | 1 252 → 1 248 Mio |

Moyennes des trois finitions dans des exécutions isolées sur RTX 5070 avec ANGLE et Direct3D 11. Le chargement mesuré du HDRI de référence est passé de 10 à 157 ms, préfiltrage compris. Les trois masques de silhouette des captures brillantes sont identiques avant et après. Dans la capture brillante de Car Concept, le nombre de pixels opaques où les trois canaux atteignent au moins 250 sur 255 est passé de 3 207 à zéro. Cette mesure caractérise les hautes lumières de cette configuration d’exposition. Les captures n’établissent aucun gain général de cadence.

La suite ciblée a réussi 14 tests AutoMesh et Studio. La recette native de peinture a produit six mises à jour partielles et conservé un seul transfert de maillage dans son relevé final. Les trois projets se sont ouverts dans l’exécutable x64 publié. La validation graphique Linux et macOS reste à effectuer.
