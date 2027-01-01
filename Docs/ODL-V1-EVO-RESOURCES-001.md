# ODL-V1-EVO-RESOURCES-001 — livraison locale

## Résultat

Mise à jour des ressources et du profil de **1.0.0-rc.2.consolidation001**, sans modification du code, sans recompilation, sans commit, push ni tag.

| Mesure | Résultat |
| --- | ---: |
| Références EVO du catalogue ODL | 73 |
| Dossiers officiels téléchargés, chacun avec EXT_Skin.psd | 73 |
| Originaux distincts par SHA-256 | 73 |
| Références ODL associées à un guide validé | 67 |
| Références ODL sans association démontrée | 6 |
| Dossiers officiels hors catalogue ODL actuel | 6 |
| Calques séparés extraits des originaux | 528 |
| Guides préparés et validés, catalogue et hors catalogue réunis | 72 |
| Véhicules contrôlés dans l'interface | 1 |
| Véhicules vérifiés en jeu pendant ce lot | 0 |

Les 73 dossiers publiés ne sont pas exactement les 73 références du catalogue ODL. Aucun rapprochement approximatif n'a été ajouté.

## Sources et stockage

- [Dossier officiel fourni](https://drive.google.com/drive/folders/1HNEjeu7v93STHZwPcvKS7eKVTKyLAehQ).
- [Templates Kunos](https://drive.google.com/drive/folders/1_Chr0B0DqgzDfcXlbS4mKDclIcsZbxpF).
- [Guide officiel des livrées externes EVO](https://docs.google.com/document/d/1djiHP4WTgt3l3LT41PaN7xJxW6SI4MMlRRsJNi2y-Ww/edit).

Originaux : `E:\OpenDarkLivery\Resources\EVO\<dossier officiel>\EXT_Skin.psd`.
Le manifeste `official-manifest-v1.json` et son export CSV conservent les identifiants Drive, URL, tailles, dates de modification et empreintes des fichiers. Les tailles téléchargées correspondent aux métadonnées officielles. Total des originaux : 1 301 286 382 octets.

Les calques extraits sont dans `technical\<dossier officiel>`, avec un manifeste indiquant noms, positions, dimensions, visibilité, opacité, fusion et empreintes. Ce sont des références séparées, pas des composites ni des cartes PBR inventées. Les PSD originaux et leurs groupes restent disponibles.

Extraction : lecteur PSD, rendu et validation de `consolidation001`, appelés directement. Aucun nouveau moteur. Cinquante associations ont été résolues automatiquement par le moteur ; dix-sept ont nécessité une sélection explicite du calque officiel (`SKIN_UV`, `UVs`, `UV EVO`, etc.), suivie de la même validation des pixels. Pour les PSD à variantes, `UV STD` a été retenu pour la 240Z standard et `UV Skin` pour la Supra standard. Les associations persistées permettent la découverte et l'ouverture ultérieures sans refaire cette sélection.

## Références ODL non associées

| Référence | Motif |
| --- | --- |
| Nissan Datsun 240Z (S30) — Tuned | Le PSD contient UV STD et UV GNOSE ; équivalence entre GNOSE et cette référence Tuned non établie. |
| Toyota AE86 Tuned | Aucun dossier ou profil distinct démontré pour cette variante. |
| Toyota Supra Turbo RZ V2 DRIFT | UV Skin Drift existe dans le PSD Supra ; correspondance exacte avec la référence V2 DRIFT et profil natif non établis. |
| Ferrari F2004 | Aucun EXT_Skin correspondant dans les dossiers officiels examinés. |
| Ferrari SF-25 (2025) | Aucun EXT_Skin correspondant dans les dossiers officiels examinés. |
| Mercedes-AMG GT2 (2023) | Aucun EXT_Skin correspondant dans les dossiers officiels examinés. |

Les six dossiers hors catalogue sont Morgan Super 3, Mercedes-AMG G 63, Mercedes-AMG GT 63, Mercedes-AMG A 45 S, Ferrari Purosangue et Lancia Delta HF Evo II. Leurs originaux et calques sont conservés sans création de fiche catalogue. Cinq guides passent la validation. Le calque UV du Morgan Super 3 est rejeté par le validateur commun comme vide, uniforme ou transparent ; aucune association n'est créée et le rejet n'est pas contourné.

## Contrôle ciblé EVO et préservation

Parcours graphique exécuté : accueil → EVO → ROAD → Alfa Romeo Giulia GTAm (2021) → ressources détectées → Guide UV prêt → récapitulatif → ouverture réelle de l'atelier. Guide 4096 × 4096 visible. Projet témoin enregistré et rouvert : `E:\OpenDarkLivery\Resources\EVO\qualification\Giulia-GTAm-EVO-resources001.odl`.

L'assistant d'installation s'ouvre et demande une sauvegarde garage compatible, absente pour cette Giulia sur le poste. Aucune installation de livrée en jeu n'a été déclenchée. L'association UV ne vaut pas validation en jeu.

Relecture des profils EVO existants : PNG couleur et cartes facultatives, manifeste `external_livery.json`, matériau `EXT_SKIN`, lien `car_guid`, destination `SavedGames/ACE/ExternalLiveries`. La livraison exige une sauvegarde du même modèle ; le remplacement est contrôlé et sauvegardé. Les formats et conventions sont cohérents avec le guide officiel consulté. Cette vérification de code ne constitue pas un essai d'export ou d'installation en jeu.

Les 19 associations d'autres simulateurs, les 493 entrées UV antérieures et les favoris sont conservés. L'index contient désormais 566 entrées. Les deux index antérieurs sont sauvegardés dans `state-before`. Les ressources propriétaires restent hors dépôt et hors redistribution GitHub.

## Complément : restauration des logos

Le [checkpoint GitHub local009](https://github.com/LeSireDeGrave/OpenDarkLivery/blob/checkpoint/v1.0.0-rc.2.local009/Docs/ODL-UX-GAME-LOGOS-014.md) confirme la provenance des deux logos : cache Steam local des applications 244210 et 299970. Les fichiers ne faisaient pas partie du paquet public. Les copies de qualification synthétiques ont été écartées.

Originaux retrouvés :

- AC 2014 : `C:\Program Files (x86)\Steam\appcache\librarycache\244210\logo.png`.
- PMR : `C:\Program Files (x86)\Steam\appcache\librarycache\299970\e25a983dce5276eba82f1b120e5db582b6319a57\logo.png`.

Les variantes `ac-light.png`, `ac-dark.png`, `pmr-light.png`, `pmr-dark.png` ont été restaurées par `WorkshopGameLogos.Associate` dans le dossier `game-logos` du profil actif. Leurs empreintes sont identiques aux originaux. Aucun dessin, recoloriage ou changement d'interface. Les fonds de contraste déjà prévus par le code sont conservés.

Les chemins du chargeur et le packaging local ont été vérifiés : les logos sont des données de profil persistantes, séparées de l'application et exclues du dépôt par `game-logos/`. Le sélecteur de création/association et celui de destination d'installation utilisent le même composant `WorkshopGameCard` ; les identités de ressources utilisent le même chargeur `BindGameLogo`.

Contrôle visuel ciblé des six logos dans les sélecteurs de création et d'installation : Système (Windows sombre), Clair, Sport. Après modification des fichiers pendant la première session de qualification, le rendu Clair de deux logos était incomplet ; la relance de cette instance a permis de constater les six logos correctement affichés. Le rechargement complet des ressources après cette mise à jour nécessite donc de relancer ODL. L'instance utilisateur avec la McLaren non sauvegardée a été préservée.

## Installation et traçabilité

Le raccourci `OpenDarkLivery.lnk` lance toujours `E:\OpenDarkLivery\Installations\1.0.0-rc.2.consolidation001\Application\OpenDarkLivery.Candidate.exe` avec le profil `E:\OpenDarkLivery\Installations\1.0.0-rc.1\Profil`, mis à jour par ce lot.

SHA-256 de la DLL, inchangé : `956BD64DCF0732666B403C6853AD2D7EA7D2FBA30A8F0A8AEB1D40D611BC7E6C`.

Reçu local : `E:\OpenDarkLivery\Installations\1.0.0-rc.2.consolidation001\evo-resources001-receipt.json`. Détail des associations : `E:\OpenDarkLivery\Resources\EVO\association-results-v1.json` et `.csv`. Aucune campagne exhaustive, aucune nouvelle collecte de temps ou télémétrie activée. Recette en jeu laissée à l'utilisateur comme demandé.
