# ODL-V1-STABILISATION-001

**Clôturé le 14 décembre 2026.** La fabrication 2D installée a réussi 567 scénarios sur 567. Les 20 écarts sont résolus. Aucun test ignoré dans la campagne finale. Les 78 scénarios Studio 3D restent séparés.

## Référence avant correction

La branche locale `checkpoint/odl-v1-stabilisation-001` porte le commit `6ab10a60bc0b03d6ceb083cffe4030c51a9b5d0b`. La branche main reste à `c536a463e0a3b6f840ba1c95fa3646d01ea84e3f`. Aucune fusion, aucun envoi. Les corrections suivantes restent dans le répertoire de travail.

Les 119 chemins visibles de la baseline se répartissaient entre 64 fichiers suivis modifiés et 55 non suivis. La proposition retenait 56 suivis, 21 non suivis et 49 chemins ignorés explicitement recensés. Elle écartait donc 42 chemins visibles et en ajoutait 49, soit 126. La revue individuelle a écarté la police binaire de test et sa licence associée du commit, conservées ensemble localement. Le checkpoint contient 124 chemins. Seules les règles 2D pertinentes de .gitignore ont été retenues. Les travaux 3D préexistants et la charte locale restent en place. La charte conserve son SHA-256 `14E839035C419A775B6D73E4BF856B2B2D3928BE69C1D0F7A71DF798EB754F3E`.

Les 672 entrées directes contrôlées correspondaient au checkpoint avant correction. À métadonnées Git courantes, quatre DLL différaient. La restitution des métadonnées historiques de compilation et du fichier Source Link de c536a46 a permis de retrouver les 102 fichiers de la Release initiale à l’octet près, avec le SDK et les dépendances locales. Aucun essai de reconstruction hors ligne depuis un clone vierge.

## Corrections et reproductibilité

Les preuves locales se trouvent sous `E:\OpenDarkLivery\Development\qualification\ODL-V1-STABILISATION-001`. Le dossier contient les inventaires, les journaux TRX et les comparaisons. Les images, journaux de machine et projets de recette restent hors du dépôt.

La base source est le checkpoint augmenté du correctif local `fabrication.patch`, SHA-256 `925814CDBF69DFB2D55B407C60A98319B2057894385CE60C4D4F1229B75D4838`. Ce correctif concerne le projet Candidate, BuildIdentity, le transfert des préférences de barre d’outils, la révélation des objets dans les groupes et l’interception des clics par le décor. Le bord décoratif conserve son dessin. Le placement choisi par l’utilisateur est restauré, sans déplacement par défaut. La révélation utilise le même résolveur de groupe que le navigateur.

La version fonctionnelle retenue est `1.0.0-stabilisation001`, cible 2D. Le suffixe `.local` signale explicitement que le commit de départ ne contient pas les corrections. Le MVID déterministe distingue la fabrication. La date de référence est celle du checkpoint, le 14 décembre 2026 à 22 h 07 min 25 s UTC, affichée en heure locale. Elle ne prétend pas dater le dernier passage du compilateur.

Avec le SDK 10.0.400 et les dépendances restaurées, depuis la racine du dépôt, utiliser le même environnement de développement sur E et un dossier de sortie isolé. Les deux reconstructions ont utilisé des chemins de sortie natifs distincts. La date du linker et la base préférentielle dépendante du chemin modifiaient la DLL native. La construction fixe ces deux entrées. Les manifestes `lot5.csv` et `lot6.csv` sont identiques sur les 102 fichiers distribués. `identite-102.csv` compare le banc, la sortie et la version antérieure. Sept fichiers distribués changent. Les 95 autres gardent leur empreinte.

```powershell
$sha = '6ab10a60bc0b03d6ceb083cffe4030c51a9b5d0b'
$lot = 'E:\OpenDarkLivery\Development\qualification\ODL-V1-STABILISATION-001'
dotnet build Preparation/ODG-Reprise/OpenDarkLivery.Candidate.csproj -c Release --no-restore -t:Rebuild "-p:OutDir=$lot/banc/application/" "-p:SourceRevisionId=$sha.local" "-p:RepositoryCommit=$sha" "-p:OdlMeshoptBinary=$lot\banc\det6\OdlMeshNative.dll"
```

## Méthode de qualification

La [matrice nominative des 20 écarts](ODL-V1-STABILISATION-001-ecarts.csv) indique l’attendu, l’observation, la cause, la gravité, la correction et la preuve. La gravité reflète le risque pour la qualification. Les vingt échecs ont aussi été reproduits en substituant la DLL de secours 86B303C23323 au sein du banc initial. Cette comparaison ne reconstitue pas l’environnement complet de l’ancienne installation.

Le [registre des scénarios](ODL-V1-STABILISATION-001-matrice.csv) reprend 556 contrôles historiques 2D, 11 compléments et 78 scénarios historiques 3D suspendus. Les noms de preuves correspondent aux TRX locaux. Le banc temporaire conserve les méthodes applicables des fichiers mixtes. Les retours anticipés des 41 scénarios conditionnels sans leurs ressources ne sont jamais comptés comme succès. Chaque recette doit disposer de son propre résultat avec données. Les parcours PSD et XCF doivent tous deux aboutir. La compatibilité des anciens projets iRacing et LibreCorsa ne modifie pas les six simulateurs proposés.

### Particularités des preuves

