# Studio 3D officiel d’OpenDarkLivery

**Décision soumise à validation · 1.0.1-rc.2 · PC Gaming Windows 11 · 27 décembre 2026.**

**ODL démarre avec le paquet Studio 3D désactivé.** Le raccourci officiel de la rc.2 utilise déjà `--no-desktop-extension` et la fenêtre a été observée ouverte et réactive lors de la stabilisation. Ce mode conserve un atelier de projection 3D intégré à l’application. Retirer aujourd’hui ses sources ou son runtime compromettrait des parcours existants, notamment les projections historiques et la couverture UV du catalogue. La cible proposée conserve le document, les gabarits et l’export dans ODL et fait du Studio un consommateur facultatif de ces services.

Analyse en lecture seule fondée sur les projets de compilation, les parcours source, le journal Release rc.2 et les qualifications antérieures. Les contrôles proposés ci-dessous sont destinés aux futurs lots. [Audit de référence](ODL-V1-CODE-AUDIT-001.md) · [Description historique du paquet](ODL-EXTENSION-STUDIO-3D-002.md)

## 1. Architecture actuelle

| Parcours | Composition et dépendances observées |
|---|---|
| Application principale | `OpenDarkLivery.Candidate.csproj` compile Core, Services, Views, ViewModels et Viewport. Son import de `StudioProduct.targets` ajoute les fichiers de StudioProduct, les symboles produit/007, WebView2, le script UV, le moteur Python et les ressources du parc. Même avec le paquet désactivé, cette distribution dépend à la construction des ressources Studio. |
| Paquet facultatif | `Studio3D/OpenDarkLivery.Studio3D.csproj` compile sous `ODL_STUDIO_3D` les sources du shell, du Core et des services communs, puis ses propres implémentations. Il dépend de la construction de la candidate avec `ReferenceOutputAssembly=false`. Le code commun est maintenu dans les mêmes fichiers mais compilé dans deux assemblages, avec des branches différentes. |
| Démarrage | `Program.Main` interprète le commutateur de contournement en première position. Sinon, `DesktopExtensionStartup.Select` exige exactement une extension de session chargeable. `Load` revérifie l’empreinte approuvée, résout l’assembly et instancie le type du manifeste dans le contexte .NET par défaut. En l’absence de candidat unique ou en cas d’échec de chargement pris en charge, le shell principal continue. |
| Session Studio | Le manifeste déclare `odl.studio3d`, version de paquet `0.5.0`, API `1.0`, capacité `desktop.session`. `StudioDesktopExtension.Run` configure la session et appelle le `Program.Main` **compilé dans le paquet**. Le garde `!ODL_STUDIO_3D` empêche la récursion. L’installation, l’approbation et l’activation relèvent du gestionnaire d’extensions. Le changement de session prend effet au lancement suivant. Le raccourci rc.2 force le socle même si le paquet a été activé dans le profil. |
| Extensions de commandes | Parcours distinct. `PluginWindowHost` relie fenêtre, sélection et document à `PluginRuntime`. `PluginLoadContext` partage le SDK et les contrats documentaires. Les commandes déclarent leurs capacités. La passerelle expose la capture et l’insertion transactionnelle d’un groupe vectoriel. L’extension de session utilise un autre chargeur et son contrat `Run` ne reçoit aucun service documentaire. |

**Dépendances circulaires.** Les références de projets examinées vont du Studio vers la construction de la candidate et des deux cibles vers leurs dépendances communes. La candidate charge le paquet par son manifeste à l’exécution. Il existe une boucle fonctionnelle voulue entre sélection 3D, commande documentaire, composition 2D et nouvel aperçu. Son contrôle repose sur la révision du document et l’acquittement du rendu. Une référence de la candidate à l’assembly Studio ou un second historique dans le moteur introduirait un couplage supplémentaire.

