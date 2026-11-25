# OpenDarkLivery

OpenDarkLivery est un éditeur de livrées de course sous .NET 10 et Avalonia. La
[candidate produit](Preparation/ODG-Reprise/OpenDarkLivery.Candidate.csproj) utilise
le canvas et les outils vectoriels issus d’OpenDarkGrave.

- Édition par calques et groupes, Vitrail, texte, images et courbes vectorielles.
- Ouverture de projets `.odl` V1 et V2 et création de livrées `.odl` V3.
- Placement sur guide UV, bibliothèque locale et aperçu 3D à partir d’un maillage
  fourni par l’utilisateur.
- Préflight, export et transfert local selon les formats pris en charge par
  chaque profil de jeu.
- Thèmes **Système**, **Clair** Rallye et **Sport** Racing.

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

[Architecture et prise en charge des jeux](Docs/ODL-ARCHITECTURE.md) ·
[Contrat ODL V2](Preparation/ODG-Reprise/ODL-V2-CONTRAT.md) ·
[Licences et notices](Docs/THIRD_PARTY_NOTICES.md)

OpenDarkLivery est distribué sous GPL-3.0-or-later. [Licence](LICENSE)
