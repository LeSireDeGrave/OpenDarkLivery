# OpenDarkLivery

**Candidate locale 1.0.0-rc.2.local010** · [Importer des véhicules, afficher les UV et associer plusieurs simulateurs](Docs/ODL-V1-VEHICLE-IMPORT-001.md). Cette version de recette Windows ne constitue pas une Release publique.

OpenDarkLivery est un éditeur de livrées de course sous .NET 10 et Avalonia. La
[candidate produit](Preparation/ODG-Reprise/OpenDarkLivery.Candidate.csproj) utilise
le canvas et les outils vectoriels issus d’OpenDarkGrave.

La candidate local010 reprend le checkpoint local009. La dernière Release
publique reste rc.1. La V1 définitive reste à qualifier.

- Atelier 2D et Studio 3D dans une fenêtre principale, disposition mémorisée et mesure du délai de chargement.
- Bibliothèques UV et modèles personnels GLB/glTF. Un modèle importé peut servir aux essais avant association à un véhicule et à un atlas. Sa présence dans la bibliothèque ne garantit aucune compatibilité en jeu.
- Lecture, édition et export DDS selon le format, matériaux et finitions, nommage, installation et restauration selon le profil.
- Palettes, pipette, harmonies, extraction de couleurs, couleurs liées et remplacement global.
- Répétitions paramétriques et 23 motifs éditables, dont les chevrons, le damier et les points. [Fonctions et limites de local009](Docs/ODL-PARAMETRIC-PATTERNS-001.md)
- Projets `.odl` jusqu’au schéma V10. [Compatibilité V6 à V10 et contrôles](Docs/REGISTRE-FONCTIONNEL.md)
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

## Historique de la reconstruction 3D

Les essais AutoMesh ont porté sur plusieurs méthodes, de l’enveloppe multivue
aux panneaux UV sous contraintes et aux vitrages reconstruits par pièce.
TRELLIS a été testé en laboratoire pour la géométrie. Sa couverture UV reste
insuffisante pour une livrée complète. Les associations 3D sont qualifiées
par véhicule et par gabarit. [AutoMesh et TRELLIS](Docs/ODL-3D-HYBRID-017.md) · [Modèles automobiles recherchés](Docs/ODL-MODEL-FINDER-MODELES-REELS.md)

L’utilisateur a confirmé l’affichage en jeu de la livrée **Peugeot 306 II Maxi
Kit Car** dans Assetto Corsa Rally. Cette recette couvre la livrée exportée et
installée à partir du guide officiel. La géométrie 3D de la Peugeot reste à
qualifier. [Recettes des lots 010 et 011](Docs/ODL-3D-FORM-011.md)

Le transfert UV surfacique a été qualifié sur une géométrie retriangulée, une
retopologie proche et une légère déformation. Sur cette dernière, la recette
initiale mesure **97,74 à 98,39 %** de surface peignable exploitable. Les
maillages TRELLIS ne couvrent que **24,95 %** au mieux à la clôture.
Les autorisations d’utiliser des géométries natives des simulateurs sont en
attente. [Recette UV 018](Docs/ODL-3D-UV-TRANSFER-018.md) · [Consolidation et audit](Docs/ODL-GIT-CONSOLIDATION-004.md)

Le [registre fonctionnel](Docs/REGISTRE-FONCTIONNEL.md) précise les parcours
opérationnels, les essais et les validations restantes.
L’ergonomie du lot 013 a été validée par l’utilisateur et s’applique aux
thèmes **Système**, **Clair** Rallye et **Sport** Racing.

## Compiler et lancer

Fournir le SDK WebView2 et le runtime Studio via `StudioSdk` et `OdlStudioRuntime`
selon les [cibles Studio](Preparation/ODG-Reprise/StudioProduct/StudioProduct.targets).
Passer `-p:Version=1.0.0-rc.2.local010` à la compilation pour reproduire le numéro
de recette. Les ressources privées et les preuves locales sous `artifacts/`
citées dans les comptes rendus ne sont pas distribuées avec les sources.

Installer le SDK .NET 10 et mettre à disposition les deux [paquets graphiques
spécifiques](Preparation/ODG-Reprise/DEPENDANCES.md). Sous Windows, les sorties de
développement ODL vont par défaut sur `E:\OpenDarkLivery\Development`. Pour un
autre volume, définir la variable `OdlArtifactsRoot` dans le terminal sur un
chemin absolu. Utiliser le script
depuis la racine du dépôt pour placer aussi les fichiers temporaires et les
caches NuGet du processus dans le même dossier.

```powershell
powershell -NoProfile -File Scripts/Invoke-OdlDev.ps1 restore OpenDarkLivery.slnx --locked-mode
powershell -NoProfile -File Scripts/Invoke-OdlDev.ps1 build OpenDarkLivery.slnx -c Release --no-restore '-p:UsedAvaloniaProducts='
powershell -NoProfile -File Scripts/Invoke-OdlDev.ps1 run --project Preparation/ODG-Reprise/OpenDarkLivery.Candidate.csproj -c Release --no-build --no-restore
```

### Stockage de développement

Vérifier l’espace libre sur C: et E: avant une qualification importante. Les
sorties réutilisent les sous-dossiers `bin`, `obj` et `packages`. Placer les
fixtures, projets d’essai, captures, rapports et textures temporaires dans
`qualification` ou `tmp` sur E:. Réutiliser les fixtures disponibles et retirer
les résultats régénérables devenus inutiles. Si E: est indisponible, arrêter la
compilation ou la qualification jusqu’à son retour.

Les sources, ressources du logiciel et données Git restent dans le dépôt. La
restauration NuGet réutilise le cache historique ODL lorsqu’il est disponible.
Les nouveaux paquets vont dans le cache E: commun aux projets ODL.

[Historique](CHANGELOG.md) · [Feuille de route](Docs/FEUILLE-DE-ROUTE.md) ·
[Architecture et prise en charge des jeux](Docs/ODL-ARCHITECTURE.md) ·
[Contrat ODL V2](Preparation/ODG-Reprise/ODL-V2-CONTRAT.md) ·
[Licences et notices](Docs/THIRD_PARTY_NOTICES.md)

OpenDarkLivery est distribué sous GPL-3.0-or-later. [Licence](LICENSE)

## GLOBAL-AVALONIA-UPGRADE-002

La mise à jour initiale omettait le parc et une partie du moteur Studio. Pour les prochaines mises à jour, suivre la [procédure de déploiement](Docs/ODL-AVALONIA-12.2.2-FINALISATION-002.md) et les [prérequis de restauration verrouillée](Preparation/ODG-Reprise/DEPENDANCES.md).

20 décembre 2026 — GLOBAL-AVALONIA-UPGRADE-002 (PC Gaming). Avalonia 12.2.2, compilation Release et lancement Windows depuis le raccourci canonique réussis. Installation précédente conservée pour retour arrière. Qualification rapide Windows uniquement. Skia local 12.2.2.1-odg.1. Six tests StartupLayoutTests réussis. Bootstrap Release compilé.