[Projet principal](../Preparation/ODG-Reprise/OpenDarkLivery.Candidate.csproj) · [Composition produit](../Preparation/ODG-Reprise/StudioProduct/StudioProduct.targets) · [Projet Studio](../Preparation/ODG-Reprise/Studio3D/OpenDarkLivery.Studio3D.csproj) · [Chargeur de session](../Preparation/ODG-Reprise/Services/Plugins/DesktopExtensionStartup.cs) · [Point d’entrée Studio](../Preparation/ODG-Reprise/Studio3D/StudioDesktopExtension.cs) · [Contrats du SDK](../Preparation/ODG-Reprise/PluginSdk/OpenDark.PluginSdk/PluginContracts.cs)

## 2. Architecture cible proposée

**Un processus ODL propriétaire du document, une session d’édition, un historique.** Le socle garde les commandes validées, la composition 2D, la lecture/écriture des projets et les profils de sortie. L’extension officielle fournit les outils et vues 3D. Elle demande une capture cohérente au socle et soumet ses modifications à la transaction existante. ODL vérifie la cible, la révision, les verrous et les dépendances avant application. Le résultat validé alimente les deux vues.

Le manifeste, la distribution ZIP, l’approbation d’empreinte et le redémarrage constituent le premier mécanisme d’activation à conserver. Faire évoluer les contrats par capacités au fil des usages effectivement migrés. Distinguer version du paquet, compatibilité du SDK et versions de scène lisibles. Un paquet incompatible doit laisser ouvrir le socle. Le chargement actuel prend en charge certaines erreurs avant `Run` ; une exception du moteur après cet appel ne bénéficie pas du même repli. La cible doit pouvoir détacher une vue ou arrêter son worker, présenter la cause et rendre la main à l’éditeur sans appliquer une commande incomplète.

**Autorité du gabarit.** Dès qu’un gabarit officiel est associé au véhicule, ODL conserve son identité, ses dimensions, ses canaux et ses cartes techniques pour la création et l’export. Le modèle personnel fournit une visualisation. Si la correspondance véhicule–atlas–matériau–canal échoue, afficher l’état expérimental et suspendre les gestes qui exigent cette correspondance. Le créateur peut poursuivre en 2D. Un aperçu réussi ne qualifie ni l’association ni le résultat dans le simulateur.

## 3. Composants à réutiliser

| Responsabilité | Existant et frontière proposée |
|---|---|
| Composition et édition | `Core.Document`, hiérarchie des objets, calques et groupes, sélection, historique, couleurs, dégradés, alpha, masques, effets et images. Le viewport et `RasterExportScene` produisent les pixels. `StudioDocument.StudioScene/StudioPixels` s’appuient déjà sur cette composition. La 3D doit demander les mêmes pixels pour un même état documentaire. |
| Bibliothèques, UV et sorties | `PersonalLibraryStore` porte les entrées graphiques et leurs archives. `UvLibrary`, `RasterUvCoverage`, les profils de jeu, les commandes d’export et d’installation restent disponibles en 2D. La couverture UV d’un maillage confirmé peut servir à la peinture sans ouvrir un aperçu. Conserver cette lecture minimale dans le socle. |
| Import, matériaux et textures | Le lecteur C# `StudioModel` charge OBJ/MTL, glTF et GLB, résout les ressources relatives et lit les modèles incorporés. `StudioModel.Packaging` constitue le paquet autonome. Dans le produit, `PersonalModel` et `vehicle_uv.py` préparent le GLB, les matériaux, les canaux, les images de guide et de masque, l’atlas et les données de faces. Les fiches, variantes, associations par simulateur et révisions restent identifiables séparément des ressources du catalogue. |
| Studio de projection intégré | `StudioPane` observe la révision visuelle, regroupe les mises à jour et traite les réponses du rendu. `StudioHost` héberge WebView2 ; la page locale et Three.js affichent le modèle et les textures. Les messages JSON transportent commandes et événements de sélection. `ProjectionWorker` sérialise ses requêtes JSON par ligne vers `worker.py pipe` via les flux du processus ; délai de 90 s, arrêt sur expiration et redémarrage possible à la requête suivante. `PersonalModel.Analyse` lance séparément `vehicle_uv.py` pour produire les fichiers d’analyse. |
| Services déjà propres au paquet | `Studio3D/Implementation` contient notamment la projection de peinture sur surfaces, le rendu d’aperçu, le showroom OpenGL, le rendu média, les opérations de maillage/UV, AutoMesh et ODL Connect pour Blender. Réutiliser leurs points d’entrée pour les futurs modèles du studio, en conservant la provenance des ressources et le caractère explicite de l’import. |
| Persistance | `OdlGraphMapper` capture et restaure le modèle incorporé, les atlas, la présentation et le lien Blender. `OdlArchive` vérifie manifeste, empreintes et ressources et accepte les schémas 1 à 12 suivant le contenu. Les recettes de projection et certains marqueurs historiques dépendent de symboles de compilation. `StudioArchive.Repair` traite certains caches dérivés absents sous conditions strictes. Les originaux et cartes protégées restent indispensables. |

