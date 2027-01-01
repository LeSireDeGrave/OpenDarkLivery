# OpenDarkLivery · Studio 3D 007C

Candidate Windows isolée du 16 décembre 2026, proposée pour revue. Aucune promotion. Le schéma expérimental reste à valider.

Ouvrir [la galerie](Galerie.html) ou lancer [la candidate](Lancer-007C.cmd) depuis E:/OpenDarkLivery/Development/qualification/Integration007C. Dans Véhicules, sélectionner Assetto Corsa puis rechercher Zhonghua ou Formula K. Les deux fiches du catalogue natif portent la mention Édition 3D. Pour ouvrir les démonstrations, utiliser Fichier puis Ouvrir. Déplier le calque masqué « Sources et masques UV » pour éditer le groupe VECTA. Le clone dépend de la source. Pour changer le masque, sélectionner une projection, puis une forme UV indépendante et utiliser le menu Projection.

| Projet | Texture exportée | ODL | Assetto Corsa avec CSP |
|---|---|---|---|
| [Zhonghua 27](Z27/zhonghua.odl) | [BODY_D.dds](Z27/BODY_D.dds) | [Partagé](Z27/partage.png) · [Showroom](Z27/studio.png) | [Droite](Z27/ODL_007C_Z27_BLANC-droite.jpg) · [Gauche](Z27/ODL_007C_Z27_BLANC-flanc.jpg) · [Trois-quarts](Z27/ODL_007C_Z27_BLANC-dos.jpg) |
| [Formula K 84](Formula/formula.odl) | [SkinBase.dds](Formula/SkinBase.dds) | [Partagé](Formula/partage.png) · [Showroom](Formula/studio.png) | [Dessus](Formula/ODL_007C_FA84-dessus.jpg) · [Trois-quarts](Formula/ODL_007C_FA84-dos.jpg) |

## Cinq verdicts indépendants

| Axe | Conclusion et limites |
|---|---|
| Technique | 577 tests natifs réussis. Relecture, masques, annulation et restauration des caches vérifiés sur les démonstrations. Le délai de restitution exacte et l’ergonomie à forte échelle restent à améliorer. |
| Géométrie | Correspondance démontrée sur deux couples maillage–atlas de B. Aller-retour de deux points sur les mêmes faces avec écarts numériques inférieurs à 10⁻¹⁵ en coordonnées du modèle. La carrosserie est limitée aux surfaces qualifiées. Les panneaux topologiques peuvent réunir plusieurs pièces visuelles. |
| Matériaux | Turquoise rétabli. Alpha et pixels protégés conservés. Les reflets et l’exposition du showroom diffèrent encore des vues ODL, en particulier le corail et le marine de la monoplace. |
| Direction artistique | [Choix du propriétaire](CHOIX.md) appliqués. La Zhonghua B associe les trois bandes or à un arrière marine et un toit ivoire. La Formula A suit l’axe du nez aux pontons. Les chiffres se lisent de profil ou de dessus. Le petit mot VECTA et les filets fins perdent en lisibilité à distance. Le V côté droit de la Zhonghua reste proche de la poignée. |
| Simulateur | Cinq captures des livrées et trois de la mire dans acs.exe, via le showroom CSP studio_white. Les placements correspondent visuellement aux vues ODL. La bande de caisse est interrompue localement sur la protection du bouclier. Aucun verdict de roulage, de météo ou de raccord exhaustif à toutes les distances. |

## Investigation couleur

La [source](mire/source.png) contient sept aplats opaques. Le [composite](mire/composite.png) contient 3 846 pixels turquoise exacts. La relecture GPU de 4 194 304 octets ne trouve aucune différence. Le DDS décodé conserve la médiane 0, 205, 166 sur ces texels et reprend l’alpha technique d’origine, médiane 0 à cet endroit. La valeur de peinture et l’alpha technique ont des fonctions différentes.

Dans la vue héritée de B, EXT_BODY conservait une teinte rouge du GLB, facteur linéaire voisin de (0,46778, 0,007, 0,00802, 1), multipliée par 0,6 avec spéculaire #720C16. Ce produit écrasait le vert et le bleu de la texture. La vue C neutralise teinte et spéculaire quand une texture de travail est fournie sur la Zhonghua. Aucun éclaircissement de la diffuse n’est appliqué à l’export.

