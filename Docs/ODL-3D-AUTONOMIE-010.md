# ODL-3D-AUTONOMIE-010

## Comparaison AutoMesh

Le mode **010 · Panneaux UV et surfaces non peintes** reprend la reconstruction 009 du filaire, y compris les ancrages de couture et la courbure ajustée. Il préserve les positions et les UV de ses triangles peints. Les pièces issues de la fusion multivue 007 gardent leurs catégories et leur provenance. Le filtre écarte les intersections, doublons proches et occultations des panneaux vus depuis les caméras d’ajustement. Les compléments sont livrés sans UV de peinture. Blender reste facultatif. Le mode 007 reste sélectionné par défaut.

Le banc utilise les trois références automobiles autorisées du lot 009. Les quatre vues de contrôle sont tenues à l’écart de l’ajustement. Les chiffres ci-dessous viennent d’une même exécution des trois modes, avec le même filaire et la même série adaptative pour chaque voiture. Les triplets suivent l’ordre **007 / 009 / 010**.

| Référence | Extérieur à 10 mm | Surfaces peinturables à 10 mm | IoU de silhouette sur les quatre vues |
|---|---:|---:|---:|
| Boxy Off-Roader | 57,26 / 37,97 / 57,48 % | 94,95 / 97,92 / 97,92 % | 97,35 / 57,27 / 93,20 % |
| Executive Sedan | 73,15 / 54,33 / 72,62 % | 98,93 / 99,67 / 99,67 % | 98,92 / 73,27 / 94,34 % |
| GT Race Car | 64,92 / 48,48 / 64,05 % | 99,08 / 99,50 / 99,50 % | 98,61 / 68,57 / 96,44 % |

| Référence | Placement RMS en pixels | Orientation médiane en degrés | Facteur d’échelle médian |
|---|---:|---:|---:|
| Boxy Off-Roader | 0,593 / 0,660 / 0,640 | 4,33 / 4,26 / 4,28 | 0,9934 / 0,9898 / 0,9917 |
| Executive Sedan | 0,444 / 0,446 / 0,445 | 4,43 / 4,45 / 4,45 | 0,9924 / 0,9925 / 0,9925 |
| GT Race Car | 0,375 / 0,380 / 0,377 | 5,42 / 5,43 / 5,43 | 0,9970 / 0,9966 / 0,9969 |

Le placement est l’écart de projection des cellules UV mesurables. Orientation et échelle sont les moyennes des médianes par vue, calculées sur des cellules voisines valides. Une échelle de 1 correspond à la mire. La mesure d’orientation utilise les orientations non inversées. Les rapports donnent le taux d’inversions, le p95 d’orientation et le nombre de mesures.

| Référence | Cellules UV visibles | Cellules masquées par les compléments sans UV | Raccords, p95 en mm |
|---|---:|---:|---:|
| Boxy Off-Roader | 24 528 / 27 673 / 26 528 | 2 751 / 0 / 1 017 | 11,66 / 12,06 / 12,06 |
| Executive Sedan | 43 246 / 43 536 / 43 357 | 460 / 0 / 221 | 5,61 / 5,61 / 5,61 |
| GT Race Car | 57 655 / 58 452 / 57 919 | 918 / 0 / 545 | 6,03 / 6,02 / 6,02 |

Les raccords sont mesurés entre paires de points prises de part et d’autre d’une couture du maillage de référence, en soustrayant leur écart sur le maillage de référence. Les paires mesurables en 010 sont respectivement 382/606, 748/832 et 608/681. Le 010 conserve la couverture peignable et les raccords du 009. Les pièces ajoutées masquent encore entre 179 et 1 145 cellules visibles du 009 selon la référence. Le banc détecte zéro arête non-manifold dans les trois assemblages 010 et davantage d’arêtes ouvertes après filtrage des compléments.

Les rapports `qualification-hybride-010.json` et `raccords-decorations-010.json` se trouvent sous `E:\OpenDarkLivery\Development\qualification\ODL-3D-AUTONOMIE-010\comparaison`. Dans ODL, on peut charger 007, 009 et un maillage de référence métrique portant le même atlas pour produire les rapports d’une nouvelle session.

## Inventaire du 8 décembre 2026

