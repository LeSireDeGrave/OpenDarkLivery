# Import PSD et XCF

Depuis l’accueil, **Créer depuis un PSD ou XCF** ouvre le sélecteur. Le même choix est disponible depuis **Fichier → Ouvrir** et par glisser-déposer d’un fichier. **Document graphique libre** ouvre les calques dans l’éditeur et ajoute un calque de décoration. **Template UV pour une voiture** ouvre la sélection du véhicule, puis la préparation du guide. Dans les ressources du véhicule, la commande **Importer un template PSD ou XCF** donne accès au même parcours UV.

Un document libre se sauvegarde en `.odl` V4. La commande **Livrée → Appliquer le design à une voiture** crée un projet dérivé. Quand la page importée et l’atlas partagent la même grille, la position des éléments reste alignée sur les UV. Le fichier libre reste indépendant. L’atelier UV 2D fonctionne sans OBJ.

Le rapport d’import reste accessible dans **Fichier → Rapport d’import PSD / XCF** après réouverture du document libre ou de sa livrée dérivée.

## Compatibilité PSD

| Fonction | État | Traitement |
| --- | --- | --- |
| PSD v1 RVB 8 bits par canal | Conservé | Décodage direct des canaux bruts, PackBits, ZIP et ZIP avec prédiction. Photoshop est facultatif. |
| Dimensions, origine, noms, groupes, ordre, visibilité, positions, opacité et alpha | Conservés | L’origine du canevas est en haut à gauche. L’échelle de placement de l’éditeur est de 96 px par pouce. |
| Masque raster utilisateur actif | Converti | Application à l’alpha du calque. Les masques de groupe, secondaires ou désactivés et les paramètres de densité ou de contour progressif sont signalés. |
| Fusion | Convertie | Normal, Produit, Écran, Incrustation, Différence, Obscurcir, Éclaircir, Densité couleur − et +, Lumière crue, Lumière tamisée et Exclusion ont un équivalent Skia pour les calques pixel. Les autres modes utilisent Normal avec un diagnostic. |
| Profil ICC RVB | Converti | Un profil compatible est converti en sRGB. En l’absence de profil, les pixels sont interprétés en sRGB. |
| Texte et objet dynamique | Convertis si les pixels sont présents | Le rapport identifie le contenu importé comme image, ou absent lorsque le calque n’a pas de pixels exploitables. |
| Tracés Bézier des ressources PSD | Convertis | Courbes éditables dans le calque masqué **Tracés importés**. Les masques vectoriels appliqués aux calques restent distincts de cette conversion. |
| Effets, calques de réglage, fond distinct, écrêtage et plages de fusion personnalisées | Non transposés dans le document libre | Le rapport indique les fonctions détectées. Le réglage Niveaux peut être repris séparément par le parcours UV PSD lorsque sa structure est compatible. |
| PSB, CMJN, Lab, PSD 16 ou 32 bits | Non pris en charge | Diagnostic à l’ouverture. |

Le lecteur suit le format des ressources et des canaux publié par Adobe. [Spécification Photoshop PSD](https://www.adobe.com/devnet-apps/photoshop/fileformatashtml/)

## Compatibilité XCF

| Fonction | État | Traitement |
| --- | --- | --- |
| XCF RVB, gris ou indexé 8 bits gamma | Pris en charge | Entêtes historiques à v026, pointeurs 32/64 bits et tuiles brutes, RLE ou zlib. Les versions et fonctions effectivement exercées figurent dans la recette. |
| Dimensions, origine, noms, groupes, ordre, visibilité, positions, opacité et alpha | Conservés | Les décalages négatifs sont admis dans les limites de l’éditeur. Alpha de palette 8 bits conservé avec la couleur de l’index. |
| Masque raster actif d’un calque | Converti | Application à l’alpha du calque. Les masques désactivés, de groupe, et l’aperçu du masque seul sont signalés. |
| Fusion | Convertie | Équivalents Skia pour Normal, Produit, Écran, Incrustation moderne, Différence, Assombrir, Éclaircir, Densité − et +, Lumière dure, Lumière douce et Exclusion. Les autres modes utilisent Normal. La composition GIMP linéaire, LAB, perceptuelle ou avec détourage peut produire un résultat différent. |
| Profil ICC RVB | Converti | Un profil compatible est converti en sRGB. Un profil gris personnalisé est refusé. |
| Texte et calque vectoriel | Convertis si les pixels sont présents | Le rapport identifie le contenu rasterisé. |
| Tracés Bézier `PROP_VECTORS` et structures de chemin depuis XCF v018 | Convertis | Courbes éditables dans **Tracés importés**. L’ancien conteneur `PROP_PATHS` est signalé. |
| Filtres GEGL, transformations non destructives, liens, canaux, sélections sauvegardées | Non transposés | Seuls les pixels incorporés sont utilisés. Aucun lien externe n’est suivi. Les filtres GEGL actifs restent signalés. |
| Précisions linéaires, 16 et 32 bits | Non prises en charge | Diagnostic à l’ouverture. |

GIMP choisit la version XCF minimale d’après les fonctions utilisées. Les formats v003 et v011 ont été exercés avec de vrais fichiers écrits par GIMP, et v023 avec les fichiers de recette modernes. Le binaire GIMP 2.10 n’a pas été exécuté pendant cette qualification. [Spécification XCF de GIMP](https://developer.gimp.org/core/standards/xcf/) · [Notes GIMP 2.10](https://www.gimp.org/release-notes/gimp-2.10.html)

## Porsche 911 RSR-19 GTE

Le PSD fourni mesure 4096 × 4096. Son bloc de calques contient **55 enregistrements**. Le décodage distingue **39 calques, 8 groupes et 8 marqueurs de fin de groupe**. Le XCF fourni mesure 4096 × 4096 et contient **63 entrées**, dont les groupes. Les deux inventaires comprennent **Wireframe**, **Region**, **Number Plates**, **Class Stickers** et **Plastic**.

Le parcours UV associe ce template à la **Porsche 911 RSR-19 GTE** (`Porsche_911RSR-19_2023`). Il incorpore le guide Wireframe, les plaques et autocollants de classe verrouillés et les références techniques. **Region** reste une référence et la carte de matériaux `customskin_region.tga` passe par la validation LMU. Une référence Plastic opaque sur tout l’atlas est rangée avec les références masquées pour laisser la peinture visible.

## Recette et stockage

La recette Windows dans l’application Avalonia vérifie l’ouverture des deux fichiers, l’ajout d’un objet, l’écriture et la réouverture en `.odl`, puis l’application à la Porsche et la création UV sans OBJ. Elle vérifie les calques protégés, l’association GTE et les empreintes SHA-256 des sources avant et après. Les fichiers GIMP de recette exercent les masques noir et blanc, les positions, les modes Produit et Écran, l’opacité, les groupes et un tracé éditable. Les 60 tests existants de persistance et de livrée sélectionnés ont réussi sur Windows.

Les compilations ciblées `linux-x64`, `osx-x64` et `osx-arm64` ont réussi. La recette sur des systèmes Linux et macOS natifs reste à faire.

Les lecteurs parcourent les lignes PSD et les tuiles XCF par calque. Les pixels restent à leur résolution source en blocs RGBA compressés sans perte dans le document et l’archive. L’éditeur peut afficher un aperçu réduit des grands calques. Le rendu de livrée utilise la résolution source. Les projets historiques continuent à utiliser leurs schémas V1 à V3, et les documents importés utilisent V4 pour les ressources compressées et le rapport.
