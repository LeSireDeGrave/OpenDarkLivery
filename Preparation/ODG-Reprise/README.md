# Candidate OpenDarkLivery

Ce projet contient l’application de production OpenDarkLivery. La solution
[OpenDarkLivery.slnx](../../OpenDarkLivery.slnx) référence la candidate et les
trois projets sources qu’elle consomme.

L’éditeur reprend les outils, le canvas et le modèle graphique d’OpenDarkGrave.
La [provenance historique](PROVENANCE.json) identifie les fichiers et les blobs
de l’extraction initiale. Le dépôt et les packages de l’application se
construisent indépendamment d’un checkout OpenDarkGrave.

L’application lit les projets ODL V1 et V2. Les livrées avec profils, zones UV et
métadonnées propres aux jeux sont enregistrées en V3. Voir
[l’architecture produit](../../Docs/ODL-ARCHITECTURE.md) et le
[contrat de persistance V2](ODL-V2-CONTRAT.md).

Les [instructions de compilation](../../README.md#compiler-et-lancer) et les
[prérequis NuGet](DEPENDANCES.md) décrivent l’environnement nécessaire.
Les [notices tierces](Notices/README.md) accompagnent le code sous
[GPL-3.0-or-later](LICENSE).
