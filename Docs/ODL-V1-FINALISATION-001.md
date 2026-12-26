# Finalisation locale V1

## État et périmètre

Référence validée par l'utilisateur : **1.0.0-rc.2.livepreview001-fix1**. Secours : **1.0.0-rc.2.performancerender001-fix2**. La candidate **1.0.0-rc.3.finalisation001** prépare la V1 ; son numéro n'annonce aucune publication ni validation finale. Base des sources : `549517ee23e3b6cf5ce619f6fd9f3e8d31b10484`, avec les modifications locales de ce lot, sans commit.

**État B pour la recette locale : candidate prête sous réserve des limites ci-dessous. La publication externe reste bloquée tant que la fourniture des sources correspondantes de la distribution n'est pas résolue.** L'acceptation utilisateur des limites fonctionnelles ne dispense pas des obligations de redistribution.

La règle **RI-ODL-GESTION-VERSIONS-001** est ajoutée à AGENTS.md : référence, secours et une candidate temporaire ; aucun retrait des versions validées avant validation et contrôle du retour arrière. Le nettoyage précédent n'est pas recommencé. ODG, ODV et les simulateurs ne sont pas modifiés.

## Revue ciblée et classement

| Classe | Constat et traitement |
| --- | --- |
| A — blocage de préparation | Les deux exemples Studio intégrés étaient proposés même sans leurs fichiers, notamment dans un paquet excluant les modèles locaux. La découverte et la résolution vérifient maintenant le profil, le maillage, la texture et le guide. Les exemples disponibles restent visibles. Ce contrôle ne qualifie pas de nouveaux couples UV. |
| B — anomalie mineure | « À propos » n'était raccordé à aucune action. Il affiche désormais produit, version, éditeur Le Sire de Grave, GPL et assistance de ChatGPT. Aucun effet ni panneau de réglages n'est modifié. |
| B — documentation périmée | README, historique et registre restaient sur des candidates anciennes. Ils sont actualisés sans effacer les preuves historiques. Le Word de novembre est identifié comme cahier des charges historique, pas comme manuel de fonctions disponibles. |
| C — limites techniques | Ressources UV manquantes, modèles non calibrés, DDS BC3 avec en-tête DX10 non accepté, slots AMS2 à confirmer et finitions dépendant du profil. Voir la matrice ci-dessous. |
| D — évolution future | Édition directe des décorations et de la peinture sur carrosserie 3D. Aucune implémentation dans ce lot. |

Aucune nouvelle anomalie du rendu, de l'export ou de l'intégrité des projets n'a été démontrée par cette revue ciblée. Cette constatation n'est pas une garantie exhaustive. Les moteurs, caches, gestes de transformation, masques, fusions et protections sont inchangés.

Les formes, courbes, textes, images, outils de peinture, sélections, calques, groupes, masques, motifs, clones, symétries, raccords, perspectives, couleurs, historique, bibliothèques, gestionnaires, modèles personnels, showroom, exports et assistants restent présents. Les commandes Appliquer, Appliquer et fermer et Annuler conservent leurs rôles. Les limites des fonctions 3D restent celles du couple modèle–atlas, indépendamment du nom du véhicule.

## Compatibilités et niveaux de preuve

Les preuves techniques ci-dessous sont **réutilisées**, pas rejouées sur 777 dossiers. Une ressource présente, une recette sur copie et un rendu dans le Studio ne valent pas une validation en jeu. Les règles d'identité, de dimensions, de masques, de protections, de sauvegarde et de restauration des profils ne sont pas modifiées.

