# ODL-MATERIALS-004 · Recette du 20 décembre 2026

## Portée de la qualification 3D de local006

**Qualification partielle.** Le [relevé de l’index Studio](../artifacts/V1-002/proof006/inventaire-studio-local006.csv) compte les références par simulateur. Des références peuvent partager un même modèle. Ce relevé ne couvre ni tout le catalogue 2D ni les modèles personnels. L’éligibilité individuelle reste à examiner lors du prochain jalon global.

| Rendu des finitions dans le Studio | Références | Testées | Réussites | Échecs | Non vérifiables établies | Hors essai |
|---|---:|---:|---:|---:|---:|---:|
| Le Mans Ultimate | 129 | 0 | 0 | 0 | 0 | 129 |
| Automobilista 2 | 129 | 0 | 0 | 0 | 0 | 129 |
| Assetto Corsa 2014 | 132 | 1 | 1 | 0 | 0 | 131 |
| Assetto Corsa Rally | 129 | 0 | 0 | 0 | 0 | 129 |
| Assetto Corsa EVO | 129 | 0 | 0 | 0 | 0 | 129 |
| Project Motor Racing | 129 | 0 | 0 | 0 | 0 | 129 |
| Total | 777 | 1 | 1 | 0 | 0 | 776 |

Ce décompte reprend le dernier essai réussi de l’Audi AC après correction du rendu physique. Les essais 2D, les cartes Rally et LMU et le contrôle des logos sont détaillés séparément. Aucun essai en jeu n’a été réalisé dans ce lot.

## Accès à la candidate

**OpenDarkLivery 1.0.0-rc.2.local006 · Windows x64**

Sur le Bureau, ouvrir **OpenDarkLivery - Recette**, puis **Finitions** dans la barre de menus ou dans le Studio. Le [programme de recette](../artifacts/V1-002/local006/OpenDarkLivery.Candidate.exe) dispose de son propre dossier. Le lien du Bureau utilise l’icône officielle. Les préférences et la disposition de local005 ont été reprises en copie. L’exécutable de local005 reste disponible. La Release rc.1 et son raccourci ont conservé leurs empreintes.

## Essai conseillé

Ouvrir une copie du [témoin Audi S1](../artifacts/V1-002/proof006/Audi-S1.odl). Dans **Matériaux et finitions**, choisir **Carrosserie** pour modifier la base. En mode automatique, une sélection reçoit la finition et une sélection vide cible la carrosserie. Essayer **Hériter du matériau du parent**, puis **Comparer avant / après**. Le comparateur du Studio conserve la peinture, la caméra et l’éclairage. Il retire temporairement les finitions ODL. L’échantillon 2D compare avec une référence métallisée.

Les huit vignettes sont des rendus originaux de surface courbe. Le panneau reprend la disposition des outils. **Réglages** relie brillance et rugosité par complément à 100. Les réglages de vernis, métal, réflexion, flocons, teinte, intensité et tissage restent modifiables. La texture personnelle module la rugosité par son canal rouge. La couleur et l’opacité restent éditables sur le graphisme. La bibliothèque conserve une copie du matériau dans le profil, avec recherche, classement, favoris et échanges au format `.odlmat`.

## Captures Windows et preuves

| Témoin | Vérification réalisée |
|---|---|
| [Panneau](../artifacts/V1-002/proof006/panneau.png) · Audi, caméra et studio neutre fixes | Clics à la souris sur [brillant](../artifacts/V1-002/proof006/matiere-0.png), [mat](../artifacts/V1-002/proof006/matiere-2.png), [satiné](../artifacts/V1-002/proof006/matiere-1.png), [métallisé](../artifacts/V1-002/proof006/matiere-3.png), [nacré](../artifacts/V1-002/proof006/matiere-4.png) et [carbone](../artifacts/V1-002/proof006/matiere-6.png). Même empreinte couleur et même pose. |
| [Plusieurs matériaux](../artifacts/V1-002/proof006/plusieurs.png) · [avant](../artifacts/V1-002/proof006/avant.png) et [après](../artifacts/V1-002/proof006/apres.png) | Peinture rouge, capot carbone et éléments chromés. Après déplacement, métallisation de l’ancien emplacement passée de 247 à 41 et nouvel emplacement à 247 sur 255. Annulation, rétablissement, sauvegarde et réouverture des quatre affectations. |
| Audi Rally Legends, copie du DDS de portraits | [Brillant](../artifacts/V1-002/proof006/rally-brillant.png), puis [mat avec lettrage brillant ajouté](../artifacts/V1-002/proof006/rally-mat.png). Le DDS aplati conserve les portraits. Les logos déjà fusionnés n’ont pas été détourés automatiquement. [Projet 4K](../artifacts/V1-002/proof006/Audi-Rally-4K.odl) et [rugosité](../artifacts/V1-002/proof006/rugosite.png). |
| [Corvette Z06 LMGT3.R](../artifacts/V1-002/proof006/corvette.png) | [Projet LMU](../artifacts/V1-002/proof006/Corvette-LMU.odl) avec base brillante et bande mate de contrôle. [Carte de régions](../artifacts/V1-002/proof006/regions.png) de 4096². 1 046 660 pixels noirs libres passés au vert, aucun changement sur les 1 194 503 pixels protégés. Palette vérifiée. |
| [Atelier sans modèle](../artifacts/V1-002/proof006/cartes.png) | [PNG avec alpha](../artifacts/V1-002/proof006/alpha.png) à 0, 128 et 255. Rugosité correspondante de 224, 123 et 23. Héritage groupe et calque, objet masqué, conservation d’une carte fournie et [réouverture ODL](../artifacts/V1-002/proof006/Sans-modele.odl). |
| [Bibliothèque](../artifacts/V1-002/proof006/bibliotheque.png) | « Grenat 17 » créé sur l’Audi, retrouvé après arrêt et relance du processus, puis appliqué à la Corvette. |
| [Anciennes versions](../artifacts/V1-002/proof006/fin-compat.json) | Projet Lancia V6 de qualification à 13 calques et DDS V7 de local005. Aucun matériau ajouté à l’ouverture. Après ajout volontaire, rendu 768² et nombre de calques identiques à la relecture. DDS d’origine vérifié octet par octet. |

