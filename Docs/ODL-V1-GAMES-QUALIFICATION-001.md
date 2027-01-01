# ODL-V1-GAMES-QUALIFICATION-001 — local027

Release Windows 1.0.0-rc.2.local027, Avalonia 12.2.2, issue de `0fea59d56918e6876c3e2c373636db141f5557ce`. Compilation sans erreur ni avertissement. Aucun changement du moteur ou de l’interface. Le banc Q2 temporaire a été adapté au cadre actuel et limité à une variante par véhicule.

## Recette utilisateur

Dans `E:\OpenDarkLivery\Development\local027\Temoins`, ouvrir le fichier ODL du sous-dossier indiqué, choisir la variante **ODL027** et contrôler la texture finale. Les 19 fichiers des dossiers Export ont été relus et leurs SHA-256 comparés aux journaux. Les installations et réinstallations ont été faites sur copies. Les témoins doivent encore être installés pour apparaître en jeu.

| Dossier et véhicule | UV, ressources et fichiers vérifiés | Installation et geste à effectuer |
|---|---|---|
| AC · Abarth 500 EsseEsse | KN5 local, aperçu GLB non calibré, CAR_Livrea, TEXCOORD_0. SkinBase_DEFAULT.dds BC3 2048². | AcDelivery et restauration sur skin isolé. Huit annexes conservées sur copie du skin 0_white_scorpion. Dans Installer, choisir abarth500 et créer ODL027 sous content/cars/abarth500/skins. Contrôler la carrosserie dans le showroom. |
| Rally · Peugeot 306 Maxi | Peugeot306IIMaxi_Body. DDS 4096², body_livery_albedo BC3 avec alpha, window_livery_albedo transparent, coat_mask BC1, metallic et roughness BC4, icon.png et livery.json. | RallyDelivery avec réinstallation et restauration. Choisir la 306 dans Installer, vérifier Documents/My Games/acr/Liveries/Peugeot306IIMaxiKitCar puis les vitres et la peinture dans le garage. |
| LMU · Porsche 911 RSR-19 | Template_GTE_PorscheRSR.psd. Uniquement customskin.tga et customskin_region.tga, 4096², 24 bits, type 2 non compressé. | Showroom détecté, paire installée sur copie. Dans le showroom GTE de la RSR, utiliser Installer vers UserData/Liveries après contrôle de la sauvegarde de la paire existante. Vérifier les régions. |
| AMS2 · Mercedes-AMG GT3 Evo | Ancien guide réduit refusé. PSD Reiza AMS2_merc_amg_gt3_evo_template vérifié par empreinte, guide 4096 × 6144, body.dds 4096² DXT1, 13 niveaux. | **Slot réel bloqué** sur le build 27533203. Le BLOCK du journal correspond à la liste vide du banc. Le contrôle complémentaire sur copie du XML a installé deux fois odl-body-54.dds et mercedes_amg_gt3_evo.xml. Le 54 réel contient PUMA #73. Les 51–56 sont occupés. Relever un numéro disponible avec -showLiveryIDs puis le confirmer dans Options du jeu avant installation. |
| EVO · Porsche 911 GT3 Cup 992 | Porsche_992_GT3_Cup, EXT_SKIN, external_livery.json et PNG 4096² EXT_Skin_C et D RVB, R, M, CC et CR RVBA. | Garage isolé, réinstallation et restauration. Sélectionner la sauvegarde ks_porsche_992_gt3_cup dont l’identifiant commence par 4b4a56bd dans ACE, vérifier ExternalLiveries et les reflets. |
| PMR · Porsche 911 GT3 Cup 2022 | Guide Porsche_911_GT3_Cup_2022. ZIP PMR1_odl_9be16aed6b0f8c0b4dd701cce6ac92d8, CRC et identité relus, modDesc.xml, XML de livrée, DDS albédo 4096², ARM 2048², vignette 2048 × 1024 et icône 512². | Profil et dossier mods contrôlés, ZIP réinstallé en isolation. Installer le ZIP dans Documents/My Games/ProjectMotorRacing/mods puis activer le mod et choisir ODL027 sur la Cup. |

## Portée

Les six copies ont reçu texte, formes, emblème vectoriel et huit finitions, puis ont été sauvegardées et rouvertes avec contrôle des valeurs par cible. Le banc a exercé le préflight d’export et les services de livraison. Les dialogues complets et les six jeux restent à vérifier par l’utilisateur. Seule l’Abarth a été ouverte en Studio pour ce lot. Le contrôle GPU de synchronisation a réussi et la suppression du calque coloré a restauré l’empreinte initiale. Pour les cinq autres, le contrôle du support 2D ne qualifie aucun couple modèle 3D–UV. L’absence de guide en jeu et le rendu de chaque finition restent à observer.

Le routage ODL actuel limite les finitions au Studio pour AC, AMS2 et PMR. LMU emploie les régions, Rally les cartes de rugosité, métal et vernis, EVO ajoute la rugosité du vernis. Les contrôles îlot, masque, écrêtage, héritage, protections et séparation des matériaux reprennent les preuves A et B de [local026](ODL-V1-SELECTION-MATERIALS-001.md). Les duplications et verrouillages n’ont pas été rejoués sur chaque témoin.

Installation dans `E:\OpenDarkLivery\Installations\1.0.0-rc.2.local027`. DLL qualifiée identique, raccourci lancé, fenêtre réactive. Icône et profil partagé conservés. Jonction vers StudioData/vehicles, 777 dossiers. Secours local026-fix4 conservé avec sa session modifiée ouverte. Banc, copies de travail et sorties de compilation temporaires retirés. Aucun correctif générique à reporter à ODG ou ODV.

GLOBAL-AI-TIME-001 — Lot ODL identifié. Bornes complètes non attestées. Durées cumulée et sans chevauchement incomplètes, coût non renseigné.

## ODL-V1-EFFECTS-UX-001 — local027-fix1

Release Avalonia 12.2.2 installée et lancée depuis le raccourci officiel du PC Gaming, fenêtre réactive. Compilation finale sans erreur ni avertissement. Secours local027, profil partagé, icône, six témoins et jonction vers les 777 dossiers conservés.

La limite de 8 192 pixels sur l’atlas entier réduisait l’échantillonnage des petits objets avant agrandissement. La fenêtre dimensionne désormais le rendu sur l’objet, garde le repère natif des effets et actualise l’aperçu hors du fil de l’interface. Aucun filtre de netteté ajouté. La barre Atelier mesurée présente quatre boutons de 42 DIP de haut à la même ordonnée et trois intervalles de 8 DIP.

Contrôle Avalonia sur une copie de la Lancia Motörhead, empreinte identique à l’original. Texte 68, emblème vectoriel de test ajouté à la copie et image Aile avant gauche. Piles de 0, 1, 5 et 15 effets. Vérifications de navigation, visibilité, suppression, glisser réel à la souris puis retour par Alt + flèche, validation en une transaction, annulation, Échap et fermeture. Vibrance 37 relue après sauvegarde. Commandes et touches exercées par événements Avalonia, glisser par pointeur Windows. Captures Sport et clair dans `E:\OpenDarkLivery\Development\local027-fix1\Captures` (Selection, Pile, Compact). Pas de nouvelle campagne simulateurs.

Principes réutilisables pour ODG et ODV consignés dans AGENTS.md. GLOBAL-AI-TIME-001 — Bornes complètes non attestées, durées et coût non renseignés.