| Simulateur | Acquis techniques traçables | Limites et validation en jeu |
| --- | --- | --- |
| Le Mans Ultimate | Paire `customskin.tga` et `customskin_region.tga`, TGA natifs, régions, protections, transfert et restauration isolés : [préflight](ODL-V1-INSTALL-PREFLIGHT-004.md), [six témoins](ODL-V1-GAMES-QUALIFICATION-001.md). | Guide et cartes techniques exacts requis. Recette utilisateur Porsche RSR historique consignée dans le registre ; aucune extension de ce verdict aux autres véhicules. |
| Automobilista 2 | Dimensions BODY, DXT1 selon le profil, BC3/DXT5 avec alpha et zones hors couverture conservés, confirmation du masque, sauvegarde/restauration : [consolidation002](ODL-AMS2-BC3-CONSOLIDATION002.md). Huit cas techniques réussis dans ce lot antérieur. | En-tête DX10 refusé par le lecteur DXT5 ; pas de conversion forcée vers BC1. Gabarits manquants à compléter. Slot disponible à relever dans le build réel. Aucun succès global en jeu revendiqué. |
| Assetto Corsa 2014 | DDS et skin isolé de l'Abarth 500 EsseEsse, annexes et restauration contrôlées dans [local027](ODL-V1-GAMES-QUALIFICATION-001.md). | Ressources et nom de texture propres au véhicule. Aperçu Abarth non calibré ; finitions du Studio non assimilées à un export natif. Recette en jeu non attestée pour ce témoin. |
| Assetto Corsa EVO | 73 PSD officiels locaux, 67 références associées ; profil PNG, EXT_SKIN, external_livery.json, car_guid et garage compatible : [ressources EVO](ODL-V1-EVO-RESOURCES-001.md). Export et restauration isolés de la Porsche Cup dans local027. | 240Z Tuned, AE86 Tuned, Supra V2 Drift, Ferrari F2004, Ferrari SF-25 et Mercedes-AMG GT2 restent non associés. Pas de nouvelle recherche ni association inventée. Une sauvegarde garage du bon modèle reste nécessaire. |
| Assetto Corsa Rally | DDS et cartes du profil, manifeste, installation et restauration isolées dans local027. | Validation utilisateur en jeu de la Peugeot 306 II Maxi consignée dans [le lot 011](ODL-3D-FORM-011.md). La géométrie 3D de ce modèle et les autres véhicules ne sont pas qualifiés par ce verdict. |
| Project Motor Racing | ZIP, XML, textures, vignettes, identité, CRC et restauration isolée de la Porsche Cup dans [local027](ODL-V1-GAMES-QUALIFICATION-001.md). | Profil exact et activation du mod requis. Finitions Studio non promises dans l'export natif. Recette en jeu non attestée pour ce témoin. |

Les modèles personnels conservent leur importation et l'export générique. L'installation native reste protégée lorsque la correspondance UV n'est pas prouvée. Aucun jeu lancé ni livrée installée dans un simulateur par ce lot.

## Documentation et ergonomie

