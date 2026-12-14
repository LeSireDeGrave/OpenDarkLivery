# ODL-V1-BASELINE-001 — Qualification de la Release canonique 2D

14 décembre 2026 · PC-GAMING · **Qualification partielle. Publication V1 non validée.**

La cible de livraison est reproductible localement. Les essais ont mis en évidence 20 écarts à instruire, dont une référence de version incomplète. Aucun changement de fonctionnalité, de moteur graphique, de paramètre d’export ou de charte UX. Les lots de symétrie restent clos. Le propriétaire a confirmé que la différence de teinte provenait de la capture d’écran. La réserve est levée.

## Résultats

| Périmètre | Scénarios distincts | Réussis | En échec |
| --- | ---: | ---: | ---: |
| Historique 001E applicable à Candidate 2D | 556 | 537 | 19 |
| Contrôles supplémentaires | 11 | 10 | 1 |
| Total exécuté sur la cible 2D | 567 | 547 | 20 |
| Historique Studio 3D et AutoMesh suspendu | 78 | — | — |

La [matrice nominative](ODL-V1-BASELINE-001-matrice.csv) contient 645 lignes de données. Les 634 scénarios historiques couvrent 556 scénarios 2D et 78 scénarios laissés dans le périmètre historique. Les 11 contrôles supplémentaires sont comptés séparément. Les 634 succès sur Studio 001E restent une référence historique. Le tableau indique le dernier résultat avec les entrées requises pour chaque scénario. La colonne Essais conserve les résultats précédents et les variantes.

Le banc de tests historique référence directement Studio. Le banc temporaire a référencé le projet Candidate et 61 fichiers complets. Pour quatre fichiers mixtes, Roslyn a extrait 20 méthodes 2D complètes et vérifié leur identité textuelle, assertions comprises. La revue automatique avait refusé une sélection par plages de lignes, y compris après accord de principe. La sélection syntaxique trace les méthodes dans `methodes.csv`. Le test historique sur l’accueil appelle une commande 3D après des contrôles 2D. Il reste compté en échec. La recette Porsche intitulée « NativeStudio » vérifie explicitement l’absence de modèle et l’export 2D. Après refus du lot groupé par la revue automatique, elle a été exercée séparément sur Candidate sans module Studio ni plugin.

Le premier lancement complet, sans le répertoire de persistance exigé, a donné 508 succès et 48 échecs. Un essai intermédiaire a été interrompu sans TRX complet. La campagne intégrale avec répertoire isolé donne 555 succès déclarés et un échec. **41 scénarios conditionnels** peuvent retourner sans exécuter leurs assertions. Ils ont été rejoués avec leurs entrées. Les résultats des passages sans entrée ne comptent pas comme preuve. Les échecs initiaux de mémoire pour PMR, de chemin pour Rally et de projet sans calque raster ont été résolus avec les prérequis adaptés. Les autres échecs sont conservés.

## Contrôles fonctionnels

- **Création et ouverture.** Des projets natifs ont été créés, enregistrés et rouverts. Deux documents AMS2 et LMU conservent leurs identités et leurs objets lors des changements d’onglet. La recette de création Porsche au pointeur reste en échec.
- **Édition.** Calques et groupes, sélection, transformations vectorielles, gestes raster, annulation et rétablissement ont des contrôles réussis. Les essais Windows de sélection UV, d’outils et d’import en calques comportent des écarts. La couverture UV complète reste à confirmer.
- **Persistance.** Écriture du point de récupération, refus de reprise sous verrou, relecture après libération et retrait vérifiés. Ce test n’inclut pas un arrêt forcé de Windows. La copie Oreca V6 conserve le lien et les corrections. Les quatre paliers de clones ont été exercés sans optimisation.
- **Export.** Le DDS Oreca reproduit le SHA-256 `8AFC2621A537A0D1FEF1BB48D780F22005B338D7CD039C1D56C9A1DB349C27B5`. Le PNG reproduit également 001E. L’export raster de référence Porsche V4 demande une comparaison complémentaire.
- **Assistants.** Les contrôles supplémentaires ouvrent chacun des six guides existants et parcourent leurs sept étapes. Ils vérifient la navigation et le nom du jeu. L’installation réelle de nouvelles livrées ne faisait pas partie de cette recette.

| Simulateur actif | Vérification réalisée |
| --- | --- |
| Automobilista 2 | Configuration et restauration McLaren en environnement isolé, contrôle Oreca après redémarrage. Écarts sur d’autres parcours McLaren. |
| Le Mans Ultimate | Lecture et export TGA, précontrôle et transaction isolée. Échecs sur certaines recettes Porsche et de livraison native. |
| Assetto Corsa Rally | Export de carrosserie, paquet isolé, mise à jour et restauration des cartes facultatives. |
| Assetto Corsa EVO | Import, vérification du paquet et transaction isolée. La recette Windows s’arrête sur un libellé absent. |
| Assetto Corsa 2014 | Préparation et remplacement de texture Abarth dans une arborescence simulée, puis retour aux octets d’origine. |
| Project Motor Racing | Création et relecture d’un ZIP Porsche, remplacement et restauration isolés par le service de livraison. |