[Composition Studio](../Preparation/ODG-Reprise/StudioProduct/StudioDocument.cs) · [Synchronisation](../Preparation/ODG-Reprise/StudioProduct/StudioPane.cs) · [Hôte et worker](../Preparation/ODG-Reprise/StudioProduct/StudioHost.cs) · [Persistance](../Preparation/ODG-Reprise/Core/Persistence/OdlGraphMapper.cs) · [Lecture des archives](../Preparation/ODG-Reprise/Core/Persistence/OdlArchive.cs)

## 4. Composants restant à découpler

1. **Lecture des projets de projection.** La candidate produit reconnaît `OpenDarkLivery.Projections.v1`, `007B-preview` et `007C-preview` sous les symboles 007. Le projet de l’extension ne définit pas ces symboles et sa branche générale exige le marqueur `OpenDarkLivery`. Un projet à marqueur de projection peut donc être refusé avant lecture du document dans cette session. Rendre ce lecteur commun avant de déplacer le Studio. Si des données ne peuvent pas être conservées à la sauvegarde, refuser la réécriture et conserver l’original.
2. **Session et fenêtre.** Les classes partielles de `MainWindow` relient atelier, onglets, profil, sélection, contrôles et rendu. La session de remplacement recompile ce shell. Déplacer progressivement les vues spécifiques derrière le contrat, en gardant un seul propriétaire de la fenêtre documentaire. La passerelle vectorielle actuelle ne couvre ni les textures, ni la sélection de faces, ni les finitions.
3. **Ressources et droits d’écriture.** Séparer consultation des fiches et demande de modification. La décision de propriété, le contrôle des dépendances, la synchronisation des noms et les révisions d’import doivent garder une implémentation unique. Le moteur d’aperçu n’a besoin que des ressources de la cible autorisée.
4. **Rendu et calcul.** `RenderProvider.Create` et `StudioRenderer` forment une frontière existante pour l’affichage. La sélection, le calcul UV, la projection et la composition des textures ont des cycles de vie distincts. Conserver les identifiants de faces, matériaux, canaux et révisions dans leurs échanges. Libérer abonnements, contrôleur et worker à la fermeture de la vue.

## 5. Les six avertissements de la Release rc.2

Source exclusive du relevé : sortie conservée du `dotnet build OpenDarkLivery.slnx -c Release --no-restore` du lot de stabilisation, résultat du 27 décembre à 10 h 19 min 38 s UTC. La synthèse répète les diagnostics ; elle compte **six avertissements distincts, zéro erreur**, tous rattachés au projet `OpenDarkLivery.Studio3D.csproj`. Le journal rc.1 ne sert pas à ce relevé. Les usages ci-dessous proviennent ensuite de la lecture des sources.