Le [manuel dans README](../README.md#manuel-utilisateur-de-la-référence-v1) complète le guide existant : premiers pas, choix du jeu/véhicule, dessin, peinture, calques, masques, couleurs, motifs, répétitions, clones, transformations, symétrie, raccords, importation 3D, showroom, sauvegarde, bibliothèques, export, installation et dépannage.

Le glossaire embarqué conserve son format, ses liens et ses illustrations de fusion. **79 termes, dont les 16 modes de fusion dans l'ordre exact du moteur**, avec explications de leurs différences, usages et limites. Atlas, îlots, matériau, canal, alpha, région, DDS, BC1, BC3/DXT5, TGA, projection, cisaillement, raccord, clone et couverture sont couverts. Les thèmes et les logos du profil ne changent pas. Recherche, croix d'effacement et réinitialisation utilisent toujours LibraryFilterActions. La distinction Actualiser/Réinitialiser est documentée.

Les captures nouvelles d'aide et d'identité sont à l'échelle Windows observée de 100 %. Pas de nouvelle qualification à 150 % ; les comportements de mise à l'échelle et les preuves antérieures des fenêtres inchangées sont réutilisés, sans inventer une validation ergonomique de la nouvelle fenêtre à 150 %.

## Compilation et contrôles

**Une compilation applicative Release, réussie : zéro erreur, zéro avertissement.** Un défaut d'apostrophe du lanceur PowerShell a été corrigé avant toute exécution de dotnet ; il ne constitue pas une compilation supplémentaire. Initialisation, portée, nullabilité, raccordement du menu, ressources TSV, références et gestion du dialogue ont été relus avant compilation. Aucun moteur d'export n'est modifié.

| Parcours | Résultat et portée |
| --- | --- |
| 1 — édition | Copie McLaren, perspective, applications successives sans fermeture, application et fermeture, annulation du brouillon, Annuler/Rétablir et zoom 931 % : contrôles ciblés réussis. Pas de nouvelle mesure de performance ni campagne de zoom. Les déplacements et concordances atelier/export inchangés réutilisent les preuves performancerender001-fix2. |
| 2 — persistance | Copie enregistrée puis rouverte : 9 calques, 48 objets et réglage de perspective conservés. Original personnel non écrasé. |
| 3 — export natif | Preuves existantes réutilisées : aucun composant d'export modifié. Pas de nouvel export natif ni installation en jeu. |
| 4 — démarrage et distribution | Centre d'aide, nouvel article BC3/DXT5 et À propos contrôlés. Le premier sélecteur de fenêtre du banc utilisait une apostrophe droite ; le titre réel normalisé utilise « d’aide ». Ce défaut du banc a été identifié sans correction ni recompilation applicative. Installation et démarrage du paquet sans parc personnel contrôlés en isolation ; absence des exemples indisponibles vérifiée. |

Les résultats de compilation, captures et contrôles restent dans le dossier local ignoré `artifacts/finalisation001`. Ils ne constituent pas une recette utilisateur finale.

La désinstallation isolée a conservé le profil témoin et un fichier personnel placé hors manifeste. Le paquet final ne change ensuite que l'encodage du script PowerShell pour Windows PowerShell et la documentation distribuée ; ses 1 492 fichiers applicatifs sont ceux du paquet contrôlé.

La candidate a été installée localement et son lancement réel a été vérifié : fenêtre OpenDarkLivery répondante. Le raccourci officiel est actualisé en place ; sa propriété d'icône et ses arguments de profil restent identiques. Les empreintes des deux versions validées, de leurs capture.py, des références protégées et des données témoins vérifiées avant déploiement sont inchangées. Les 777 dossiers automobiles et la jonction physique commune sont conservés. Aucun nettoyage des deux références n'est effectué.

## Distribution et licences

Le paquet Windows x64 est une **archive ZIP avec installateur PowerShell**, pas un setup EXE/MSI signé. `Scripts/Preparer-Distribution.py` utilise seulement des binaires Release disponibles ; il n'appelle ni dotnet, ni restore, ni publication. Le manifeste contrôle les empreintes des fichiers. `Installer-Distribution.ps1` installe par utilisateur, conserve les versions précédentes et reprend le profil du raccourci existant quand il est renseigné. La désinstallation retire uniquement les fichiers du manifeste encore identiques, conserve les fichiers personnels et le profil, et restaure le raccourci précédent si sa cible existe.

Prérequis : Windows x64, runtime .NET 10 x64, WebView2 pour le Studio. Le paquet exclut les véhicules personnels, gabarits officiels, textures de jeux, modèles d'exemple Zhonghua et Formula K, logos de tiers du profil, projets, captures, diagnostics et PDB. Les catalogues techniques d'intégration restent distincts des ressources automobiles. Le programme conserve GPL-3.0-or-later et les notices des composants. Les droits d'auteur et crédits historiques ne sont pas remplacés par le nom de l'éditeur.

**Réserve obligatoire avant diffusion externe :** le paquet ne fournit pas encore une archive complète et vérifiée des sources correspondant à tous ses binaires GPL/LGPL. Pour ODL et OpenDark.VectorCore, voir GPLv3 §6, texte dans LICENSE : une publication binaire doit organiser l'accès aux sources correspondantes selon l'option retenue. Pour la bibliothèque `Engine/resources/app/python/libglib-2.0-0.dll`, le texte fourni `Engine/resources/app/licences/glib2/COPYING`, LGPL-2.1 §4, impose les conditions de mise à disposition du source correspondant lors de la redistribution de la bibliothèque en code objet. Le simple fichier COPYING ne remplit pas cette obligation ; la provenance/version et l'archive source exactes de ce runtime n'ont pas été assemblées et vérifiées par ce lot. Les autres bibliothèques du runtime devront être incluses dans cette même vérification de sources, sans nouvelle collecte des ressources automobiles.

Cette réserve concerne la publication, **pas l'utilisation locale autorisée**. Aucun interdit juridique n'est déduit du seul fait qu'un dépôt est privé, et aucune autorisation individuelle supplémentaire n'est demandée pour les composants dont la licence couvre déjà l'usage. Aucune mise en ligne du binaire ou du dépôt n'est effectuée. L'empreinte finale du ZIP est fournie à côté de l'archive dans son fichier `.sha256`.

Archive locale : `OpenDarkLivery-1.0.0-rc.3.finalisation001-win-x64.zip`, 80 582 714 octets. SHA-256 : `22d81c460f8bda70c58aec0d6cd9fe03c3f3a9fbe7c718f9051fbb50c555bd6e`.

## Recette utilisateur restante

Accepter ou refuser les limites des profils, vérifier le parcours de création habituel, la lisibilité à son échelle Windows et le rendu des livrées en jeu. La candidate ne devient la référence qu'après confirmation explicite. La version livepreview001-fix1 et le secours performancerender001-fix2 doivent rester disponibles jusque-là. Aucun commit, push, tag ni Release GitHub n'est réalisé.
