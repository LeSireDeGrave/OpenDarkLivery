# ODL-ODG-PERSISTENCE-002 — contrat V2

Décision avant implémentation : option B de COMPATIBILITE-ODL.md. L'option A
ne représente pas le document graphique repris et ne peut servir d'écrivain.
L'application active et son format V1 restent intacts.

## Schéma indépendant

ZIP : manifest.json (format OpenDarkLivery, schemaVersion 2, documentId,
documentSha256), document.json et assets/<sha256>.rgba|png|jpg.
Le document possède identité, métadonnées, page, calque actif, guides, calques
ordonnés et table de nœuds. Chaque calque et groupe référence ses enfants par
GUID ordonnés. Un nœud possède kind, id, state, children, matrice documentaire,
verrous partiels, état aplati, pivot, style complet et métadonnées graphiques.
Les clones référencent leur source ; les textes sur chemin leur support.

Les codecs géométriques et typographiques repris sont réutilisés comme
adaptateurs de feuilles typées, pas comme sérialisation documentaire native.
Aucune enveloppe DocumentData, FormatVersion ODG, collection Nodes récursive,
ni image Base64 n'est écrite. La structure V2, ses identités, son graphe,
ses ressources binaires et sa version sont propres à ODL. Les DTO historiques
restent des intermédiaires internes de validation/reconstruction seulement.

Les pixels RGBA canoniques sont incorporés avec dimensions, DPI, orientation et
empreinte. Les originaux PNG/JPEG V1 sont conservés séparément et vérifiés.
Un original encodé valide sert directement de ressource canonique, sans doubler
ses pixels sur disque. Sans original, les grands RGBA utilisent jusqu'à quatre
blocs ordonnés de 16 Mio, chacun nommé par son SHA-256. Le plafond global de
16 millions de pixels est conservé, sans régression à quatre mégapixels.
Plusieurs encodages des mêmes pixels restent distincts et référencés par objet.
Les géométries possédées des maîtres et sous-contours conservent GUID, noms,
styles/traits complets, repères initiaux, pivots et transformations.
Une image externe liée est refusée : son lien ne peut pas être rendu autonome
sans changer sa sémantique. Types inconnus et propriétés non représentées
provoquent un refus avant écriture. Les styles complets sont enregistrés même
sur les groupes et clones, en supplément des adaptateurs historiques.

V1 : lecture stricte du contrat existant, identités/ordre/matrices/styles,
dimensions et octets images conservés. Un calque de compatibilité contient les
objets dans leur ordre. Le texte conserve explicitement la boîte et le rendu
implicite V1 (28 unités, découpe et retours à la ligne) dans le TextShape repris.
L'ouverture ne réécrit rien. Enregistrer propose une destination V2 distincte,
avec annonce du changement ; écrasement du V1 d'origine interdit.

## Protection et état documentaire

Bornes V1 conservées pour archives V1. V2 : archive 70 Mio, géométrie 4 Mio,
manifeste 16 Kio, 128 ressources raster, 16 Mio par entrée binaire, 64 Mio au total,
16 millions de pixels uniques, 10 000 nœuds, 256 calques, profondeur 32.
Maximum 256 entrées binaires et 258 entrées ZIP avec manifeste/document.
Pas d'extraction disque. Entrées étrangères/dupliquées, chemins suspects,
symlinks, champs JSON inconnus/dupliqués, valeurs non finies, GUID invalides,
références cassées/cycliques, ressources inutilisées ou empreintes incorrectes
refusés. Reconstruction détachée et vérification aller-retour avant publication.

Une seule route de projet .odl dans les commandes ODG. Les points Save/Load
historiques .odg restent refusés. Sélection/navigation/historique ne sont pas
persistés. Ouverture validée : historique vide propre. Save : point de sauvegarde
de l'état capturé, sans réinitialiser l'historique. Opérations UI sérialisées.
Temporaire exclusif dans le dossier cible, Flush(true), relecture, empreinte de
conflit, Move sans écrasement ou Replace avec secours unique, vérification finale.
Erreur : document sale et fichiers de secours conservés, jamais de suppression
préalable de la destination. Pas de promesse d'atomicité universelle du FS.

## Pré-mortem et STOP

| Risque | Prévention / STOP |
|---|---|
| Perte de propriété dans un mapper | Styles supplémentaires et comparaison avant/après reconstruction ; refus si écart non représenté. |
| Références après transfert | Résolution par GUID puis rattachement au document cible ; cycles/dangling refusés avant publication. |
| Texte V1 altéré | Mode de mise en page explicite dans le texte repris ; tests des coordonnées et du rendu. |
| Archives hostiles / budgets | Lecture bornée, graphe sans cycles et validation avant adoption ; STOP sur dépassement. |
| Faux état enregistré | Savepoint capturé, vérification conflits et archive finale ; aucun succès sur E/S échouée. |
| Régression interface | Commandes et confirmations existantes, tests Headless ciblés ; natif distinctement non testé. |
| Modification ODL actif / disque | Hashes sources/index/233 fichiers, sorties existantes réutilisées ; STOP avant substitution. |

Tests ciblés uniquement et build Release sans restauration supplémentaire.
Linux/macOS et recette native de ce raccordement ne sont pas présumés validés.

## Limites vérifiées après implémentation

Les dépassements de budget sont refusés sans troncature. Les images externes
liées doivent être incorporées explicitement avant sauvegarde. Les traits natifs
restent bornés à 0,01–100 mm ; certaines valeurs V1 autorisées par son contrat
plus large sont donc refusées avant adoption.

Le texte V1 conserve contenu éditable, boîte, couleur unie, opacité, transformations
et rendu implicite ; le redimensionnement utilise ScaleX/Y. Changer police, corps,
graisse, italique, décorations, alignement, espacements, peinture avancée, contour
ou liaison de ce texte fait refuser la sauvegarde avec le nom de la propriété.
Les textes créés dans V2 conservent toutes leurs propriétés natives. Aucun texte
n'est converti en contours ou image en secret.

Les fontes installées restent une dépendance du rendu ; aucune fonte utilisateur
n'est copiée. Sélection, caméra et historique sont transitoires. Aucun chemin source
d'image n'est écrit ; un nom d'image contenant un chemin est refusé.
