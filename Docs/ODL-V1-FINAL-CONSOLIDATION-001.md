# Checkpoint V1 — ODL-V1-CHECKPOINT-001

Le 26 décembre 2026, l’utilisateur confirme la recette de **1.0.0-rc.2.livepreview001-fix1** et autorise la consolidation des acquis sur le dépôt privé `LeSireDeGrave/OpenDarkLivery`. La branche conservée est `checkpoint/v1.0.0-rc.2.local009-avalonia12.2.2`. Avant ce checkpoint, ses références locale et distante concordent sur `7bffdecc3b3df2e3359f6c956eab5eb615c04191` (local033), sans divergence.

Le checkpoint regroupe l’état final des corrections depuis local033, notamment les correctifs fix8/fix9/fix10 et les consolidations suivantes. Les variantes intermédiaires remplacées ne sont pas réintroduites.

- **Stabilisation :** restauration et validation des guides UV, contexte simulateur, associations de matériaux, canaux et dimensions natives ; traitement AMS2 BC3/DXT5 avec conservation des protections et de l’alpha. Voir [consolidation002](ODL-AMS2-BC3-CONSOLIDATION002.md).
- **Ressources et catalogue :** gestionnaire de véhicules, recherche, filtrage, effacement et réinitialisation ; finalisation commune des installations ; associations EVO et restauration locale des logos. Les ressources propriétaires et les logos du profil restent hors Git. Voir [gestionnaire](ODL-V1-VEHICLE-MANAGER-001.md) et [ressources EVO](ODL-V1-EVO-RESOURCES-001.md).
- **Ergonomie :** perspective et déformation par les quatre coins, motifs et couleurs, sélecteur premium, aides contextuelles, centre d’aide hors connexion et glossaire embarqué. Voir [finalux001](ODL-V1-FINAL-UX-001.md).
- **Rendu :** caches et visuels indépendants, déplacements des groupes mixtes, concordance du motif atelier/export, correction de son repère et du clipping des objets projetés à fort zoom. Voir [performancerender001](ODL-V1-PERFORMANCE-RENDER-001.md).
- **Effets et réglages :** Appliquer actualise le document et conserve la fenêtre ouverte ; Appliquer et fermer valide puis ferme ; Annuler abandonne les réglages non appliqués et conserve les validations précédentes. L’historique Annuler/Rétablir est préservé.
- **Autres acquis associés :** bibliothèques et fiches de ressources, contexte des projets récents, gestion de la livrée d’origine et correspondances UV documentées. Les sources de qualification pertinentes sont conservées sans exécution.

**État V1 :** référence validée par l’utilisateur, gel fonctionnel maintenu ; aucune nouvelle RC, aucun tag ni Release GitHub. La validation utilisateur ne transforme pas les contrôles ciblés antérieurs en qualification exhaustive de tous les véhicules ou simulateurs. Les limites des lots restent applicables : correspondances modèle–atlas non démontrées, ressources indisponibles, absence de validation en jeu sur les cas non exercés et refus des DDS BC3 à en-tête DX10 par le lecteur DXT5 existant.

Les notes de [mutualisation ergonomique](ODL-V1-FINAL-UX-001.md) et de [rendu](ODL-V1-PERFORMANCE-RENDER-001.md) préparent un report ultérieur vers ODG/ODV, sans modification de ces logiciels. L’[atelier 3D interactif](ODL-3D-EDITOR-000.md) reste une étude distincte avec GO conditionnels ; aucun de ses quatre lots n’est développé par ce checkpoint. La [méthode de qualité commune](GLOBAL-RI-QUALITE-DEV-001.md) accompagne les sources ; la configuration globale privée de Codex reste locale et inchangée.

**Périmètre Git :** sources, profils techniques, aide et documentation uniquement. Les 777 dossiers automobiles, modèles privés, gabarits propriétaires, livrées, profil utilisateur, binaires, sauvegardes et caches restent locaux. La capture `Docs/local028-fix6/Validation.png` est volontairement exclue. Les chemins de preuves cités dans les notes historiques ne publient pas les fichiers correspondants.

