# Checkpoint 004

La révision de consolidation `84c0abd927c210fa9c736f54d4060547d3d809bd` conserve les sources de la fabrication 2D issue de `8f34347f966543cac7d76efef3367811aaae2e45`. Le checkpoint rapproche cette ligne de développement et la révision Q2B `4efd8eb6543e029fbe4917a239a5760bbca57a74`. Pour retrouver les sources de la candidate soumise à promotion, utiliser la révision de consolidation. Le sommet du checkpoint inclut aussi les développements multipilotes.

## Rejouer les contrôles

Sous Windows avec le SDK .NET 10, utiliser `Qualification/V1-2D/Invoke-ConsolidationChecks.ps1`. Fournir le dossier du runtime avec `-Runtime`, l’empreinte de sa DLL avec `-Sha256`, une entrée avec `-InputPath` et un dossier neuf avec `-Output`.

| Valeur de `-Case` | Entrée de recette |
|---|---|
| GraphicQ1 | Copie du projet Porsche de qualification |
| Multidocument | Copie du projet UV Endurance Q1 |
| RallyWindows | Dossier officiel LiveryTemplates de l’installation ACR |
| Dpi | Copie d’un projet UV et deux écrans Windows à des échelles différentes |

Le banc mémoire a son propre lanceur `Qualification/V1-2D/MemorySave/Invoke-MemorySave.ps1`. Les fichiers de projet et les gabarits sont fournis au banc par leurs chemins locaux. Le [bilan de qualification](ODL-2D-CONSOLIDATION-001.md) référence les empreintes, les mesures et la simulation de retour arrière.
