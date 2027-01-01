# ODL-LIBRECORSA-002 — Projection et atlas natifs

## Utilisation

Le [parcours V1](ODL-V1-2D-JEUX-001.md) rend le GLB facultatif pour la création 2D du LC-LMDH. Le GLB reste nécessaire pour l'aperçu et la peinture sur le modèle. La recette ci-dessous décrit le lot 002.

Dans **Créer pour une voiture**, ouvrez **LibreCorsa · importer un gabarit officiel**. ODL reconnaît les PNG officiels LC-LMDH, LC25 et LC26 à la révision `0497b3c38d94a569b322bd4ec681db4a42922cac`. Pour le LC-LMDH, choisissez le GLB officiel. Le décodeur meshoptimizer est incorporé à ODL. La copie décompressée employée pour la recette 001 reste lisible. Le projet V6 contient le modèle, le guide verrouillé et les calques éditables. Un projet utilisant déjà le guide officiel peut conserver ses calques via **Appliquer à une voiture**.

L’atelier mixte du LC-LMDH échantillonne les cinq vues de l’atlas 2048 × 2048 à chaque rendu de la livrée. La projection utilise les positions du modèle et les normales interpolées. Les réglages du nez et de l’aileron font partie du profil. Les trois matériaux `paint_primary`, `paint_accent` et `paint_secondary` reçoivent la livrée. Les outils 3D ciblent la vue dominante des triangles visibles. Les pixels partagés détectés sont protégés en peinture directe et restent éditables sur le gabarit 2D. Le rendu de cette projection emploie le moteur logiciel d’ODL.

La commande de préflight vérifie le véhicule, la disposition, les dimensions, le guide technique et les crédits. **Exporter un ZIP** écrit `mod.json`, `skins/livree/atlas.png` et `ATTRIBUTION.txt`. LC25 et LC26 acceptent les gabarits par vues et dépliés. Leur parcours qualifié dans ce lot couvre l’atelier 2D et le paquet. Le profil reste expérimental jusqu’à la vérification dans le garage LibreCorsa Desktop. [Documentation des gabarits et du paquet](https://github.com/librecorsa/librecorsa/blob/0497b3c38d94a569b322bd4ec681db4a42922cac/docs/LIVERIES.md)

## Atlas indépendant

Dans **Importer un modèle 3D**, choisissez **Générer un atlas UV indépendant**. Sélectionnez les matériaux à peindre et une taille d’atlas carrée. Les raccourcis 1024, 2048, 4096 et 8192 restent modifiables. Le dépliage vérifie la capacité des tampons et la mémoire disponible. ODL sélectionne le nouveau canal dans l’écran de liaison après le calcul.

xatlas travaille sur une copie de calcul soudée à une tolérance relative à l’étendue du modèle. La segmentation respecte les objets, les matériaux et les composants nommés. Les normales et la topologie servent à la construction des îlots. Les libellés de régions inférées sont des repères géométriques. Le rangement applique une densité commune et une marge de trois texels dans l’espace de rangement xatlas. Une vérification géométrique fait redéplier les faces en conflit puis écarte les chevauchements résiduels du canal éditable. Les faces d’origine restent dans le GLB. Aux coutures, les attributs glTF existants sont recopiés octet pour octet. Le nouveau canal reste indépendant des gabarits des simulateurs.

## Recette Windows x64

Sur la Porsche, la livrée a été ouverte avec le modèle incorporé, modifiée au pinceau raster et avec un numéro vectoriel directement sur la voiture, exportée puis rouverte depuis le fichier V6 enregistré. La bande longitudinale est observée sur 13 composants peints et la bande transversale sur 10, à partir de centres de triangles échantillonnés sur des composants d’au moins 0,02 m². Le maximum d’écart sur 99 échantillons de la projection est 0,00023 pixel d’atlas face à la fonction de référence. Le validateur officiel accepte les cinq paquets exportés.

| Atlas indépendant à 2048 px | Périmètre | Îlots | Aire source couverte | Occupation de l’atlas | Anisotropie P95 |
|---|---|---:|---:|---:|---:|
| Porsche 963 | Trois matériaux de peinture LibreCorsa | 1 084 | 97,74 % | 53,99 % | 1,046 |
| Ferrari 458 | Matériau `Body_Color` | 350 | 50,00 % | 45,79 % | 1,022 |
| Tesla Model 3 Highland | Quatre matériaux de capot et portes | 1 037 | 100,00 % | 40,79 % | 1,062 |

L’aire source additionne les surfaces de tous les triangles de la sélection. Sur la Ferrari, les 40 289 triangles hors atlas sont coïncidents dans le maillage source et comptent dans ce dénominateur. Les trois contrôles géométriques ne détectent aucun chevauchement ni inversion UV sur les faces dépliées. Sur la Porsche, le contrôle passe aussi à 1024, 1536, 4096 et 8192 px. Le rangement exclut la transposition des axes, qui inversait le sens des décorations dans certains îlots.

Les ZIP, projets, captures et JSON de mesure sont dans `artifacts/librecorsa-002`. Les vérifications de rendu dans le garage et d’installation LibreCorsa Desktop restent en attente.

## Attribution et distribution

Le lot conserve la GPL-3.0-or-later d’ODL. Les notices MIT de xatlas et meshoptimizer, la GCC Runtime Library Exception et les notices MinGW-w64 accompagnent le module Windows x64. Le validateur LibreCorsa d’origine tourne dans la recette locale sous AGPL-3.0-or-later. Le code de projection ODL utilise les paramètres du format et les compare numériquement à la référence. [Notices du produit](THIRD_PARTY_NOTICES.md) · [Inventaire des dépendances](ODL-DEPENDENCIES.json) · [Politique ODL](POLITIQUE-LICENCES.md)

La géométrie LC-LMDH est basée sur la Porsche 963 LMDh Hypercar de kilianhoffmann13, adaptée par LibreCorsa. Les concepts LC25 et LC26 sont respectivement de shunqi et Qvist Designs. Les crédits des ressources sont distincts de ceux de la livrée. Les preuves automobiles et les sources de recette sont conservées dans le dossier local ignoré `artifacts/librecorsa-002`. [Crédits LibreCorsa](https://github.com/librecorsa/librecorsa/blob/0497b3c38d94a569b322bd4ec681db4a42922cac/CREDITS.md) · [Provenance du lot 001](ODL-LIBRECORSA-001.md)
