# ODL-3D-VEHICLES-002 · Modèles de véhicules

## Utiliser un modèle préparé

Dans **Ressources et aperçu 3D**, ouvrir un OBJ, un glTF ou un GLB autorisé. La commande **Télécharger un GLB autorisé** récupère un GLB autonome depuis une URL HTTPS directe et vérifie l’empreinte SHA‑256 fournie. Pour associer le modèle, comparer ses cartes UV avec le guide de la livrée, choisir le matériau cible et confirmer les droits d’usage. Le Studio ouvre ensuite la vue mixte.

Avec **Réutiliser ce modèle pour le même véhicule et le même atlas**, ODL conserve un modèle autonome dans sa bibliothèque locale. À l’ouverture d’une autre livrée du même véhicule, l’association utilise le simulateur, l’identité du véhicule, l’empreinte du guide et ses dimensions. ODL revérifie l’intégrité du modèle et de ses UV. L’association est inscrite dans l’historique et devient portable à l’enregistrement du projet. Les projets qui comportent déjà un modèle conservent leur association.

## Porsche 911 RSR-19 GTE de Le Mans Ultimate

Sur l’installation locale, la voiture est répertoriée sous `Porsche_911RSR-19_2023`. Le guide officiel provient de `Support/LiveryTemplates/Template_GTE_PorscheRSR.psd`, en 4096 × 4096. Le PSD local a pour empreinte SHA‑256 `1D7EBF414B36FE84059AE8D4A065E1D471FBE03ED3E82BC5C9C40D34E42CF214`. Le guide de livrée et la carte des matériaux donnent le repérage en 2D. La recette 3D exige en plus un maillage extérieur autorisé pour cette variante, les triangles et le matériau de carrosserie, ainsi que les UV compatibles avec ce guide ou une correspondance documentée par sommet de face.

Le parcours officiel permet de contrôler le rendu des deux TGA dans le showroom de LMU. LMU Livery Studio propose une peinture 3D dans son propre logiciel et indique que les modèles restent la propriété de leurs ayants droit. Le modèle Sketchfab **Porsche 911 RSR GTE (2020)** est un candidat tiers. Son téléchargement API demande une authentification, et son origine ainsi que son alignement avec le PSD LMU restent à vérifier.

Pour obtenir le maillage exact, demander à Studio 397 un GLB, un glTF ou un OBJ approuvé pour utilisation dans un atelier externe, avec les UV de la carrosserie et les conditions de stockage local. Un modèle indépendant est également utilisable si son auteur peut confirmer sa provenance et fournir les UV compatibles ou une correspondance vérifiable.

[Guide officiel des livrées LMU](https://guide.lemansultimate.com/hc/en-gb/articles/13211180344719-How-to-Create-Upload-and-Manage-custom-liveries-in-Le-Mans-Ultimate) · [Licence LMU](https://store.steampowered.com/eula/2399420_eula_1) · [Support Studio 397](https://guide.lemansultimate.com/hc/en-gb/requests/new) · [LMU Livery Studio](https://www.knownenemies.com/livery-studio) · [Candidat Sketchfab](https://sketchfab.com/3d-models/porsche-911-rsr-gte-2020-8ed2267ab5a745f695e4ea9bf0272712)
