# Raccordement à `.odl` — V2 implémentée dans la candidate

**ODL-ODG-PERSISTENCE-002 : option B retenue et implémentée.** Le schéma est
décrit dans [ODL-V2-CONTRAT.md](ODL-V2-CONTRAT.md). Les commandes existantes
utilisent exclusivement le service ODL. Save/Load `.odg` restent refusés.
Modèle/canvas ODG conservés ; application ODL active inchangée, sans substitution.

V1 est lue hors document actif : GUID, matrices, ordre, styles, originaux PNG/JPEG,
boîte et rendu implicite du texte conservés. Enregistrer impose une destination
V2 distincte du V1 ouvert. Aucune réécriture automatique.

Réserves : images externes liées refusées ; bornes numériques natives et budgets
de sécurité appliqués sans troncature. Le texte V1 conserve sa police implicite,
ses espacements et décorations : changer une propriété incompatible fait refuser
la sauvegarde en nommant cette propriété. Contenu, placement, rotation, échelles,
taille par échelles, couleur unie et opacité restent conservés. Les textes natifs
V2 conservent toute leur typographie prise en charge. Un trait V1 hors des bornes
natives 0,01–100 mm est refusé : aucune normalisation silencieuse.

Release : zéro erreur/avertissement ; 119 tests ciblés et voisins réussis, dont
2 tests File.Replace hors sandbox sans élévation. UI/rendu : Headless Windows,
sans recette native de ce lot. Linux/macOS non testés. Aucune suite complète.

Le contrat initial conservé ci-dessous retrace la comparaison des deux options.
Ses mentions « non implémenté » concernent seulement REPRISE-001.

---

ODL-ODG-REPRISE-001. L'application active, le lecteur/écrivain `.odl` V1, les
instantanés immuables, l'intégration PNG/JPEG, les limites d'archive, la détection
des conflits et la transaction de sauvegarde restent inchangés dans `src/`.
La candidate utilise exclusivement le document, les formes, le canvas et
l'historique repris d'ODG. Aucun moteur documentaire graphique parallèle ajouté.

## État présent

La candidate ne lit/écrit pas encore de projet : commandes Ouvrir/Enregistrer/
Enregistrer sous désactivées ; `Document.Save`/`Load` natifs ODG refusent avant
toute E/S ou mutation. Aucun fichier `.odg` utilisé comme format natif ODL.
Les DTO/mappers ODG encore nécessaires aux imports, au presse-papiers, aux
ressources et aux contrôles graphiques internes ne constituent pas un format
de projet activé. Les opérations SVG/PDF/DXF/raster restent distinctes.

La sauvegarde n'est pas raccordée parce que la V1 décrit quatre sortes d'objets
plats, sans calques, hiérarchie, contours, texte typographié ou guides. La
réduction du nouveau document à cette V1 perdrait des données. Aucun aplatissement,
conversion automatique ou migration de schéma n'est engagé dans ce lot.

## Option A — compatibilité V1 strictement représentable

Réutiliser `ProjectArchive` et `ProjectFileStore` existants comme codecs et
transactions de fichier, via un adaptateur d'instantané. Le modèle vivant reste
celui repris d'ODG ; le petit document du bootstrap ne devient pas un second
modèle d'édition synchronisé. Un import se construit hors du document actif puis
se publie uniquement après validation complète et choix explicite de remplacement.

| V1 | Règle proposée |
|---|---|
| GUID documentaire | Conservé comme identité de session de fichier ; ne pas le remplacer par un nouveau GUID à chaque ouverture. Le document ODG n'expose pas ce même identifiant documentaire. |
| Objets et ordre | GUID d'origine, ordre exact dans un seul calque graphique de compatibilité, sans groupe inventé. |
| Rectangle/ellipse | Dimensions locales et matrice complète conservées ; conversion explicite entre l'origine locale V1 et le placement ODG. Ne pas reconstruire depuis la seule bounding box. |
| Transformation | Matrice A–F conservée ; éviter de la combiner deux fois avec rotation/pivot/position historiques ODG. Vérifier les points témoins et l'inverse. |
| Style | ARGB, alpha de couleur, opacité globale, largeur de trait distincts ; aucune substitution par couleur de calque ou de thème. |
| Texte | Contenu éditable, boîte et retours à la ligne ; la V1 impose implicitement son rendu par défaut. La correspondance des unités typographiques, métriques, découpe et alignement doit être démontrée avant activation. Aucune conversion supposée entre points, DIP et mm. |
| Images | Ressources incorporées et partagées, octets sources conservés tant que les pixels ne sont pas édités. Convertir les dimensions physiques séparément du DPI, préserver l'alpha, aucune référence externe ajoutée. |
| Dimensions de page | Largeur/hauteur V1 conservées indépendamment de l'espace transitoire de navigation repris d'ODG. |
| Historique | Historique ODG vide/propre après import validé ; sauver marque exactement l'état capturé. Pas de stockage de commandes ni sélection/caméra dans la V1. |

Un export V1 nécessite un contrôle de représentabilité intégral **avant** toute
écriture : aucun groupe, chemin, calque multiple, guide, style non représentable,
texte sur chemin, clone ou répétition dynamique ne peut être perdu silencieusement.
Un refus laisse document, sélection, historique et fichiers intacts. La V1 active
reste disponible pour les anciens projets pendant cette préparation.

## Option B — extension de schéma, à décider avant implémentation

Pour enregistrer les fonctions graphiques complètes reprises d'ODG, proposition
d'un schéma ODL distinct version 2, avec le même type de conteneur versionné,
ressources incorporées et transaction de fichier. Ce n'est pas un renommage de
la sérialisation `.odg` ni une adoption de ses champs laser.

Le contrat détaillé devrait couvrir les calques et nœuds hiérarchiques, GUID et
ordre, contours/nœuds/Bézier, transformations locales et parentales, styles,
typographie et liaisons de texte, images, guides et références entre objets.
Aucun modèle jeu, voiture ou UV ne découle de cette proposition.

Exigences avant migration :

1. Lecteur V1 inchangé et rétrocompatibilité démontrée par corpus réduit.
2. Nouveau schéma annoncé explicitement ; aucune réécriture automatique à l'ouverture.
3. Passage à V2 décidé par l'utilisateur, de préférence Enregistrer sous conservant
   l'ancien fichier. L'application V1 actuelle refuserait V2 explicitement : cette
   limite doit être affichée avant écriture.
4. Snapshot détaché de l'UI, état de sauvegarde capturé, transaction et bornes
   de sécurité au moins équivalentes à la V1 ; validation des références cycliques
   et budgets adaptée à la hiérarchie.
5. Matrice d'objets/styles représentables et refus sans perte ; preuve sur points,
   ordre, GUID, images partagées, rendu et édition après réouverture.

**Proposition : conserver la V1 comme lecteur de compatibilité et définir la V2
pour le document complet, après arbitrage du propriétaire.** Le schéma détaillé
et son GO précèdent toute implémentation. Aucune modification du format ou du
code V1 effectuée dans ODL-ODG-REPRISE-001. La substitution de l'application active
reste interdite tant que ce raccordement et la candidate ne sont pas qualifiés.
