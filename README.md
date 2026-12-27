# OpenDarkLivery

OpenDarkLivery est un éditeur de livrées de course sous .NET 10 et Avalonia. La
[candidate produit](Preparation/ODG-Reprise/OpenDarkLivery.Candidate.csproj) utilise
le canvas et les outils vectoriels issus d’OpenDarkGrave.

**V1 — Création et installation des livrées 2D : PRIORITÉ ABSOLUE.**

**Studio 3D et AutoMesh suspendus.**

- Studio UV raster et vectoriel avec calques, profils UV et protections.
- Ouverture de projets `.odl` V1 à V6. La version d’écriture dépend des données enregistrées. V6 conserve notamment les groupes de calques et les choix de participation à l’export indépendants de la visibilité de travail.
- Accueil à trois grandes cartes. Dans l’atelier, **Mes calques** et **Calques du véhicule** partagent le panneau **Calques**, au-dessus de **Propriétés**. [Charte UX](Docs/CHARTE-UX.md)
- [Import multicouche PSD et XCF](Docs/ODL-PSD-XCF-IMPORT-007.md) comme document libre ou template UV.
- Préflight, export et transfert local pour LMU, AMS2, Assetto Corsa EVO,
  Assetto Corsa Rally, Assetto Corsa (2014) et Project Motor Racing selon le profil et le véhicule.
  [Registre des fonctionnalités](Docs/REGISTRE-FONCTIONNEL.md)

iRacing, RaceRoom et RENNSPORT sont suspendus. LibreCorsa est retiré de la sélection. [Conditions de reprise](Docs/FEUILLE-DE-ROUTE.md)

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

[Historique](CHANGELOG.md) · [Feuille de route](Docs/FEUILLE-DE-ROUTE.md) ·
[Architecture et prise en charge des jeux](Docs/ODL-ARCHITECTURE.md) ·
[Contrat ODL V2](Preparation/ODG-Reprise/ODL-V2-CONTRAT.md) ·
[Licences et notices](Docs/THIRD_PARTY_NOTICES.md)

OpenDarkLivery est distribué sous GPL-3.0-or-later. [Licence](LICENSE)