| Diagnostic et emplacement dans Preparation/ODG-Reprise | Fonction prévue et usage réel | Traitement recommandé lors du découplage |
|---|---|---|
| CS0649 · `MainWindow.LibraryActions.cs:70` · `CardActions.Dependencies` | Cherche les projets, ressources et associations qui empêchent l’effacement. `Remove` le consulte avant le dialogue puis avant la suppression. Renseigné par la bibliothèque de modèles du produit, absent dans la compilation du paquet. | Conserver le double contrôle auprès du propriétaire des ressources. Important pour A01. |
| CS0649 · même fichier, ligne 71 · `DeleteOwned` | Exécute la suppression définitive des copies après confirmation. Dans la candidate il appelle `DeleteOwnedModels`. Dans le paquet sa valeur nulle retire cette action du dialogue. | Exposer l’action uniquement quand le service de propriété et de récupération est disponible. |
| CS0649 · même fichier, ligne 72 · `Forget` | Après suppression définitive et sauvegarde des cartes, retire les identifiants concernés des favoris du produit. Le simple retrait utilise `SetHidden`, ce qui permet la restauration. | Garder les préférences et la distinction entre masquer, restaurer et effacer dans la bibliothèque. |
| CS0649 · même fichier, ligne 73 · `CanDelete` | Test d’éligibilité de chaque carte avant de proposer l’effacement. Le produit vérifie la présence d’un import sans clé de registre. Le paquet ne fournit aucun prédicat. | Conserver le refus par défaut et le contrôle de propriété physique au moment de l’opération. |
| CS0169 · `MainWindow.RasterPaint.cs:646` · `_catalogUvError` | Mémorise le détail d’un échec de lecture de couverture UV du catalogue. Affecté dans `GetUvCoverage` sous `ODL_STUDIO_PRODUCT`, lu par les contrôles `FinishProof`. Ces usages sont absents du paquet. | Rattacher le diagnostic au résultat facultatif de couverture UV quand cette frontière sera extraite. Conserver le détail pour la qualification. |
| CS0649 · `MainWindow.WorkshopTabs.cs:31` · `WorkshopGroup.Frame` | Porte la fenêtre native commune aux ateliers. Les onglets la consultent pour afficher, activer et fermer les pages. `CreateDesktopFrame` l’affecte dans la branche produit Windows ; ailleurs le shell utilise sa fenêtre courante. | Conserver la gestion de fenêtre côté hôte et vérifier activation et fermeture de deux ateliers après extraction. |

[Actions de cartes](../Preparation/ODG-Reprise/MainWindow.LibraryActions.cs) · [Affectations produit](../Preparation/ODG-Reprise/StudioProduct/StudioLibrary.cs) · [Couverture UV](../Preparation/ODG-Reprise/MainWindow.RasterPaint.cs) · [Fenêtre des ateliers](../Preparation/ODG-Reprise/MainWindow.DesktopFrame.cs)

## 6. Matrice de non-régression

Les preuves rc.2 concernent les scénarios isolés de stabilisation. La recette Windows V1 couvre des gestes réels dans la version publiée. Une observation rc.1 reste attachée à cette version. Les autres lignes indiquent le niveau de preuve disponible pour cette analyse.