Les scénarios utilisent l’application Windows avec un profil isolé. Les sélections de jeux et de finitions ont utilisé la souris. Les autres contrôles utilisent aussi les commandes internes, les services d’export et des chemins fournis au programme. Les dialogues natifs, chaque réglage et toutes les combinaisons de groupes, découpes, clones et variantes n’ont pas été parcourus manuellement.

## Possibilités par simulateur

La colonne Studio concerne les couples maillage–UV associés à une surface de carrosserie. Un modèle personnel libre reste utilisable, avec l’échantillon 2D pour les matériaux tant que ses surfaces ne sont pas identifiées. Une présentation 3D dans ODL ne valide pas le rendu du jeu.

| Simulateur | Création ODL | Studio | Sortie de la candidate | Vérifié en jeu dans ce lot |
|---|---|---|---|---|
| Le Mans Ultimate | Oui | Selon association | [Couleur](../artifacts/V1-002/proof006/customskin.tga) et [régions](../artifacts/V1-002/proof006/customskin_region.tga) TGA non compressés, 32 et 24 bits. Installation et restauration isolées. | Non |
| Automobilista 2 | Oui | Selon association | BODY du slot, XML et miniature existants. Les options de base, SPEC et FRESNEL dépendent de la voiture. Aucune conversion PBR générique. | Non |
| Assetto Corsa 2014 | Oui | Audi vérifiée | Couleur du skin dans `content/cars/…/skins`. L’Audi possède aussi `Exterior_body_map.dds`. Ses canaux et les paramètres CSP restent propres au matériau. | Non |
| Assetto Corsa Rally | Oui | Selon association | DDS 4096² de [rugosité BC4](../artifacts/V1-002/proof006/body_livery_roughness.dds) sans mipmaps, [métallisation BC4](../artifacts/V1-002/proof006/body_livery_metallic.dds) et [masque de vernis BC1](../artifacts/V1-002/proof006/body_livery_coat_mask.dds) à 13 niveaux. Installation et restauration isolées avec les fichiers de base de l’Audi. | Non |
| Assetto Corsa EVO | Oui | Selon association | PNG opaques [R](../artifacts/V1-002/proof006/EXT_Skin_R.png), [M](../artifacts/V1-002/proof006/EXT_Skin_M.png), [CC](../artifacts/V1-002/proof006/EXT_Skin_CC.png) et [CR](../artifacts/V1-002/proof006/EXT_Skin_CR.png) pour rugosité, métal, vernis et rugosité du vernis. Fichiers 512² contrôlés avec le validateur ODL. Le paquet `external_livery.json` exige le véhicule et l’atlas associés. | Non |
| Project Motor Racing | Oui | Selon association | ZIP et albédo du modèle. Cartes `_arm.dds` du gabarit Ford/Holden conservées. Aucune réécriture des canaux sans convention vérifiée. | Non |