Cette opération de checkpoint ne relance aucun test, aucune compilation, aucun restore, aucune recette ni installation. La version installée et les versions de secours sont conservées. Les résultats décrits ci-dessous sont ceux du lot historique, non des contrôles exécutés pour ce checkpoint.

## Historique — Consolidation du 23 décembre 2026

La version installée est `1.0.0-rc.2.consolidation001`. Elle reste soumise à la recette utilisateur. Ce lot ne constitue pas une qualification V1 définitive de tous les véhicules.

## Causes et corrections

- La recherche de l’atelier ignorait les fichiers déjà indexés dans la bibliothèque UV. Le résolveur exigeait une association préalable. La découverte consulte maintenant cet index et permet la préparation d’une première association depuis une source correspondante. Le mode manuel reste disponible.
- La livraison utilisait une résolution distincte de celle de la création. Elle réutilise maintenant le résolveur commun et contrôle aussi les pixels du guide restauré. Les ressources techniques de la sélection sont conservées.
- Un nouvel atelier personnel pouvait perdre sa destination lorsque l’appelant ne la transmettait pas. La création récupère le contexte existant. Le contexte mémorise le matériau et le canal réellement ouverts. La remise à niveau des anciennes dimensions nulles reste possible lorsque la fiche comporte déjà une clé.
- Le profil McLaren AMS2 confondait les dimensions de travail et celles du BODY. Le guide reste en 4096 × 6144, la sortie native est en 4096 × 4096 suivant le fichier de distribution installé. La vérification BODY est commune à tous les profils AMS2. Le libellé de l’atelier distingue ces deux dimensions.
- La préparation automatique du PSD AMS2 ne reprenait pas la confirmation du guide officiel réalisée par l’import manuel. Elle vérifie maintenant l’empreinte officielle et le calque détecté. Les caches générés correspondants changent de version sans suppression des originaux.
- Le catalogue AMS2 reçoit 228 identifiants natifs attestés par les déclarations exactes des véhicules installés et leurs fichiers de distribution. Les identifiants existants du catalogue et ses catégories sont conservés. Cette correction ne valide aucun atlas et ne crée aucune association de modèle.

## Ressources et historique

Le catalogue effectif compte 694 références, réparties en 35 LMU, 265 AMS2, 297 AC 2014, 20 AC Rally, 73 AC EVO et 4 PMR. La comparaison automatisée avant/après ne relève aucune suppression ni changement de nom, catégorie ou identifiant de référence.

Le parc contient 777 dossiers et 132 empreintes de maillage distinctes dans ses métadonnées. Les profils de 774 dossiers indiquent Assetto Corsa et trois indiquent un atelier local. Les préfixes des dossiers ne prouvent aucune compatibilité avec un autre jeu.

470 fichiers PSD/XCF ont été repérés dans les installations Steam et les premiers répertoires personnels examinés. La bibliothèque UV conserve maintenant 493 entrées, anciennes entrées comprises, après indexation par son mécanisme existant. L’indexation lit les dimensions et l’empreinte. La validation des pixels intervient avant utilisation.

| Jeu | Références | Avec source détectée par la recherche 2D finale |
|---|---:|---:|
| LMU | 35 | 35 |
| AMS2 | 265 | 6 |
| AC 2014 | 297 | 147 |
| AC Rally | 20 | 20 |
| AC EVO | 73 | 0 |
| PMR | 4 | 4 |
| Total | 694 | 212 |

Les 482 références restantes n’ont pas de source reconnue dans ce relevé. Ce nombre ne prouve pas une absence physique et ne remplace pas l’ancien chiffre de 517 références sans ressource, dont le niveau de preuve diffère. Aucun total fiable de ressources réellement absentes de toutes les archives n’est établi. Pour l’Alfa Giulia GTAm AC EVO, aucun EXT_Skin.psd dans le dossier officiel correspondant n’a été retrouvé dans les emplacements examinés. Un PSD personnel sans identité démontrée reste disponible pour association manuelle.

