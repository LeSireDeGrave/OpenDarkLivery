# ODL V1 · Recette 003 du 20 décembre 2026

**Lancer OpenDarkLivery - Recette sur le Bureau.** Le raccourci a lancé la [candidate Windows x64](../artifacts/V1-002/bin/OpenDarkLivery.Candidate/Release/net10.0/OpenDarkLivery.Candidate.exe) **1.0.0-rc.2.local005** avec l’icône officielle. Le profil de travail est `candidate-state`. Le dossier de compilation de [local004](ODL-V1-STABILISATION-GLOBALE-002.md) a été réutilisé. Son ancien lien interne ouvre donc aussi local005. La Release rc.1 et le raccourci **OpenDarkLivery** du Bureau conservent leurs empreintes.

## Parcours à essayer

1. Utiliser **Fichier → Ouvrir** pour travailler aux dimensions du DDS. Dans un projet, déposer le fichier ou importer l’image. La sélection porte sur une image indépendante, avec les commandes des PNG. La bibliothèque personnelle accepte le fichier par import graphique, génère un aperçu et conserve la source.
2. Dans **Créer une livrée**, choisir le simulateur, le véhicule et son gabarit, puis **Partir d’un DDS…**. Sur les cartes 3D associées, utiliser le clic droit. L’association est explicite. Vérifier les coutures sur le véhicule avant installation.
3. Enregistrer en **.odl** pour conserver les objets et le DDS original. Les projets contenant une source DDS utilisent le schéma 7. Les rouvrir dans cette candidate. **Fichier → Exporter → Texture DDS…** propose le format du profil connu, notamment BC3 pour AC, Rally et AMS2 et BC7 pour PMR. Déplier les réglages pour changer de format, régénérer les mipmaps ou extraire la source intacte. L’export PNG d’une texture utilise 96 ppp par défaut. Les exports de fichiers demandent une seule confirmation Oui / Non en cas de remplacement. Pour installer une livrée associée, utiliser le parcours du simulateur.

## Catalogue et captures Windows

Les [six logos et leurs sources](ODL-UX-GAME-LOGOS-014.md) sont locaux et utilisables hors connexion. Quatre proviennent du profil ODL et deux du cache Steam. Les douze variantes du profil occupent 663 789 octets. Aucun logo tiers n’est ajouté aux sources publiques. Captures en thèmes [Clair](../artifacts/V1-002/proof005/logos-Light.png), [Sombre](../artifacts/V1-002/proof005/logos-Dark.png) et [Sport](../artifacts/V1-002/proof005/logos-Sport.png).

| Sélection à la souris | Première série, avant préchargement | Dernière série, index disponible |
|---|---:|---:|
| Le Mans Ultimate | 2 090 ms | 76 ms |
| Automobilista 2 | 29 ms | 70 ms |
| Assetto Corsa EVO | 100 ms | 54 ms |
| Assetto Corsa Rally | 25 ms | 22 ms |
| Assetto Corsa (2014) | 449 ms | 36 ms |
| Project Motor Racing | 23 ms | 21 ms |

Le premier inventaire et l’index peuvent retarder la sélection. ODL prépare les métadonnées pendant le choix du jeu, sans décoder le maillage complet. Les [séries](../artifacts/V1-002/timings005/logos/) ont des états de cache différents. Les chiffres de la dernière série ne garantissent pas le même délai à froid.

## Formats DDS 2D

| Famille | Lecture | Export de la composition |
|---|---|---|
| DXT1 / BC1 | Oui | UNORM et sRGB, alpha limité |
| DXT3 / BC2 | Oui | UNORM et sRGB |
| DXT5 / BC3 | Oui | UNORM et sRGB |
| BC4 / ATI1 | UNORM testé | Rouge UNORM |
| BC5 / ATI2 | UNORM testé | Rouge et vert UNORM |
| BC6H | UF16 testé, vue 8 bits | Source originale uniquement pour conserver le HDR |
| BC7 | Oui | UNORM et sRGB |
| Non compressé | RGBA8 DX10 testé | RGBA8 UNORM et sRGB |

