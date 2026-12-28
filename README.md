# OpenDarkLivery

[English](README.en.md)

OpenDarkLivery permet de créer des livrées personnalisées pour les simulateurs
automobiles. Vous pouvez travailler à partir d’un gabarit UV, organiser votre
décoration en calques et exporter la texture pour le véhicule choisi.

[![Mercedes-AMG GT3 Evo · Paul Bracq Tribute · PX68](Docs/Gallery/front.png)](Docs/Gallery/front.png)

## Trois thèmes, un même atelier créatif

Du gabarit 2D à la carrosserie, suivez la livrée **Paul Bracq Tribute** de la Mercedes-AMG GT3 Evo. Cliquez sur une capture pour l’ouvrir en pleine résolution.

### Atelier de création 2D

| Sport — Racing | Clair — Rallye | Système |
| :---: | :---: | :---: |
| [![Atelier de création 2D · Sport — Racing](Docs/Gallery/sport-uv.png)](Docs/Gallery/sport-uv.png) | [![Atelier de création 2D · Clair — Rallye](Docs/Gallery/light-uv.png)](Docs/Gallery/light-uv.png) | [![Atelier de création 2D · Système](Docs/Gallery/system-uv.png)](Docs/Gallery/system-uv.png) |

### Studio 3D et gabarit 2D

| Sport — Racing | Clair — Rallye | Système |
| :---: | :---: | :---: |
| [![Studio 3D et gabarit 2D · Sport — Racing](Docs/Gallery/sport-studio.png)](Docs/Gallery/sport-studio.png) | [![Studio 3D et gabarit 2D · Clair — Rallye](Docs/Gallery/light-studio.png)](Docs/Gallery/light-studio.png) | [![Studio 3D et gabarit 2D · Système](Docs/Gallery/system-studio.png)](Docs/Gallery/system-studio.png) |

### Accueil

| Sport — Racing | Clair — Rallye | Système |
| :---: | :---: | :---: |
| [![Accueil · Sport — Racing](Docs/Gallery/sport-home.png)](Docs/Gallery/sport-home.png) | [![Accueil · Clair — Rallye](Docs/Gallery/light-home.png)](Docs/Gallery/light-home.png) | [![Accueil · Système](Docs/Gallery/system-home.png)](Docs/Gallery/system-home.png) |

### Gestionnaire de véhicules

| Sport — Racing | Clair — Rallye | Système |
| :---: | :---: | :---: |
| [![Gestionnaire de véhicules · Sport — Racing](Docs/Gallery/sport-cars.png)](Docs/Gallery/sport-cars.png) | [![Gestionnaire de véhicules · Clair — Rallye](Docs/Gallery/light-cars.png)](Docs/Gallery/light-cars.png) | [![Gestionnaire de véhicules · Système](Docs/Gallery/system-cars.png)](Docs/Gallery/system-cars.png) |

### À propos et CM-ACR

| Sport — Racing | Clair — Rallye | Système |
| :---: | :---: | :---: |
| [![À propos et CM-ACR · Sport — Racing](Docs/Gallery/sport-about.png)](Docs/Gallery/sport-about.png) | [![À propos et CM-ACR · Clair — Rallye](Docs/Gallery/light-about.png)](Docs/Gallery/light-about.png) | [![À propos et CM-ACR · Système](Docs/Gallery/system-about.png)](Docs/Gallery/system-about.png) |

### Détails de l’atelier

| Motifs | Perspective |
| :---: | :---: |
| [![Motifs](Docs/Gallery/patterns.png)](Docs/Gallery/patterns.png) | [![Perspective](Docs/Gallery/perspective.png)](Docs/Gallery/perspective.png) |

| Gestion avancée des calques | Centre d’aide et glossaire |
| :---: | :---: |
| [![Gestion avancée des calques](Docs/Gallery/layers.png)](Docs/Gallery/layers.png) | [![Centre d’aide et glossaire](Docs/Gallery/help.png)](Docs/Gallery/help.png) |

[![Mercedes-AMG GT3 Evo · PX68 · Vue arrière](Docs/Gallery/rear.png)](Docs/Gallery/rear.png)

## Fonctionnalités

- Dessin vectoriel et peinture sur image avec guides UV et zones protégées.
- Organisation des calques en groupes et choix des éléments à exporter indépendamment de leur visibilité dans l’éditeur.
- Import de fichiers PSD et XCF avec leurs calques, comme documents libres ou gabarits UV.
- Enregistrement et réouverture des projets au format `.odl`.
- Vérification avant export, installation locale et restauration d’une livrée sauvegardée.

## Simulateurs pris en charge

Les options d’export et d’installation dépendent du simulateur, du profil
et du véhicule sélectionnés.

- Le Mans Ultimate
- Automobilista 2
- Assetto Corsa EVO
- Assetto Corsa Rally
- Assetto Corsa (2014)
- Project Motor Racing

## Créer et installer une livrée 2D

Choisissez le jeu, la catégorie et la variante du véhicule, puis associez
son gabarit. Pour importer une texture complète, choisissez l’ajustement au
cadre UV. ODL conserve les proportions et signale les textures connues qui
utilisent un autre atlas. Une texture seule reste exportable lorsque le profil
ne dispose pas des ressources nécessaires à l’installation.

Dans **Installer la livrée** pour Automobilista 2, suivez le guide ou choisissez
**Je le fais manuellement**. Avec `-showLiveryIDs`, ouvrez les livrées de la
voiture dans le jeu. Importez ou collez une capture dans ODL. Comparez les
identifiants agrandis aux champs des cartes, corrigez les erreurs et vérifiez
individuellement les lectures incertaines. Confirmez le lot avant de choisir
une vignette. Les miniatures restent dans le profil local, associées à la
variante et au build. Les références du serveur restent indicatives.

La sélection seule ne modifie aucun fichier du jeu. Avant le remplacement,
vérifiez la destination proposée et confirmez l’installation. **Restaurer une
version** propose les sauvegardes compatibles avec les fichiers en place.

## Licence

OpenDarkLivery est distribué sous [licence GPL-3.0-or-later](LICENSE).
Consultez les [licences et notices des composants tiers](Docs/THIRD_PARTY_NOTICES.md).
