# Škoda Fabia RS Rally2 — AutoMesh

La Fabia RS Rally2 de quatrième génération, homologation A-5786, devient le véhicule de travail dans Assetto Corsa Rally. La Peugeot est en pause. L’assemblage Peugeot, ses mesures et l’essai de continuité restent disponibles dans le dossier du lot 005.

## Comparaison des ressources

L’inventaire en lecture seule relève 63 GLB. Il enregistre les titres et provenances déclarés, les matériaux et les canaux UV par primitive. Le seul fichier identifié comme Fabia est `skoda_fabia_rs_wrc__www.vecarz.com.glb`. Il comporte 191 393 triangles et 12 matériaux. Le matériau extérieur `Fabia_r5_2018_external` couvre 94 261 triangles. Le GLB annonce vecarz et CC BY 4.0, et la fiche Sketchfab renvoie vers un autre maillage. La licence publiée couvre les droits que son offrant peut concéder. L’inspection locale a produit des mesures et des aperçus de diagnostic. [Fiche vecarz](https://sketchfab.com/3d-models/skoda-fabia-rs-wrc-wwwvecarzcom-faf858b3ae324e398c15db62bfe015d5) · [CC BY 4.0, § 1 et 2](https://creativecommons.org/licenses/by/4.0/legalcode.en)

| Mesure | Maillage déposé ramené à 2 470 mm d’empattement | Maillage déposé ramené à 2 563 mm d’empattement | RS Rally2, données Škoda |
|---|---:|---:|---:|
| Longueur extérieure | 4 007 mm | 4 158 mm | 4 108 mm |
| Largeur extérieure | 1 813 mm | 1 882 mm | 1 820 mm |

L’empattement brut du maillage vaut 2,222 unités glTF. Les proportions, les libellés de matériaux et les contours de l’arrière orientent vers l’ancienne R5. Le jeu UV déclaré pour la peinture est `TEXCOORD_0`, avec réflexion V et répétition. Sur le jeu brut, 28 032 triangles peints sont entièrement dans la tuile 0–1. Les canaux secondaires du matériau sont dégénérés. Après application de la transformation du matériau et de la répétition, le recouvrement par intersection sur union avec le masque du filaire Rally est de **45,03 %**. Ce test global ne localise aucune couture commune. La différence de variante écarte ce fichier comme référence surfacique pour UV Match. [Données RS Rally2](https://cdn.skoda-storyboard.com/2022/10/skoda-fabia-rs-rally2-en_79cf8bba.pdf#page=1) · [Fabia R5, génération précédente](https://www.skoda-motorsport.com/en/skoda-fabia-r5/) · [Fiche R5 evo](https://cdn.skoda-storyboard.com/2019/12/MOTORSPORT_Technical_specification.pdf#page=1)

La piste OverTake décrit un modèle Fabia RS Rally2 et requiert un compte pour accéder à l’archive. La fiche revendique une création originale et les échanges évoquent un contexte d’extraction. L’origine des surfaces reste à vérifier avant de les retenir comme référence redistribuable. Les offres commerciales et STL repérées ne fournissent pas, dans leurs aperçus, une correspondance contrôlable au Body Rally. [Fiche OverTake et échanges](https://www.overtake.gg/downloads/skoda-fabiars-rally-2-3d-mode-and-templates.82685/) · [Déclaration de l’auteur](https://www.overtake.gg/downloads/skoda-fabiars-rally-2-3d-mode-and-templates.82685/field?field=Owncontent)

## Données natives et reconstruction

La fiche exploite les **4 108 mm** de longueur, **2 563 mm** d’empattement et **1 820 mm** de largeur maximale constructeur. Elle distingue les jantes asphalte et terre, les porte-à-faux documentés de la Fabia de série et les profondeurs estimées. Les voies de la variante Rally, l’inclinaison du vitrage et l’incidence de l’aileron restent à mesurer. Les sections se placent dans le repère du profil constructeur à partir des centres de roue. Les rayons et courbures calculés caractérisent les surfaces du prototype. [Profil studio Škoda](https://www.skoda-storyboard.com/en/03_fabiars_rally2_studio-side/) · [Plan de la Fabia IV de série](https://cdn.skoda-storyboard.com/2021/04/SKODA_FABIA_Dimensions.pdf#page=1) · [FIA A-5786](https://api.fia.com/system/files/documents/voiturescomplet_septembre.2026.pdf#page=5)

Les PNG Steam Body et Windows sont en **4 096 × 4 096**, avec les empreintes des fichiers dans la fiche. Le profil de forme récupère les dimensions par le catalogue natif. La signature du guide Body lue dans ODL permet à UV Match de sélectionner le matériau Body sur un modèle compatible. L’extraction du trait a distingué les portes avant/arrière, les ailes, les bas de caisse, les boucliers et les vitrages. Certaines parties du pavillon et des ailes arrière appartiennent à une même composante du filaire. Les fenêtres d’extraction sont alors des limites de travail enregistrées avec la fiche. L’attribution de la bande UV de l’aileron demande une observation de la mire.

L’assemblage de **23 surfaces texturées et 53 549 triangles** est construit exclusivement à partir des fichiers officiels et des repères documentaires et estimés de la fiche. L’ajustement conjoint garde les indices des triangles et les UV exactement à l’identique. Un prolongement Bézier partage les positions et premiers jets aux subdivisions virtuelles des boucliers (G1), et les deux premiers jets aux subdivisions des ailes (G2). Le solveur utilise les facteurs d’échelle des sous-domaines. Les jeux estimés des portes restent des contraintes d’écart. Les raccords vitrés au pavillon sont vérifiés en position, avec les arêtes physiques conservées. Les essais présentant des retournements sont écartés au moyen d’un renforcement local de la régularisation dans le solveur conjoint.

| Contrôle sur échantillons de bord réservés | Avant | Après |
|---|---:|---:|
| Espacement P95, aile avant et porte avant gauches | 50,9 mm | 10,9 mm |
| Espacement P95, portes avant et arrière gauches | 85,3 mm | 14,0 mm |
| Espacement P95, porte arrière et aile arrière gauches | 167,8 mm | 14,8 mm |
| Espacement P95, vitre et porte avant gauches | 64,8 mm | 66,2 mm |
| Recouvrement du profil annoté, projection calée sur les roues | 75,4 % | 81,4 % |

Les échantillons de bords réservés proviennent des correspondances estimées du prototype, et la photo de profil a guidé le choix des sections. Le contrôle visuel indépendant sur la vue de lancement de Rally fait ressortir une implantation de l’aileron plus serrée et des bords arrière plus continus que sur le prototype. La vitre latérale avant, les montants, le raccord arrière et les ouvertures de capot demandent les images calibrées. [Vue officielle de la Fabia dans Rally](https://assettocorsa.gg/assetto-corsa-rally-ea-0-3-out-now/) · [Détails avant Škoda](https://cdn.skoda-storyboard.com/2022/06/FABIA_RS_Rally2_Exterior_I.pdf) · [Détails arrière Škoda](https://cdn.skoda-storyboard.com/2022/06/FABIA_RS_Rally2_Exterior_II.pdf)

## Recette

La mire `ODL-Mire-Body-Fabia.zip` contient un Body DDS BC3 et une icône. Les **256 codes** restent lisibles à la réouverture du DDS. Sur le Bureau 2, extraire le dossier `ODL-Mire-Body-Fabia` dans `Documents\My Games\acr\Liveries\SkodaFabiaRSRally2`, puis sélectionner **Škoda Fabia RS Rally2 → My Liveries → ODL-Mire-Body-Fabia**. Commencer par un PNG original en trois-quarts avant haut. Les trois-quarts arrière et les profils doivent ensuite partager des coins de mire pour la triangulation. Le solveur accepte les points XYZ triangulés issus de la mire du même Body et réserve certains identifiants au contrôle.

Le dossier `artifacts/simulateurs-uv-3d-005/fabia-rally2/` contient le GLB indépendant, les mesures, l’inventaire et la mire. La comparaison de la livrée sur le véhicule installé et la validation visuelle du propriétaire restent à réaliser.