| Fonction | Responsable et dépendances critiques | Qualification connue | Risque | Contrôle minimal après modification |
|---|---|---|---|---|
| Démarrage 2D et activation | Program, gestionnaire, empreinte, profil, shell | Fenêtre rc.2 observée en mode socle. Bascule complète rc.2 non qualifiée | Élevé | Même profil, ouvrir un document paquet absent, puis activé et désactivé au redémarrage. Vérifier la session réellement ouverte. |
| Création, calques, groupes et historique | Document, viewport, sélection, verrous, historique | Recette V1 multidocument, annulation et réouverture | Élevé | Éditer un objet groupé, annuler/rétablir, rouvrir ; conserver ordre et verrous. |
| Dégradés, transparence, effets, masques et images | Composition 2D, ressources et RasterExportScene | Audit statique ; témoin texte/calques rc.1 | Élevé | Comparer les pixels d’une même composition masquée et semi-transparente avant/après, aperçu et export. |
| Bibliothèque graphique | PersonalLibraryStore, archives, catégories et budget mémoire | A03 rc.2 réussi | Élevé | Restaurer une entrée dans une bibliothèque vide ; vérifier l’ancienne archive après refus. |
| Modèles, fiches, matériaux et associations | PersonalModel, StudioLibrary, UvAssociations, stockage et préférences | A01, A02, A04, A05 rc.2 réussis | Élevé | Selon le changement, renommer après association concurrente, réimporter un compagnon modifié ou vérifier le retrait sur copie isolée. |
| Gabarit officiel, profil et sortie simulateur | UvLibrary, profil de jeu, guide, couverture, cartes techniques, export/installateur | Audit et qualifications par profil ; aucun verdict en jeu ajouté en rc.2 | Critique | Associer un modèle UV incompatible, exporter vers un dossier isolé et comparer guide, dimensions, cartes et fichiers au témoin 2D. |
| Incorporation et anciens projets | StudioModel, OdlAttachment, mapper, archive, marqueurs 007 | A06 rc.2 réussi sur sous-dossier, paquet et lien extérieur ; anciens marqueurs entre sessions examinés statiquement | Critique | Ouvrir un ancien projet de projection et un projet autonome dans chaque mode ; éditer en 2D, rouvrir et comparer recettes, identifiants et empreintes des pièces. |
| Sélection de surface, projection et finitions | StudioPane, géométrie UV, worker, calque cible et révision visuelle | Rendu témoin rc.1 ; synchronisation et acquittement repérés dans le code | Élevé | Sélectionner une face, projeter, annuler ; vérifier cible, canal, nombre d’entrées d’historique et dernière révision affichée. |
| Showroom, AutoMesh et Blender | Services du paquet, GPU, maillage, atlas et lien Blender | Implémentations présentes ; qualification fonctionnelle rc.2 non établie | Élevé | Si touché, rouvrir un modèle personnel témoin ; vérifier empreinte, caméra ou lien concerné, puis fermer la vue et poursuivre en 2D. |

Au jalon V1, appliquer la qualification multivéhicules et multisimulateurs du projet. Distinguer aperçu, relecture de l’export, installation isolée et constat dans chaque jeu. Un témoin de rendu ne suffit pas pour qualifier le parc.

## 7. Compatibilité multiplateforme

| Plateforme | Situation et condition de qualification |
|---|---|
| Windows 11 x64 | Poste de référence. WebView2, fenêtre native HWND, Python embarqué et bibliothèques natives Windows participent à des parcours distincts. La rc.2 apporte la preuve du lancement du socle et des six scénarios isolés. L’activation de la session Studio complète et sa parité fonctionnelle demandent leur propre preuve. |
| Linux | Le socle vise .NET/Avalonia. Le runtime produit attend notamment `python.exe`, WebView2 et des ressources Windows. Le paquet utilise aussi des composants natifs selon les outils. Prévoir détection par capacité, backend d’affichage utilisable, exécutables et bibliothèques adaptés au système. Vérifier la casse des chemins sur le volume réel. |
| macOS | Mêmes frontières document/rendu à conserver. Qualifier séparément architecture processeur, backend graphique, runtime Python, bibliothèques natives et volumes sensibles ou insensibles à la casse. Le lancement Windows ne fournit aucune preuve sur macOS. |

La première qualification de chaque plateforme porte sur l’ouverture, l’édition et la sauvegarde 2D sans moteur disponible. La qualification de chaque capacité 3D vient ensuite, avec un motif d’indisponibilité explicite. Le support d’un simulateur dépend également des ressources et de l’environnement d’exécution accessibles.

## 8. Plan de migration progressif

Chaque étape ci-dessous constitue un futur lot à autoriser. La candidate actuelle sert de référence de comparaison.