| Simulateur | Preuves locales | Ressources de livrée |
|---|---|---|
| Le Mans Ultimate | Steam `25661166`, exécutable `1.4.2.0` | 62 PSD dans `Support\LiveryTemplates`, dont la Porsche 911 RSR-19. Répertoire `UserData\Liveries` présent. [Guide Studio 397](https://guide.lemansultimate.com/hc/en-gb/articles/13211180344719-How-to-Create-Upload-and-Manage-custom-liveries-in-Le-Mans-Ultimate) |
| Automobilista 2 | Steam `25391793`, exécutable `1.6.9.96` | 294 répertoires dans `Vehicles\Textures\CustomLiveries\Overrides`. Le PSD Reiza de la Mercedes-AMG GT3 Evo est présent dans `Exemples\AMS2`. [Gabarits et installation Reiza](https://forum.reizastudios.com/threads/ams2-user-livery-overrides.14819/) |
| Assetto Corsa EVO | Steam `25170311`, 47 sauvegardes actives de véhicules dans le garage local | Le PSD Kunos de la Porsche 992 GT3 Cup est conservé sur E:. Le répertoire `Saved Games\ACE\ExternalLiveries` était absent au contrôle. [Documentation 505 Games](https://support.505games.com/hc/en/assetto-corsa-evo/articles/assetto-corsa-evo-0-9-update-steam-45) |
| Assetto Corsa Rally | Steam `26756580`, exécutable présent | 20 templates Body dans `acr\Content\LiveryTemplates`. Les 20 répertoires de voitures sont présents dans `Documents\My Games\acr\Liveries`. La détection ODL identifie le Body par le nom technique de la voiture. [Documentation 505 Games](https://support.505games.com/hc/en/assetto-corsa-rally/articles/assetto-corsa-rally-0-6-update-steam-6) |
| iRacing | Anciennes données sous `D:\Documents\iRacing`, service arrêté et binaire déclaré absent | Les données anciennes contiennent notamment `paint\mx5 cup` et `paint\toyotagr86`. L’installation et la version actuelles restent non confirmées. |

## Recette Peugeot 306 II Maxi Kit Car

Le Body officiel mesure 4 096 × 4 096 pixels. Son SHA-256 est `310D9F56E194AD1AD63F4257619229878A6150205659956A818AB08651063355`. Le projet **ODL-010-306-Maxi** contient des bandes vectorielles orange, rose et blanc et des repères peints en raster cyan. ODL a rouvert le projet, exporté les textures BC3, les paramètres de peinture et l’icône, puis vérifié chaque fichier de la livrée installée dans un dossier dédié. L’ancienne livrée Peugeot est toujours présente.

Le projet se trouve dans `E:\OpenDarkLivery\Development\qualification\ODL-3D-AUTONOMIE-010\peugeot-306-officiel\ODL-010-306-Maxi.odl`. Le chemin installé est consigné dans `installation-jeu.txt` au même emplacement. En jeu, sélectionner **Peugeot 306 II Maxi Kit Car** et choisir la nouvelle livrée dans **My Liveries**. Si Rally est fermé, la commande PowerShell est `Start-Process 'steam://rungameid/3917090'`. L’utilisateur a confirmé l’affichage de la livrée dans le sélecteur, au parc d’assistance et au départ d’une spéciale. [Compte rendu du lot 011](ODL-3D-FORM-011.md)

Le Model Finder peut vérifier le fichier téléchargé et ouvrir directement sa recette UV existante. Il vérifie l’empreinte du modèle et de ses dépendances et la concordance avec le véhicule et le guide. La bibliothèque indique quand les repères UV ont été contrôlés et recharge la recette validée pour le même véhicule et le même atlas.

Pour la Peugeot, le modèle Meshy est un aperçu généré dont les entrées et les UV restent à établir. Le modèle EVO 2 de Totic66 cite DiRT 4 comme source de la géométrie. Ces pistes ne fournissent pas de maillage Peugeot qualifié pour la peinture 3D ou le showroom ODL. [Fiche Meshy](https://www.meshy.ai/fr/posts/306-maxi-s-loeb-01a198a8-d3de-771b-9b68-c130053ccca6), [origine déclarée par Totic66](https://www.patreon.com/Totic66/posts/peugeot-306-maxi-74495018)

## Studio

Le rendu GPU traite les lots opaques en un passage et prépare le tri ou le mélange alpha lorsqu’un matériau transparent est visible. Les contrôles ciblés couvrent notamment les canaux, la sculpture et les projections. La comparaison PBR entre les deux showrooms reste à faire avec un maillage Peugeot qualifié.
