# OpenDarkLivery

OpenDarkLivery est un éditeur de livrées de course sous .NET 10 et Avalonia. La
[candidate produit](Preparation/ODG-Reprise/OpenDarkLivery.Candidate.csproj) utilise
le canvas et les outils vectoriels issus d’OpenDarkGrave.

- Studio UV raster et vectoriel avec calques, profils UV et protections.
- Ouverture de projets `.odl` V1 à V6. La version d’écriture dépend des données enregistrées. V6 conserve notamment les groupes de calques et les choix de participation à l’export indépendants de la visibilité de travail.
- Accueil à trois grandes cartes et cinq cartes avancées. Dans l’atelier, **Mes calques** et **Calques du véhicule** partagent le panneau **Calques**, au-dessus de **Propriétés**. [Charte UX](Docs/CHARTE-UX.md)
- [Import multicouche PSD et XCF](Docs/ODL-PSD-XCF-IMPORT-007.md) comme document libre ou template UV.
- Atelier mixte 2D/3D avec navigation configurable, sélection liée, symétrie,
  continuité graphique et peinture directe sur la carrosserie.
- Showroom GPU avec repli CPU, Studio Photo & Vidéo, matériaux PBR et sculpture.
- Bibliothèque automobile locale, import 3D, UV Match et recherche de modèles autorisés.
  Sketchfab et l’échange ODL Connect avec Blender sont facultatifs.
- Préflight, export et transfert local pour LMU, AMS2, Assetto Corsa EVO,
  Assetto Corsa Rally et iRacing selon le profil et le véhicule.

AutoMesh propose plusieurs méthodes expérimentales, de l’enveloppe multivue
aux panneaux UV sous contraintes. Le lot 010 conserve la peinture UV du 009
et filtre les compléments multivue sur les surfaces non peintes. Le 011 ajoute
les pièces calibrées, les profils de cotes et la correction native. La fidélité
des véhicules reconstruits reste à améliorer. Les associations 3D sont
qualifiées par véhicule et par gabarit.

L’utilisateur a confirmé l’affichage en jeu de la livrée **Peugeot 306 II Maxi
Kit Car** dans Assetto Corsa Rally. Cette recette couvre la livrée exportée et
installée à partir du guide officiel. La géométrie 3D de la Peugeot reste à
qualifier. [Recettes des lots 010 et 011](Docs/ODL-3D-FORM-011.md)

Le [registre fonctionnel](Docs/REGISTRE-FONCTIONNEL.md) précise les parcours
opérationnels, les essais et les validations restantes.
L’ergonomie du lot 013 a été validée par l’utilisateur et s’applique aux
thèmes **Système**, **Clair** Rallye et **Sport** Racing.

## Compiler et lancer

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
