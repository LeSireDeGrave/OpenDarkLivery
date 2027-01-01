# ODL-V1-GRAPHIC-QUALIFICATION-001

[Rapport Q1 et captures](../../../Docs/ODL-V1-FUNCTIONAL-AUDIT-001.html) · [Matrice de 67 entrées](../../../Docs/ODL-V1-GRAPHIC-QUALIFICATION-001.csv)

Le banc cible Windows x64, le SDK 10.0.400, les références .NET 10.0.11 et le module 2D optimisé de la révision `8f34347f966543cac7d76efef3367811aaae2e45`. La fabrication antérieure au commit porte le MVID `23fa0fc1ff304bc581beb801b41022cb`. Les sources de qualification sont extérieures aux projets produit et au banc de stabilisation.

## Corpus

Les formes, textes de course, marques fictives, motifs, emblèmes ajourés, images alpha et fichiers synthétiques sont définis dans [Corpus.cs](Corpus.cs) et [Checks.cs](Checks.cs). Les dimensions sont rapportées à la page du véhicule. Les fichiers d’entrée des jeux restent dans l’espace de qualification local. Aucune police ni texture de jeu n’est distribuée par ce corpus. Les textes des livrées utilisent Arial installée sur le poste.

[Q1.cs](Q1.cs) lance une fenêtre native sur la DLL de l’installation et vérifie le module. Il réutilise les gabarits des recettes de performance LMU, ACR et AC EVO, vide les objets décoratifs en mémoire et conserve les couches techniques et la peinture de base. Le banc crée les graphismes via le modèle ODL, emploie les commandes de sauvegarde et d’ouverture de la fenêtre, puis le préflight et les encodeurs des profils. Le corpus synthétique est généré localement. Les recettes sur voiture requièrent les gabarits officiels et leurs cartes. Aucun dessin produit dans un logiciel externe.

[Fidelity.cs](Fidelity.cs) compare les textures décodées. Le décodage du niveau principal DXT5 est indépendant. Pour le PNG et le TGA, les lecteurs ODL sont réutilisés. Les oracles géométriques comprennent des points de grille, des courbes et des dimensions analytiques. Les autres contrôles incluent des canaux RGBA attendus, la sélection, la persistance et la navigation dans l’historique. Une réussite du test 56 confirme le diagnostic de dépendance manquante. Elle ne qualifie pas le traitement du contenu CDR.

## Reproduction du banc graphique

Le script [Invoke-GraphicQ1.ps1](Invoke-GraphicQ1.ps1) reprend les commandes de compilation et d’exécution. Fournir la racine locale de développement et une nouvelle destination de qualification. Il vérifie les 102 fichiers du manifeste avant d’ouvrir les projets et ne lance aucune installation. Les recettes de régression sont décrites dans le [banc V1](../README.md).

```powershell
.\Invoke-GraphicQ1.ps1 -DevelopmentRoot $developmentRoot -Output $nouveauDossier
```

## Preuves conservées

Dans `qualification/ODL-V1-GRAPHIC-QUALIFICATION-001` sous la racine de développement configurée, les trois dossiers de `creation` contiennent les projets V6. Les journaux associés fournissent les empreintes des cartes, des tampons et des exports. Les 42 résultats de `controles/tests.log` correspondent aux numéros de la matrice. Les fichiers TRX et `controle567.csv` distinguent l’exécution globale des 41 reprises avec ressources. Les douze rendus natifs sont incorporés au rapport HTML.

La première passe globale avait un mauvais dossier temporaire et un second atelier ACR au lieu de LMU. Elle est exclue. Les premières passes conditionnelles avec gabarit incompatible, données auxiliaires absentes ou état initial différent ont été remplacées dans le rapprochement par les reprises réussies. Les identifiants de preuve renvoient aux fichiers TRX effectivement retenus. Le scénario de redessin des clones ajouté par le lot performance est le 568e cas du passage global.

La validation graphique se limite à l’atelier 2D. La pression matérielle et le parcours de série multipilote restent ouverts. Aucune validation sur piste ni garantie de continuité physique entre îlots ne se déduit des captures.
