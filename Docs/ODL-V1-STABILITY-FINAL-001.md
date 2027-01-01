# ODL-V1-STABILITY-FINAL-001 · local019

**GO INSTALLATION — RECETTE UTILISATEUR EN ATTENTE**

Le 21 décembre 2026 sur Pc-Gaming, la candidate privée 1.0.0-rc.2.local019 a démarré depuis OpenDarkLivery.lnk sur le Bureau. Le processus 17780 répondait lors du second contrôle, avec la fenêtre OpenDarkLivery. Sa version produit est 1.0.0-rc.2.local019+4dc358457cc6e21708e2455e0ffb6e3f9b343ccb. Le suffixe désigne la base Git, les modifications locales restent sans commit ni publication.

## Livraison

- Sources de la candidate dans Preparation/ODG-Reprise. Compilation Release isolée sous E:\OpenDarkLivery\Development\local019, SDK WebView2 Integration007C et runtime StudioRC1. Le premier essai sans chemin explicite de runtime a échoué. Compilation finale réussie en 19,99 s avec 24 avertissements et zéro erreur. Avalonia.Base installé en 12.2.2.
- Installation dans E:\OpenDarkLivery\Installations\1.0.0-rc.2.local019\Application. Contrôle des empreintes de l’exécutable, de la DLL principale, d’Avalonia.Base, de worker.py et de view.js entre la sortie et l’installation.
- Arguments de local018 conservés, dont le profil partagé 1.0.0-rc.1\Profil. La jonction Parc-local\vehicles vise E:\OpenDarkLivery\StudioData\vehicles. Inventaire de 777 dossiers, sans réimport ni qualification individuelle.
- Le raccourci Retour local018.lnk est sur le Bureau et dans le dossier de local019. Il vise l’exécutable local018 d’origine. Ce retour conserve les données du profil partagé.

## Fonds et composition

Les références locales vérifiées sont ODG 0.5.0-private.layers001b.5 (1de408e32771795d6f83bd5ce12f63505197f620) et ODV 0.5.0-private.layers001b.4 (88ddb6256432e449fc3c8cc11b4a6b6e6342c604). LayerArtwork et ArtworkComposite ont les mêmes empreintes dans les deux dépôts. ODL reprend le type de fond, les points de couleur, l’angle, la validation et les shaders Skia, ainsi que l’éditeur de points d’ArtworkProperties d’ODV. Les contrôles ODL existants gardent la gestion des masques, des groupes, des seize modes de fusion et de l’opacité.

Auparavant, la commande ajoutait un rectangle figé à la taille initiale et le double-clic était câblé sur le nom. La propriété Layer.Fill est désormais créée sous les décorations, au-dessus de la base identifiée, en une opération d’historique. Double-cliquer sur la vignette ouvre l’éditeur. Chaque point a sa palette, son alpha et un accès à la pipette du canvas. Appliquer valide le changement. Le nom reste renommable. Pour harmonisation ultérieure dans ODG et ODV, comparer le raccourci pipette par point avec retour à l’éditeur et la séparation des gestes de vignette et de renommage. Aucun changement dans ces deux dépôts.

RasterExportScene et LayerComposite rendent le fond sur la totalité du cadre, avec des coordonnées communes aux tuiles, avant les objets du calque et son masque. La sélection seule exclut les fonds. Le canvas inclut les calques sans objets. Studio reçoit les changements du document actif par StateChanged et relit CaptureLiveryPaint. Les ateliers par matériau conservent leurs calques propres. Les protections, les références UV, le traitement des îlots, les textures originales et les profils de sortie restent dans leurs circuits existants. Aucun atlas modifié.

Les archives avec fond utilisent le schéma 11 afin qu’un ancien lecteur ne supprime pas silencieusement les fonds. Sans fond, le choix du schéma antérieur est conservé. Les rectangles historiques restent des objets. Pour revenir à local018, garder une copie du projet antérieur et enregistrer les nouveaux fonds sous un autre nom. Le mécanisme local018 de réparation sous un autre nom reste en place. Aucun projet personnel ouvert ni converti pendant les tests.

## Dimensions et installation guidée

RefreshWorkshopFooter utilisait OutputSize du simulateur. La barre affiche maintenant les dimensions de travail du projet. Les dialogues indiquent la sortie séparément. Le changement de format reste explicite à l’export et ne redimensionne pas le document.