Treize archives ODL lisibles ont été examinées dans les emplacements personnels, de récupération et de profil retenus. Aucune n’identifie une Porsche Cup 3.8 AMS2. Les checkpoints local022 et local032 examinés ne contiennent pas de profil BODY pour cette voiture. La restauration utilise donc le gabarit publié par [Reiza](https://forum.reizastudios.com/threads/ams2-user-livery-overrides.14819/), et ne prétend pas retrouver une association historique. Le PSD officiel possède l’empreinte SHA-256 `B646D3E74FB7228A96223AE80B0793A4BF5BCB911BD144B35BA00807D9505427`. Son calque UV est la scène 2. La ressource est distincte du modèle Porsche Cup Assetto Corsa du parc.

## Contrôles et livraison

Les six contrôles demandés ont été exécutés dans le parcours graphique du binaire finalement installé, avec un profil isolé dérivé du catalogue utilisateur.

- McLaren LMU créée depuis l’accueil, avec guide visible.
- BMW LMU créée depuis l’accueil.
- Porsche Cup 3.8 AMS2 créée avec le guide officiel.
- McLaren AMS2 créée avec confirmation du guide officiel et dimensions BODY natives affichées séparément.
- Copie du projet existant « PX — Oreca 07 AMS2 » rouverte avec 43 formes, ses logos et ses bandes visibles. Les empreintes de la copie et de l’original restent identiques après ouverture.
- Assistant historique d’installation LMU ouvert directement pour la McLaren, avec jeu et véhicule mémorisés. Aucune installation de livrée dans un simulateur n’a été exécutée.

Deux compilations Release ont été nécessaires. La recette de la première a révélé le libellé de dimensions et la différence de confirmation automatique AMS2. La seconde intègre ces corrections, sans erreur ni avertissement. Il n’existe qu’une version consolidée livrée. Empreinte de l’assemblage installé `956BD64DCF0732666B403C6853AD2D7EA7D2FBA30A8F0A8AEB1D40D611BC7E6C`.

L’application est installée dans `E:\OpenDarkLivery\Installations\1.0.0-rc.2.consolidation001\Application`. Le raccourci officiel conserve le profil `1.0.0-rc.1\Profil`. Le lancement avec ces paramètres a été contrôlé. Fix10 reste en secours avec un raccourci de retour. Les deux index avant intervention sont conservés dans `Retour-profil`. Le parc partagé et capture.py sont conservés, ce dernier avec empreinte identique à fix10. Les binaires de compilation dupliqués ont été retirés après contrôle de l’assemblage installé.

## Limites

La correspondance de la McLaren personnelle mat_94 avec l’atlas LMU reste non démontrée. Une classification de matériau ne prouve pas une correspondance UV. Les moteurs existants de comparaison et de transfert restent soumis à leurs contrôles, avec export générique disponible en cas d’absence de preuve. Les associations obsolètes ne sont pas supprimées automatiquement.

Les mécanismes de création vectorielle, de peinture, de composition, d’historique, de persistance et de transfert surfacique ont été conservés. Ils n’ont pas tous fait l’objet d’une nouvelle recette dans ce lot. Les scénarios graphiques exécutés concernent LMU et AMS2. Les autres jeux sont couverts ici par l’inventaire et les corrections communes, sans qualification en jeu ni campagne exhaustive.

Les modifications concernent les parcours et données propres à ODL. Aucun composant générique de dessin partagé avec ODG ou ODV n’a été modifié. Les installations des trois logiciels sont préservées. Aucun commit, push, tag ou publication.

Les bornes complètes d’intervention des agents ne sont pas attestées. Aucune durée ni aucun coût n’a été estimé et aucun collecteur n’a été activé.