Le décodeur réutilise [Microsoft DirectXTex](https://github.com/microsoft/DirectXTex/wiki/Texconv) déjà employé par PMR. Le dossier local `DirectXTex` contient `texconv.exe` contrôlé par empreinte et sa licence MIT. Le décodage se fait en arrière-plan, avec lecture directe du RGBA8 simple et aperçus réduits à la demande. Les [essais de formats](../artifacts/V1-002/proof005/formats.json) couvrent les en-têtes classiques et DX10, douze sorties sur mire 128 × 64 à huit niveaux et une relecture RGBA8 8192 × 8192 identique octet par octet en 313 ms. Cette dernière mesure concerne le décodage seul.

L’édition utilise le niveau principal en RGBA8. Les mipmaps, canaux techniques, valeurs signées et données HDR d’origine restent dans le fichier embarqué. Une composition modifiée peut changer les données sous l’alpha, écrêter les valeurs ou perdre des canaux. Les variantes signées ne sont pas qualifiées. Les cubes, volumes et tableaux sont exclus. Les limites de mémoire et de taille de tampon s’appliquent sans réduction automatique.

## Résultats sur fichiers réels

| Échantillon local | Dimensions | Décodage | Aperçu ≤ 256 px |
|---|---:|---:|---:|
| AC · Audi, Exterior_body_diffuse, BC3 | 2048 × 2048 | 92 ms | 81 ms |
| Rally · Audi Gr.4, body_livery_albedo, BC3 | 4096 × 4096 | 284 ms | 198 ms |
| AMS2 · Alpinepreview36, BC3 | 2048 × 768 | 65 ms | 56 ms |
| PMR · Glasurit 54, BC1, 13 niveaux | 4096 × 4096 | 312 ms | 195 ms |

**[Rally 4K à 13°](../artifacts/V1-002/proof005/dds-rally.png).** Ouverture 450 ms, pipette à la souris RGBA (247, 239, 222, 255), sauvegarde 375 ms. Après fermeture, le projet s’est rouvert en 135 ms avec sa rotation de 13° et sa source identique octet par octet. Ajout, détection du doublon, vignette et réutilisation en bibliothèque en 590 ms. Composition 155 ms. [Mesures 2D](../artifacts/V1-002/proof005/surface.json) et [projet d’essai](../artifacts/V1-002/proof005/Audi-Rally.odl).

| Sortie 4096 × 4096 relue | Temps observé | Erreur absolue moyenne RVB / alpha sur 255 |
|---|---|---:|
| DDS RGBA8 | 40 ms en écriture, 128 ms en relecture et comparaison | 0 / 0 |
| DDS BC3 | 143 ms en écriture, 264 ms en relecture et comparaison | 0,2511 / 0,0031 |
| PNG | 781 ms pour l’ensemble | 0,0003 / 0 |

La référence est le rendu après rotation, avec 1 516 457 pixels entièrement transparents. La recompression BC est destructive.

**[Audi AC dans le Studio](../artifacts/V1-002/proof005/dds-studio-outils.png).** Dépôt Windows depuis une source de test, pot actif, puis redimensionnement, rotation, déplacement à la souris et [annulation](../artifacts/V1-002/proof005/dds-studio.png). Le dépôt avec geste et synchronisation a pris 1 813 ms. Sur le dernier transfert WebGL, 29,2 ms et 0 octet différent sur 16 777 216. Après export et relecture BC3, erreur moyenne RVB 0,6831 et alpha 0. [Mesures Studio](../artifacts/V1-002/proof005/studio.json).

**[Cinq lancements par le raccourci](../artifacts/V1-002/timings005/raccourci/).** Temps entre la commande d’ouverture du véhicule et l’atelier interactif en ms, hors démarrage de l’application, avec 29 439 triangles et texture 2048² sur RTX 5070.

| Série | Premier | Essais 2 à 5 | Médiane hors premier |
|---|---:|---|---:|
| local005 | 1 519 | 1 506, 1 463, 1 442, 1 438 | 1 453 |
| [local004](ODL-V1-002-Audi-local004.csv) | 1 655 | 1 512, 1 482, 1 468, 1 496 | 1 489 |

Le guide UV est prêt vers 83 ms, l’éditeur vers 303 ms et la texture encodée vers 837 ms. L’attente principale concerne la scène prête vers 1 261 ms, dont la lecture GLB prend 110 ms et le premier rendu 446 ms. Les opérations se chevauchent. L’accusé de réception de la texture arrive vers 1 451 ms. Aucun écart GPU sur les cinq essais.

**Périmètre de recette.** Application Windows exécutée avec un profil isolé. Les chemins d’ouverture et de sauvegarde ont été fournis au programme et les exports relus par le décodeur de la candidate. Les boîtes de dialogue natives, chaque outil individuel, chaque profil d’installation et l’usage interactif en 8K restent à qualifier. Aucun essai en jeu ni échantillon réel LMU ou EVO. Aucune écriture dans les jeux. Compilation sans avertissement ni erreur, contrôles ciblés uniquement. Aucune publication Git.