Côté simulateur, le matériau ksPerPixelMultiMap utilise txDetail. Le préréglage AUTOMATIONRED fournit une carte metal_detail.dds rouge (91, 10, 11). Dans les nouveaux dossiers suffixés BLANC, la carte native de Zhonghua_White (255, 250, 242) remplace cette carte de détail. Les deux essais emploient le même BODY_D.dds de mire, SHA-256 eb9e2a1dd365021c27884d899f0bc2e84ff3ebbd0d60fdeb2e5d0046ecd928ed. Les cartes de détail ont aussi des distributions alpha différentes. La diffuse seule ne suffit donc pas à garantir l’apparence sur un autre préréglage.

Médianes RVB de fenêtres de 11 × 11 pixels dans les captures, sans prétention de mesure colorimétrique absolue. [Mesures complètes](verification.json).

| Aplat | Source | ODL B simulé dans C | ODL C | CSP rouge | CSP blanc |
|---|---|---|---|---|---|
| Blanc | 255/255/255 | 69/20/21 | 139/141/142 | 79/38/39 | 128/125/120 |
| Noir | 0/0/0 | 19/20/21 | 19/20/21 | 34/33/31 | 36/33/32 |
| Rouge | 255/0/0 | 69/20/21 | 129/20/22 | 78/32/32 | 127/32/31 |
| Vert | 0/255/0 | 19/20/21 | 19/139/21 | 35/38/33 | 34/125/32 |
| Bleu | 0/0/255 | 19/20/21 | 19/20/136 | 34/32/38 | 34/33/120 |
| Turquoise | 0/205/166 | 19/20/21 | 19/87/73 | 37/38/38 | 33/114/99 |
| Jaune | 255/255/0 | 69/20/21 | 140/141/21 | 80/39/32 | 129/126/33 |

## Production et contrôles

Le socle est l’installation 007B. La fenêtre Avalonia, le catalogue, les commandes, les objets, le rendu des sources et l’historique sont ceux d’ODL. StudioRenderer isole WebView2. Le pont local utilise le rendu Three.js de B, les moteurs OpenMP et OpenCL et les profils de B. La logique de restriction des texels est ajoutée après projection. Aucun processus Electron. Les fichiers d’intégration sont sous C:/Dev/OpenDarkLivery/Integration/Studio007C. Les inclusions dans les sources communes sont conditionnelles à la candidate.

Les fonds de démonstration sont calculés dans le repère du véhicule et intégrés comme images au document. Les cartouches utilisent un SVG original avec tracés cubiques, des numéros et textes ODL, un dégradé et une superposition de formes. Le clone lié utilise une symétrie avec conservation du sens du texte. Chaque côté possède une visée propre. La symétrie du contenu ne couple pas automatiquement les deux poses 3D. Les projets sont construits par le banc intégré à l’application. Les manipulations de contrôle utilisent ensuite le pointeur Windows piloté, sans opérateur humain.

[Schéma et migration](SCHEMA.md) · [Contrôle croisé](controle.json) · [Ancien lecteur](lecture.log) · [Mesures Avalonia](banc2/mesures.json).

- Nouveaux processus, profils vierges, fichiers copiés et renommés dans transfert. Les deux DDS réexportés sont identiques octet pour octet. La suppression d’une entrée RGBA dérivée dans chaque copie donne le même résultat après reconstruction, avec les mêmes identifiants. Voir [Cache27](Cache27/mesures.json) et [Cache84](Cache84/mesures.json).
- La complémentarité des masques est vérifiée sur l’alpha. Dans le premier panneau de la Zhonghua, 14 873 pixels sont retirés et aucun ne reste. Sur la Formula, 22 767 sont retirés, 21 828 restent hors de l’inclusion. Aucun chevauchement au-dessus de 127. La deuxième projection garde son empreinte. Annuler restaure le masque. Duplication, suppression, dissociation, suppression en cascade avec clone et réouverture de la sauvegarde intermédiaire sont exercées.
- [568 tests](tests/definitif.trx) et [9 compléments](tests/controle-20261216-205503-complements.trx) sans échec ni test ignoré. Un avertissement de compilation CS9113 dans Studio3dExtensionTests. Relecture et réécriture mémoire des témoins Oreca V6, Corvette schéma 3 et Peugeot V6. La [306 Maxi](banc2/peugeot-306.png) reste en 2D. Après fermeture de son onglet, la fenêtre d’origine est visible avec le même handle. Cela vérifie l’état final et ne mesure pas un éventuel scintillement transitoire.
- Les deux moniteurs réels sont à 96 DPI. [Neuf mesures](DPI/mesures.json) à 1920 × 1080, 2560 × 1440 et 3440 × 1440 avec notifications WM_DPICHANGED locales à 96, 120 et 144 DPI. Avalonia rapporte 1, 1,25 et 1,5. Les deux vues conservent une largeur positive. À 1920 × 1080 et 150 %, la barre revient sur plusieurs lignes, la vue et l’atlas sont étroits. Utiliser Cadrer UV après redimensionnement. Le changement de moniteur physique à DPI hétérogènes reste à tester.