Les tests locaux de compatibilité iRacing et LibreCorsa ne modifient pas les six choix actifs. Les trois PNG LibreCorsa proviennent de la révision déjà documentée [0497b3c](https://github.com/librecorsa/librecorsa/tree/0497b3c38d94a569b322bd4ec681db4a42922cac/docs/livery-templates), avec contrôle des identifiants Git des fichiers. Les qualifications futures du Studio 3D restent dans les [travaux suspendus](FEUILLE-DE-ROUTE.md#travaux-suspendus).

## Écarts à instruire

Un échec de recette peut venir d’une hypothèse du test, de ses données ou du produit. Aucun test ni résultat n’a été modifié pour améliorer le bilan.

| Nombre | Constat |
| ---: | --- |
| 6 | McLaren AMS2. Le précontrôle de peinture signale un calque verrouillé. Le contrôle 027 compare des chemins de casse et séparateurs différents. Les autres attendent un fond absent, un bouton « Export final », la mention « slot AMS2 » ou un contrôle introuvable. |
| 7 | Porsche et UV. Couleur de création différente, calque de régions absent, pixels de référence V4 différents, sélecteur d’atlas et bouton UV introuvables, mentions « Filaire chargé » et « Îlots non vérifiés » absentes. |
| 3 | Délai dépassé à l’ouverture d’une fenêtre dans le parcours PSD/XCF, commande de précontrôle introuvable dans la livraison 029 et mention « PNG de travail » absente dans EVO. |
| 3 | Deux attentes du thème Sport non satisfaites et appel par réflexion de ToggleStudio3d dans la recette mixte d’accueil. |
| 1 | Le contrôle de version affiche `ODL 0.5.0-persistence002 | local-persistence-002 | date inconnue`. Le préfixe du commit embarqué n’y figure pas. |

La matrice et les TRX indiquent précisément où chaque parcours s’arrête. Restent à couvrir les étapes aval des parcours bloqués, la reprise après interruption réelle et l’enchaînement complet des deux entrées de chacun des six assistants. La réserve de performance reste dans ODL-PERFORMANCE-CLONES-001.

## Installation et reproduction

Le raccourci Bureau a lancé le processus 36780 depuis l’unique installation portant le marqueur `.odl-launch-complete` sous `E:\OpenDarkLivery\Development\desktop-runtime\release-f68ffd478bdcaecedd017804fc347e81f346acb934f9dff302c22c32a52a856a`. Le profil habituel est conservé. La copie `E:\OpenDarkLivery\Recovery\avant-001F-86B303C23323` a été ouverte avec un profil isolé puis fermée normalement. L’ancienne DLL correspond à la référence 001. Ce contrôle vérifie la disponibilité du secours sans permuter l’installation active.

La cible est `Preparation/ODG-Reprise/OpenDarkLivery.Candidate.csproj`, Release net10.0, SDK 10.0.400. La reconstruction de la DLL puis la génération complète des fichiers de sortie avec les références locales ont reproduit les 102 fichiers livrés. Le 103e fichier est le marqueur du lanceur. La DLL installée, reconstruite et chargée par les bancs a pour SHA-256 `9A160A91231781971023E3568C925A03E5F878734BF4ECF9255E6E8868307FFC`. Les 672 entrées directes relevées par MSBuild comprennent 628 sources C#, 28 fichiers XAML, huit ressources incorporées, trois références de projet et cinq fichiers natifs. La reproduction dépend des sources locales modifiées et du cache des dépendances existant. Une compilation depuis un clone vierge du dernier commit seul n’est pas démontrée.

**AMS2.** La session terminée a été fermée normalement. Steam a relancé le jeu, passé du processus 25736 au processus 24244. Le menu principal a été observé. Les sept fichiers d’origine sont conformes, le DDS temporaire est absent et le XML désigne les DDS d’origine pour 53 et 55. La session de contrôle a ensuite été fermée normalement pour libérer la mémoire. Aucun remplacement en jeu ni nouvelle inspection visuelle du showroom. Les treize empreintes archivées de 001F ont été revérifiées.

## Conservation des preuves

Dossier local `E:\OpenDarkLivery\Development\qualification\ODL-V1-BASELINE-001`. Les 33 TRX, les journaux, les captures, les relevés de fabrication, les sources du banc, les données de restauration et les résultats des reprises y restent disponibles. Les fichiers `historique.csv`, `executions.csv`, `matrice.csv`, `release.csv`, `entrees.csv`, `rollback.csv`, `ams2.json` et `temporaires.csv` permettent de retrouver les contrôles. Les exports et données privés restent hors Git.

## Bilan de stockage

| Volume | Octets libres avant | Octets libres après nettoyage | Variation de l’espace occupé |
| --- | ---: | ---: | ---: |
| C: | 752 418 021 376 | 750 552 932 352 | +1 865 089 024 |
| E: | 1 779 494 490 112 | 1 778 051 850 240 | +1 442 639 872 |

Ces relevés portent sur les volumes entiers, toutes applications confondues. Le dossier 001 compte 321 fichiers pour 603 557 139 octets au relevé, avant l’index final des empreintes. Les 41 répertoires temporaires vérifiés ont été retirés, ainsi que l’archive MinGit et son extraction. Total retiré de 3 098 355 248 octets logiques. La copie de secours et les sorties dont dépend le raccourci restent en place.

La revue automatique a refusé un deuxième nettoyage groupé incluant des captures et relevés dont le caractère remplaçable n’était pas établi. Le dossier local `recettes` conserve 557 226 232 octets, dont 190 931 543 octets de simulations et profils inventoriés dans `simulations.csv`. Les environnements reproduisent les transactions isolées et conservent leurs reçus. Les copies et captures restent disponibles pour distinguer les défauts de données, d’interface et de rendu. Aucun de ces fichiers privés n’entre dans la proposition Git.

[Checkpoint proposé](ODL-V1-BASELINE-001-checkpoint.md). Aucun commit, push ni changement de l’index.