**LMU.** Placer les deux TGA via le parcours d’installation vers `Le Mans Ultimate/UserData/Liveries`. Dans le showroom, utiliser **Reload**, choisir une peinture brillante sur le noir et une finition mate sur le vert du témoin. Le noir est la région prévue pour le métal à flocons. ODL affecte les zones locales de mat ou satin au vert, chrome ou nacre au bleu, carbone au rouge et logos brillants au blanc. Il laisse les pixels protégés et les régions déjà colorées intacts. Le jeu ne permet pas de transmettre toutes les valeurs continues du panneau par ces cinq couleurs. Deux effets partageant une région reçoivent le même réglage dans le jeu. [Guide officiel LMU](https://guide.lemansultimate.com/hc/en-gb/articles/13211180344719-How-to-Create-Upload-and-Manage-custom-liveries-in-Le-Mans-Ultimate).

**Autres profils.** Les PNG EVO et les DDS Rally joints manuellement ont priorité sur les fichiers générés de même nom. Les cartes de données sont linéaires. L’export individuel produit un DDS RGBA8 UNORM ou un TGA de régions LMU. Les sorties de livrée suivent le profil et l’assistant existants. Pour Rally, la destination est `My Games/acr/Liveries`. EVO utilise `ACE/ExternalLiveries`, PMR `My Games/ProjectMotorRacing/mods` et AMS2 `Vehicles/Textures/CustomLiveries/Overrides`. [Rally, outils officiels](https://assettocorsa.gg/assetto-corsa-rally-ea-06-out-now/) et [Reiza, gabarits par voiture](https://forum.reizastudios.com/threads/ams2-user-livery-overrides.14819/).

## Performances observées

| Opération | Mesure locale |
|---|---|
| [Changement de simulateur](../artifacts/V1-002/timings006/logos/) | Dernière série complète en ms, LMU 102, AMS2 31, EVO 36, Rally 25, AC 42 et PMR 21. LMU a varié de 72 à 107 ms. Le premier clic dépasse parfois les 76 ms de local005. |
| [Audi jusqu’à l’atelier interactif](../artifacts/V1-002/timings006/raccourci/) | Cinq démarrages du lien Bureau. 1 920 ms, puis 1 456, 1 413, 1 608 et 1 437 ms. Médiane hors premier de 1 447 ms contre 1 453 ms pour local005. UV prêts vers 81 ms, premier rendu 454 ms, scène prête vers 1 253 ms, texture confirmée vers 1 445 ms. Aucun écart sur les octets du transfert GPU. |
| [Changement de finition globale](../artifacts/V1-002/proof006/fin-studio.json) | Première activation 297 ms, suivantes 60 à 63 ms du signal de changement à la prochaine image WebGL. Les délais de déplacement de la souris sont comptés séparément. |
| [Rally 4K](../artifacts/V1-002/proof006/fin-rally.json) | Ouverture 431 ms, composition des cartes 325 ms et encodage des trois DDS 1 934 ms. |
| [Contrôle DDS de local005 rejoué](../artifacts/V1-002/proof006/surface.json) | Ouverture 479 ms contre 450, relecture ODL 140 ms contre 135. RGBA8 identique, BC3 avec perte. La série ne suffit pas à établir une tendance durable. |

Les valeurs sont des mesures de ce poste. Les [logos](../artifacts/V1-002/proof006/logos-Sport.png) ont été contrôlés dans les trois thèmes. Un passage interrompu par la souris occupée a été repris. Le dernier parcours des six jeux a abouti.

## Intégration et limites

- Le Studio réutilise Three.js, ses éclairages et son matériau physique. La copie du matériau standard supprimait l’option physique. Les captures ont permis de corriger cette disparition de la carrosserie. Le Studio réserve les finitions aux surfaces de peinture, réutilise la protection UV et actualise les textures sans recharger le modèle. Une valeur uniforme utilise un seul texel. Les masques locaux sont recalculés après modification géométrique et réutilisés pour les réglages. Les traitements obsolètes sont annulables. Une composition locale complexe peut encore nécessiter un recalcul de l’atlas entier.
- L’ancien graphe de canaux du Studio et le [Lab](<../../OpenDarkLivery Studio 3D Lab/lot004/RAPPORT.md>) ont été examinés. La candidate utilise le rendu du Studio intégré, le compositeur de formes et les encodeurs existants. La [qualification Porsche](../Qualification/Porsche-LMU-Cartographie-001/Audit-materiaux.md) a fourni la teinte de flocons `#510000` et les règles de protection. La livrée Porsche n’a pas été reprise.
- Les préréglages sont ajustables. Le tissage, les flocons et la nacre sont des simulations visuelles. Les valeurs scalaires suivent l’alpha progressif. Les régions et l’identité des effets utilisent un seuil à mi-opacité. Les matériaux ne sont pas incorporés à l’albédo. Une image aplatie nécessite un objet ou masque distinct pour isoler un motif.
- Le lecteur ODL rejette les champs inconnus. Le schéma 8 signale les affectations de matériau, y compris dans les documents sans livrée. Les documents sans finitions conservent leur schéma habituel. Garder une copie pour retourner sur local005. L’édition HDR BC6H reste limitée à une vue 8 bits avec conservation de la source. Ni l’édition interactive 8K ni tous les formats de local005 n’ont été requalifiés.
- Aucun simulateur modifié et aucune validation en jeu revendiquée. Les vérifications isolées portent sur les fichiers et leur restauration. La compilation finale x64 a donné zéro erreur et zéro avertissement. Aucun commit ni push.
- Le suivi GLOBAL-AI-TIME-001 est exporté en [JSON v1](../artifacts/V1-002/proof006/ai-time-v1.json) et [CSV v1](../artifacts/V1-002/proof006/ai-time-v1.csv). Le début est attesté par les métadonnées de session. La fin de l’intervention n’était pas disponible à l’export. Durées et coût restent vides. Aucun collecteur activé ni accès direct à une base ODP.