| AMS2 | Atelier, guide et PNG de travail | BODY DDS relu |
| --- | --- | --- |
| Mercedes-AMG GT3 Evo | 4096 × 6144 | 4096 × 4096 avec mipmaps |
| Porsche 963 | 4096 × 6144 | 4096 × 4096 avec mipmaps |

Le sélecteur ignorait les preuves absentes de l’index de relevés. Les deux parcours consultent maintenant les relevés, les identifiants du profil valables pour le build et les observations disponibles du projet ou du parcours. Ils vérifient la variante et le build avant mémorisation. La saisie indique comment afficher l’ID dans AMS2 et recalcule Continuer. Un numéro de course ou un ID serveur ne vaut pas confirmation. Le manifeste Steam local indique 27533203. Les deux fichiers de relevés du profil concernent des Oreca du build 25391793. Aucun slot réel Porsche ou Mercedes confirmé durant la recette. Le DDS reste exportable.

## Quatre scénarios ciblés

Exécution finale filtrée sous VSTest, cinq tests réussis en 4,4963 s. Les contrôles utilisent le projet de tests lié à Studio3D. Le lancement de la candidate installée complète ces contrôles. Aucune campagne générale.

| Scénario | Preuve et limites |
| --- | --- |
| A · Fonds | SolidFillLayerCoversPageAndCanBeRecolored a contrôlé la création sans objet, l’ordre, annuler/rétablir, le changement de cadre, les fonds uni, linéaire et radial, les points, la visibilité, le masque, l’opacité, le mode Produit et la suppression. Comparaison des pixels du composite, de la texture de prévisualisation et de la sortie. Aucun contrôle visuel du WebView ou du geste de pipette. |
| B · AMS2 | A_NativeAms2TemplatesCatalogAndDestination sur les deux PSD Reiza conservés dans artifacts/resource-pipeline001/reiza. Empreintes, guide, catalogue isolé, texte des dimensions du pied d’atelier, distribution installée, en-têtes DDS encodés, ensemble des ID admissibles, rejet des preuves hors build ou variante et refus de destination sans slot. Aucun relevé positif disponible pour les deux véhicules. |
| C · Persistance | C_NativeArchivePreservesObjectLayerAndFolderLinks a relu une archive sans fond créée en mémoire puis une archive avec dégradé, masque, groupes imbriqués, position de dossier vide et liens objet, calque et dossier. Aucun corpus historique externe rejoué. |
| D · Livraison | B_EvoRejectsAms2Source et C_RallyAndLmuKeepTheirDeliveryProfiles ont contrôlé les six profils actifs, le refus du PSD AMS2 pour la Mercedes GT2 EVO, le routage ACR et LMU, le DDS Alfa Rally 4096 × 4096 et la paire exclusive customskin.tga et customskin_region.tga non compressée. |

## Périmètre restant

| Simulateur ou modèle | Références ciblées avec résultat technique | Limite |
| --- | --- | --- |
| AMS2 | 2/2 réussies sur les ressources et la sortie | Sélection réelle de slot et installation à essayer en jeu |
| AC EVO | 1/1 rejet attendu | Import EXT_Skin.psd Kunos du modèle exact et voiture sauvegardée nécessaires au parcours natif. Aide précisée en l’absence du guide. |
| AC Rally | 1/1 export Alfa réussi | Installation et affichage en jeu hors campagne |
| LMU | 1/1 paire synthétique réussie, aucun véhicule réel | Écriture dans UserData\Liveries, sauvegarde transactionnelle et restauration non rejouées |
| AC 2014 et PMR | 0 véhicule, présence des profils contrôlée | Parcours spécifiques inchangés, hors campagne |
| Modèles personnels | 0 modèle réel, document Studio synthétique | Vérifier le matériau actif, les transparences et les zones protégées en recette graphique |

Les quatre scénarios techniques sont terminés, aucun échec final. Les références par simulateur ne dénombrent pas des véhicules physiques uniques. Les essais graphiques et en jeu restent à réaliser par l’utilisateur. Aucun simulateur lancé, aucune installation en jeu, aucune compatibilité en jeu déduite. Les autres entrées du parc sont hors campagne.

## GLOBAL-AI-TIME-001

Exports locaux versionnés dans artifacts/stability-final001/ai-time-v1.json et ai-time-v1.csv. Fenêtre partielle observée de 535,446 s, incluant 29,615 s pour l’installation et le premier contrôle du lancement. Ces durées se chevauchent et ne s’additionnent pas. Les bornes de l’intervention complète et le cumul agent ne sont pas attestés. Aucune estimation ni télémétrie.