## DDS et Assetto Corsa

| Véhicule | Format hérité | Niveaux stockés | Texels protégés | Texels modifiés | Écarts protégés ou alpha |
|---|---|---|---|---|---|
| Zhonghua | BGRA 1024² | 1 | 612 240 | 436 336 | 0 |
| Formula K | BC3 2048² | 7, jusqu’à 32² | 1 568 799 | 2 608 939 | 0 |

Contrôle du décodage au niveau principal, en-têtes et tailles de tous les niveaux. Pour BC3, comparaison des blocs alpha de tous les niveaux. Le contrôle ne mesure pas les couleurs de chaque mip à chaque distance.

Les seuls dossiers d’essai ajoutés à la Zhonghua sont ODL_007C_MIRE, ODL_007C_MIRE_BLANC et ODL_007C_Z27_BLANC. La Formula K du SDK a été copiée sous content/cars/odl_007c_formula_k, livrée ODL_007C_FA84. Les inventaires hors dossier cible sont contrôlés, race.ini est restauré. Les fichiers JSON voisins des captures consignent les empreintes, le code de sortie et la restauration. Le mode de capture utilise le [module de prévisualisation CSP](https://raw.githubusercontent.com/ac-custom-shaders-patch/acc-lua-internal/main/lua-module/src/showroom_previews.lua) et les paramètres documentés par [AcTools](https://raw.githubusercontent.com/gro-ove/actools/master/AcTools.Render/Kn5SpecificForwardDark/DarkPreviewsAcUpdater.cs).

## Performances et suite

Sur RTX 5070, le banc de rotation de 36 images relève 167,4 images/s sur la Zhonghua et 106,8 sur la Formula. Les quatre projections des livrées sont identiques entre CPU et OpenCL. Les deux calculs CPU de la Zhonghua prennent 580,5 et 426,3 ms contre 476,5 et 480,1 ms en OpenCL. Sur la Formula, 698,5 et 670,3 ms contre 592,3 et 631,9 ms. Ces mesures incluent les restrictions de projection.

Les six gestes de redimensionnement, de rotation et de déplacement du [banc Windows](banc2/progression.txt) sont reçus avec isTrusted. Deux ciblages ont requis un recentrage. Sur les livrées rouvertes, le navigateur compte [74 rappels d’animation en 466 ms](Vermillon/mesures.json) et [73 en 461 ms](Final84/mesures.json) pendant le redimensionnement. Ce sont des rappels de rafraîchissement, sans garantie de présentation physique de chaque image. Entre le relâchement et la texture exacte, les mesures sont respectivement **1 704,7 ms** et **2 362,1 ms**. Le banc compare les deux moteurs, ce qui alourdit le parcours. La prévisualisation est interactive, la mise à jour exacte de l’atlas reste différée.

Priorités avant promotion – réduire ce délai avec une invalidation plus fine, contrôler les masques pendant l’aperçu transitoire, fiabiliser le premier ciblage, adapter la disposition à 150 %, étendre les tests aux groupes imbriqués et aux copies entre documents, puis faire valider le schéma et les raccords en situation de course. Les dossiers d’essais intermédiaires conservent les échecs de mise au point. Le contrôle croisé référence les exécutions retenues.

GLOBAL-AI-TIME-001 conserve l’intervention incomplète dans les exports v1 JSON et CSV. Aucune durée d’intervention ni coût extrapolé. Les temps ci-dessus sont des mesures applicatives.
