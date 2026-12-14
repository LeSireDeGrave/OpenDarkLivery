# Project Motor Racing — assistant de livrées PC

**13 décembre 2026.** La clôture du lot 001B porte à six le nombre de simulateurs qualifiés.

## Clôture 001B

Le propriétaire déclare les deux parcours validés sur Porsche 911 GT3 Cup (992), avec Glasurit #54 et ODL 992 - Repères. Les contrôles techniques ont vérifié les deux ZIP et les repères dans le DDS. Le verrouillage Ford et Holden est rapporté par le propriétaire à partir de ses captures. Aucune capture de la Porsche directement examinée ici ne permet de détailler le placement des motifs. La BMW M4 GT3 EVO dispose également de son guide officiel. Les relevés du lot 001 ci-dessous sont historiques.

## Installation et catalogue

Sur PC-GAMING, Steam a terminé la réinstallation le 13 décembre à 20 h 59. Le manifeste 299970 indique le **build 27246056**, dépôt 299971, manifeste de contenu 361010226163967394. Les deux exécutables sont présents. La version **2.3.0.0 b34144** correspond à la session historique du 28 septembre.

Le dépôt contient 72 dossiers de véhicules avec définitions de livrées sous `data/vehicles`. Il contient aussi `dlcS.gar`. Le manifeste Steam ne détaille pas les droits de DLC du compte. Les Ford et Holden de création appartiennent au pack gratuit [Aussie Rivals](https://press.giants-software.com/2725). Leur sélection dans le garage reste à vérifier.

<details><summary>72 véhicules recensés sur le disque par constructeur</summary>

- Acura ARX-06 2023
- Alpine A110 GT4 2020, Alpine A424 2024
- Aston Martin DBR9 2005, Aston Martin Valkyrie LMH 2025, Aston Martin Vantage AMR GT4, Aston Martin Vantage GT3, Aston Martin Vantage GT3 Evo
- Audi 90 IMSA GTO 1989, Audi R8 LMP900 2002, Audi R8 LMS GT3 EVO, Audi R8 LMS GT4 EVO
- BMW 3 0 CSL 1974, BMW M3 E46 GTR, BMW M4 GT3, BMW M4 GT4, BMW M Hybrid V8, BMW V12 LMR
- Cadillac Northstar LMP900, Cadillac V SeriesR
- Chevrolet Camaro Z28 GTO 1989, Chevrolet Camaro ZL-1 GT4 2017, Chevrolet Corvette C5R, Chevrolet Corvette C6R, Chevrolet Corvette Z06 GT3 2024
- Chrysler Viper GTS-R
- Dodge Viper CC
- Ford Mustang GT3 2023, Ford Mustang GT4 2024
- Gillet Vertigo 2004
- Honda NSX GT3
- Jaguar XJR-9
- Lamborghini Huracan GT3 Evo 2022, Lamborghini Murcielago R-GT 2004, Lamborghini SC63 LMDh 2024, Lamborghini Temerario 2026
- Lister storm gt
- Lola T70 MK3B 1970
- Lotus Elise GT1 1997
- Marcos Mantara LM600 GT2 2004
- Maserati MC12 GT1
- Mazda 787B 1991, Mazda MX-5 Cup 2017, Mazda RX-7 GTO 1989
- Mercedes AMG GT3 Evo 2020, Mercedes AMG GT4, Mercedes CLK-LM 1998
- Mercury Cougar XR-7 GTO 1989
- Morgan Aero 8 GTN
- Mosler MT900R 2004
- Nissan 300ZX IMSA GTO 1989, Nissan R390 GT1, Nissan R89C, Nissan Z GT4 2023
- Panoz Esperante GTR1, Panoz LMP1 Roadster S 99
- Peugeot 9X8 2024
- Porsche 911 GT1 98, Porsche 911 GT3-RSR 2004, Porsche 911 GT3 Cup 2022, Porsche 917K 1970, Porsche 962C 88, Porsche 963, Porsche 992 GT3R, Porsche Carrera Cup 1990, Porsche Cayman GT4 Clubsport 2022
- Saleen S7R
- Sauber C9 1989
- Toyota GR010, Toyota GT-One TS020, Toyota Supra GT4
- TVR Tuscan T400R 2002

</details>

Les deux ZIP de contrôle ont été copiés dans le profil réel avec vérification SHA-256. Sur la Ford, les deux peintures à observer sont « ODL Ford » et « Livery Template ».

Le catalogue de création couvre la **Ford Falcon FG V8 Supercar 2013** et la **Holden Commodore VF V8 Supercar 2013**. Les deux identifiants sont lus dans le modèle Straight4 AusV8 2.1.0.0. Les deux PSD proviennent du pack UV officiel **2.4**. Pour chaque voiture, le guide de 4096 × 6144 a été ramené à la grille du DDS de carrosserie de 4096 × 4096. Le catalogue des ressources de l’éditeur comprend aussi des packs World Endurance, V8 Power Pack, GT Icons, JP1, JP2, Group 5 et GTE. Leur présence au catalogue de l’éditeur n’atteste aucune installation de DLC sur le poste. [Gabarits GDN](https://gdn.giants-software.com/downloads.php) · [Modèle AusV8](https://projectmotorracing.com/mod.php?mod_id=355193) · [Catalogue Straight4](https://projectmotorracing.com/mods.php?org_id=281866)

## Parcours utilisables

1. **Choisir.** Depuis un projet ODL, sélectionner PMR, la voiture, son guide puis « Installer ma livrée ». Depuis « J’ai une livrée », ouvrir ou déposer un ZIP natif compatible. ODL vérifie le descripteur PMR de type Livery et ses références. Les paquets de circuits, de voitures complètes et de scripts sortent de ce parcours.
2. **Installer.** Confirmer le ZIP et la destination. Le mode manuel permet de sélectionner un profil utilisateur PMR ou un dossier d’export. Le transfert local utilise `Documents/My Games/ProjectMotorRacing/mods`. La mise à jour conserve une sauvegarde et vérifie que les fichiers correspondent encore à ceux présentés avant confirmation. « Restaurer la version sélectionnée » rétablit le ZIP antérieur ou son absence initiale.
3. **Visualiser.** L’assistant présente la miniature du paquet. Pour une création, il génère une vignette à partir de la peinture 2D. Dans le simulateur, activer le mod local, choisir la voiture et sélectionner la livrée. Une publication sur ModHub constitue une démarche distincte, avec examen par les développeurs. [Présentation du portail GIANTS](https://press.giants-software.com/category/pmr)

## Structure vérifiée dans le paquet Straight4

| Ressource | Usage dans ODL |
| --- | --- |
| `modDesc.xml` à la racine | Vérification de `titleId="pmr1"`, du type `Livery`, des entrées `liveries/xml` et de l’icône. À la création, ODL inscrit le titre et la mention « Mod for Project Motor Racing ». |
| XML par peinture dans `data/liveries/` | Association par `VehicleId`. Chaque projet reçoit un identifiant de livrée stable pour ses mises à jour. Le projet conserve les paramètres de bandeau, de roue et de matériaux du modèle. |
| DDS de carrosserie et matériaux | L’albédo AusV8 utilise BC7, 4096 × 4096, avec 13 niveaux de mipmap. La carte ARM native et les textures accessoires sont conservées. |
| Miniatures | La vignette véhicule utilise un DDS BC7 de 2048 × 1024 et l’icône du mod un DDS BC1 de 512 × 512. Les deux sont générées pour un projet ODL. Un ZIP reçu compatible est copié à l’identique. |

## Ressources locales et droits

Les gabarits et le ZIP modèle restent dans `workshop-resources/PMR` sous la racine de développement sur E:. Le sous-dossier `UV-2.4` contient les PSD et leurs guides PNG. La conversion automatique utilise l’exécutable Windows texconv de Microsoft (mai 2026, empreinte SHA-256 contrôlée), accompagné de sa licence MIT. GIANTS Editor n’intervient pas dans ces deux parcours. [DirectXTex](https://github.com/microsoft/DirectXTex/releases/tag/may2026)

Les conditions GIANTS, § 6–7, encadrent la création de mods pour le jeu, la diffusion gratuite et non commerciale, l’identification du mod et les droits des tiers. Straight4 fournit explicitement le pack AusV8 pour créer des livrées. ODL reste sous GPL-3.0-or-later. Les ressources GIANTS sont conservées localement, hors dépôt et distribution ODL. [Conditions de Project Motor Racing](https://projectmotorracing.com/termsAndConditions.php)

## Vérification

Le banc utilise les services de la Release canonique sur E:, un identifiant de projet et une image de contrôle pour produire une carrosserie, ainsi qu’une copie du ZIP officiel pour la réception. Il relit le XML et les DDS générés, décode les miniatures et compare les octets après installation, mise à jour et restauration. La qualification en jeu des deux parcours nécessite une installation jouable de PMR avec la voiture concernée.
