# OpenDarkLivery

OpenDarkLivery permet de créer des livrées personnalisées pour les simulateurs
automobiles. Vous pouvez travailler à partir d’un gabarit UV, organiser votre
décoration en calques et exporter la texture pour le véhicule choisi.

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