- Les deux contrôles McLaren utilisent le projet amont, les empreintes des fichiers actifs et des copies isolées. Les dix fichiers de sauvegarde supplémentaires ont été inventoriés pendant l’intervention. Leur empreinte ne constitue pas une attestation antérieure à cette mesure. Aucun déploiement de livrée personnelle.
- Le TGA Horizon archivé reproduit le placement historique des deux copies à partir de leur position locale. Les écarts initiaux concernent 29 437 valeurs rouges, 29 436 vertes et 29 438 bleues, sans variation alpha. Le test exige à la fois la reproduction intégrale du TGA dans la géométrie historique et l’égalité intégrale du rendu actuel avec deux copies d’images indépendantes, placées selon les coordonnées opposées de la recette. Les contrôles de masque, d’historique, de sauvegarde et d’export suivent cette double comparaison. Aucune modification du moteur de rendu des clones.
- Les premiers bancs utilisaient des versions différentes de trois bibliothèques. Les résultats intermédiaires sont conservés à titre diagnostique. Seul le banc contrôlé sur les 102 empreintes est retenu pour la décision.
- La première série `q6-metier` a enregistré un refus de l’import PMR. Le besoin estimé était de 200,2 Mio pour un budget sûr de 172,1 Mio pendant des exécutions concurrentes. Le garde-fou et les assertions ont été conservés.

Le Studio 3D et AutoMesh restent suspendus. ODL-PERFORMANCE-CLONES-001 reste différé. La réserve de teinte est levée sur validation du propriétaire. La recette visuelle de symétrie demeure clôturée.

## Résultat détaillé

| Périmètre | Réussis | Échecs finaux | Preuve |
|---|---:|---:|---|
| Historiques 2D sans ressource conditionnelle | 515 | 0 | validation6.trx |
| Historiques conditionnels avec leurs entrées | 41 | 0 | TRX individuels de la matrice |
| Compléments 2D | 11 | 0 | validation6.trx avec deux projets et transferts AC et PMR isolés |
| Ensemble 2D | 567 | 0 | 567 identifiants distincts |
| Studio 3D | — | — | 78 suspendus |

Le passage général a rapporté 567 succès dans VSTest. Pour le comptage, les 41 entrées conditionnelles sont remplacées par leurs recettes effectives. Les deux formats du scénario 7 ont réussi séparément. Le test 17 figure dans `v9-17.trx`. La reprise des huit scénarios de `q6-metier` dans `q6-reprise` a réussi intégralement, avec rapprochement des huit noms. Une substitution de texte dans la commande de la série 6 a aussi altéré le chemin du guide McLaren. La recette 12 a réussi avec son chemin initial dans `guide6-12.trx`. La matrice conserve ces deux premiers résultats et la preuve de reprise. Les journaux des essais intermédiaires, y compris les délais dépassés, restent disponibles.

Le banc de tests a pour SHA-256 `F90BCC99BEAC0282C132899E39FC29133E704D72373364EC2DC7335557D0CCE7`. Les sources du banc, le correctif des tests `qualification.patch`, les commandes, les originaux de recette utiles et les empreintes des fichiers livrés sont archivés sur E. Le relevé `commandes.txt` est une trace de travail. Les variables locales et le cache de dépendances en font partie. Il ne faut pas le rejouer dans le dossier des preuves.

## Installation et retour arrière

Lancement effectif par `OpenDarkLivery.lnk`, processus 12972. Le seul répertoire marqué complet est `E:\OpenDarkLivery\Development\desktop-runtime\release-d462d925dd9dabef5a2150fe02811e6af36cdc848c3f0ac8207a6e7d2d5a6733`. Les 102 fichiers applicatifs y correspondent aux empreintes qualifiées. Le 103e fichier est le marqueur du lanceur.

- La DLL installée a pour SHA-256 `C1D9A3087CD3A0C6507037361AAB5913DF1928AF65A065650C7988B548DF0B11`.
- La fenêtre réelle affiche la version 2D, le checkpoint suffixé `.local`, le module `f14652e6a6c041d691d856fe6b1a272c` et la référence locale du 14 décembre 2026 à 23 h 07. Le texte lu dans l’atelier correspond à celui du banc.
- Les captures réelles sont `Release-2D.png` et `Atelier-2D.png` à la racine des preuves. La seconde montre un projet vierge.
- L’ancienne Release est conservée dans `E:\OpenDarkLivery\Recovery\avant-STABILISATION-001-9A160A912317`. Les 102 empreintes sont vérifiées dans `installation.csv`. Pour revenir en arrière, fermer ODL après enregistrement et rétablir les 102 fichiers de ce secours dans `E:\OpenDarkLivery\Development\bin\OpenDarkLivery.Candidate\Release\net10.0` selon les chemins relatifs du manifeste. Contrôler chaque SHA-256 avec la colonne Initial de `identite-102.csv` puis relancer le raccourci. Aucune permutation de retour arrière n’a été effectuée après installation.

## Stockage

| Espace libre en octets | Avant | Après | Variation |
|---|---:|---:|---:|
| C | 750 548 418 560 | 750 410 768 384 | −137 650 176 |
| E | 1 778 051 805 184 | 1 773 979 471 872 | −4 072 333 312 |

Ces relevés portent sur les volumes entiers, toutes applications confondues. Le dossier de qualification comptait 2 369 fichiers pour 3 981 431 167 octets au relevé final. Les suppressions totalisent 8 216 714 948 octets logiques, détaillés dans `nettoyage.csv`, `doublons.csv` et `outillage.csv`. Les deux derniers dossiers de preuves temporaires ont été archivés dans `preuves-serie6-2` et `preuves-validation6`. Les sorties de développement nécessaires au raccourci et le secours sont conservés.