1. **Figer les comportements de référence.** Sélectionner parmi les fixtures existantes un projet 2D, un projet de projection historique et un projet à modèle incorporé. Consigner ce que chaque session ouvre, conserve et exporte. Identifier les gestes disponibles uniquement dans l’atelier produit ou dans le paquet.
2. **Unifier la conservation documentaire.** Rendre le lecteur des marqueurs et la conservation des recettes accessibles aux deux sessions. Garder les règles de validation et de réparation des seuls caches dérivés. Autoriser la migration suivante après un aller-retour sans perte des pièces et des liens.
3. **Définir l’accès aux services communs.** Partir des contrats documentaires et des transactions existantes. Ajouter uniquement les capacités nécessaires au premier geste migré, par exemple lire le guide et la texture composée, puis demander une projection sur une cible identifiée. Conserver les protections A01 à A06 et l’historique de l’hôte.
4. **Migrer un parcours vertical.** Commencer par visualiser en lecture seule un modèle qualifié, puis migrer sélection, projection et finitions geste par geste. Conserver l’ancien point d’entrée jusqu’à comparaison des résultats. Vérifier aussi fermeture de vue, erreur du moteur et reprise de l’édition 2D.
5. **Achever la séparation de distribution.** Après parité, retirer du chemin de construction et de démarrage 2D les dépendances exclusivement 3D. Faire évoluer le paquet avec une plage de contrats documentée et des moteurs détectés par plateforme. Conserver le lancement du socle et le paquet antérieur comme voies de retour.

## 9. Complexité et critères de passage

| Étape | Complexité | Principal facteur et décision de passage |
|---|---|---|
| 1 · Références | Faible à moyenne | Fixtures déjà présentes. Identifier explicitement les formats et les gestes dont la preuve manque. |
| 2 · Persistance commune | Élevée | Branches de compilation, anciens marqueurs, pièces partagées et caches dérivés. Exiger conservation après modification 2D. |
| 3 · Contrats | Moyenne à élevée | Révisions, verrouillages, affinité du fil graphique et ressources volumineuses. Faire passer le premier geste par une seule transaction. |
| 4 · Parcours 3D | Élevée | Identité des faces, durée de vie du rendu, révisions et retour utilisateur. Comparer les pixels et les gestes pertinents avant bascule. |
| 5 · Distribution | Élevée pour les trois plateformes | SDK, binaires natifs, Python et backend graphique ont des cycles différents. Qualifier séparément socle, paquet, version incompatible et retour arrière. |

## 10. Conséquences pour A07 à A12

| Suite de l’audit | Décision architecturale recommandée | Témoin ciblé à réutiliser ou préparer |
|---|---|---|
| A07 · Admissibilité des matériaux | Centraliser la règle utilisée par l’atlas, le classement manuel et la commande carrosserie. Garder le veto technique et les catégories historiques. | Même surface aérodynamique avant/après confirmation ; vitrage toujours protégé. |
| A08 · Mémoire des images | Faire consommer à StudioArtwork le budget mémoire et les règles de décodage du socle. Compter aussi les buffers temporaires de conversion et de redimensionnement. | Image non carrée avec alpha/orientation et refus anticipé d’une conversion hors budget. |
| A09 · Export sur le fil UI | Conserver la capture cohérente sur le fil requis ; confier l’écriture et le vidage des octets produits au service commun hors UI. Garder confirmation et remplacement atomique lorsqu’applicables. | Même contenu exporté, interface disponible pendant l’écriture, erreur de destination remontée. |
| A10 · Casse des chemins UV | Faire porter la comparaison de chemins par UvLibrary. Distinguer identité physique et égalité de contenu, conserver la lecture de l’index Windows existant. | Deux noms différant par la casse sur volume sensible ; même index historique sur volume insensible. |
| A11 · Orientation des bandes glTF | Aligner le diagnostic Python sur la parité déjà appliquée dans StudioModel.Gltf. Préserver la numérotation des faces et identifier les caches dérivés à recalculer. | Une bande UV cohérente et une face réellement inversée ; même face sélectionnée après réouverture. |
| A12 · Versions documentaires | Rattacher la documentation à la sélection effective de schéma dans OdlArchive, indépendamment de la version commerciale du paquet. | Documenter un calque rempli V11 et un effet ou masque relevant de V12. |

**Validation demandée.** Confirmer que le premier futur lot doit porter sur la conservation documentaire entre les deux sessions, avant toute extraction du rendu. Cette priorité permet de vérifier le retour à l’éditeur 2D sur les projets existants avant de changer leur parcours de création.
