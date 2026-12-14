# ODL-V1-BASELINE-001 — Proposition de checkpoint Git

**En attente de décision du propriétaire.** Aucune modification de l’index, aucun commit ni push. La [qualification](ODL-V1-BASELINE-001.md) est partielle. Ce checkpoint vise la conservation du travail local, sans publication de la V1.

## Base contrôlée

Le 14 décembre 2026, la branche locale `main`, la référence locale `origin/main` et la tête de [main sur GitHub](https://github.com/LeSireDeGrave/OpenDarkLivery/commit/c536a463e0a3b6f840ba1c95fa3646d01ea84e3f) concordent sur `c536a463e0a3b6f840ba1c95fa3646d01ea84e3f`. Dernier commit du 13 décembre 2026, « ODL-GITHUB-CONSOLIDATION-006 — Intégrer PMR et stabiliser les transformations 2D ». Un seul arbre de travail, 1 024 fichiers suivis, index vide de modifications.

L’inventaire initial compte 64 fichiers suivis modifiés et 52 nouveaux fichiers visibles. Le rapport, la matrice et cette proposition portent le second nombre à 55. L’inventaire complémentaire ajoute 59 sources, projets ou verrous de tests ignorés ainsi que la police de test DejaVu Sans et sa licence. Les 180 chemins examinés sont répartis ci-dessous.

## Proposition principale

Titre proposé · **ODL-V1-BASELINE-001 — Consolider la création de livrées 2D et tracer la qualification de Candidate**

| Groupe | Fichiers | Contenu |
| --- | ---: | --- |
| Construction 2D | 51 | Sources de Candidate, projets et réglages existants, guides, clones, onglets, transformations, vue, persistance, export et règles Git locales à examiner. |
| Tests 2D et dépendances | 62 | Tests de production et de régression, projet Windows, verrous, fichiers mixtes complets et police avec sa licence. 49 entrées sont actuellement ignorées. |
| Documentation 2D | 13 | Rapports V1, PMR, UX et symétrie, registre, feuille de route, matrice et proposition. |
| **Total proposé** | **126** | Sélection nominative dans le manifeste local. |

Le manifeste `E:\OpenDarkLivery\Development\qualification\ODL-V1-BASELINE-001\checkpoint.csv` indique pour chaque chemin sa catégorie, son statut et son SHA-256. Seules les trois catégories du tableau sont proposées ensemble. Les tests ignorés nécessitent une sélection individuelle explicite. La modification préexistante de `.gitignore` concerne aussi un test d’extension. Il faut dissocier cette exception avant une intégration strictement 2D. Aucun ajout global du répertoire de travail n’est proposé.

## Conservation séparée

- **31 fichiers d’une autre cible** sous `src/`, `tests/` et le contrat de projet associé. Cette application distincte ne produit pas la DLL du raccourci.
- **20 fichiers historiques ou suspendus** de documentation, scripts, tests 3D et compatibilité. Garder ces fichiers locaux. Le projet global des tests dépend encore de Studio et ne constitue pas un banc 2D autonome. Les sources et le projet du banc isolé de cette campagne restent avec les preuves sur E:.
- **Une charte UX préexistante**, déjà modifiée de 19 lignes à l’entrée du lot. Aucun changement de charte réalisé pour cette qualification.
- **Deux documents hors proposition**, `Docs/ODL_Workflow_Utilisateur_V1.docx` et `Docs/ODL-PROVENANCE.json`, conservés localement en attendant de statuer sur leur portée.

Les profils, le lanceur local, les caches, les sorties binaires, les données personnelles, les projets ODL, les gabarits et livrées privés, les ressources des jeux, les captures et les TRX restent hors de la proposition. Les preuves sont référencées dans le rapport. Le dernier commit publié ne suffit pas à identifier la fabrication locale. Le manifeste de sources et le contrôle de reproduction complètent cette identification.
