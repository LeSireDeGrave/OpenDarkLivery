# ODL-LIVERY-AUDI-MOUTON-001B · Vitrage ACR

## Constat et résultat

Sur l’Audi quattro Gr.4 du catalogue ACR (1981 dans le sélecteur), la PX affichait le motif ACR sur le pare-brise et les custodes. Au départ du Sommet de Munster, à 15 h, 22 °C et vitesse nulle, la vue cockpit Audi Sport d’origine permettait de voir la route. Le retour sur la PX après ajout de la seule carte manquante reproduit cette visibilité. La comparaison porte sur la même spéciale et le même point de vue. Les personnes animées ne sont pas immobiles entre captures.

La galerie locale `Vitrages-001B/Validation.html` dans le dossier du projet Audi contient 16 captures originales. Le rétroviseur gauche présente un reflet en cockpit. Les deux coques, la surface du miroir droit et la lunette ont été observées depuis l’extérieur. Le reflet dynamique droit depuis le siège du pilote reste non vérifié. La vue latérale au clavier n’était pas affectée. La caméra et la mise au point ont été remises dans leur mode initial.

Le paquet Audi n’avait aucune carte de vitres ni aucun texte personnalisé inclus dans une telle carte. Les noms peints sur le flanc et les inscriptions du jeu restent présents. Les noms de jeu sont sur l’aile avant de cette Audi. Aucun déplacement de texte sur les vitres. La carrosserie, le JSON, l’icône et le marqueur ODL conservent leurs SHA-256 initiaux. UseStickers reste actif et WindowLivery_Roughness vaut toujours 0,25. Le fichier du projet correspond à son manifeste. Les 16 autres fichiers recensés sous Liveries conservent leurs chemins, tailles et dates de modification.

## Règle de génération

Le guide local ACR `acr/Content/LiveryTemplates/README.pdf` explique l’alpha nul page 3, le DDS BC3 4 096 × 4 096 sans mipmaps page 9 et l’absence de personnalisation sans gabarit page 11. Le gabarit AudiQuattroGr4_Windows.png contient deux grandes surfaces centrales et quatre îlots latéraux. Son SHA-256 est `163C5380EC05A911C101597C40459977CF61252EC64FD5BC7763F7C5329F876C`. Celui de la Peugeot est `6684C23E2B9F148DF2471CD6B5DAFB432DCAB1FF57D62427896DEC64160E44D2`. Aucun tracé Peugeot n’a été reporté sur l’Audi.

L’ancien assistant ne créait le vitrage neutre que pour la 306. Les chemins projet et paquet reçu utilisent désormais la liste de compatibilité ACR commune. Pour chaque voiture avec gabarit, la carte par défaut contient 1 048 576 blocs BC3 dont tous les indices et extrémités alpha valent zéro. Les 16 777 216 pixels sont transparents quelle que soit l’orientation du gabarit. Un bandeau fourni reste prioritaire. À la mise à jour par l’assistant, un vitrage existant est relu et contrôlé contre l’empreinte de la cible si aucune carte n’est fournie. Le test utilise un bloc témoin asymétrique pour détecter les transformations. Une carte personnalisée doit toujours correspondre à la voiture choisie. Le contenu d’un DDS seul ne prouve pas l’identité de son gabarit.

JPS.7z a été examiné sans installation. La carte DXT5 possède un seul niveau, 16 174 342 pixels transparents, 1 988 intermédiaires et 600 886 opaques, entre x 949 et 3 146 et y 1 206 et 1 529 inclus depuis le haut gauche. Le lecteur de carte restitue ses octets à l’identique. Le paquet n’identifie pas la voiture. Son réglage de stickers et ses cartes additionnelles ne sont pas appliqués à la PX. Ce contrôle ne qualifie pas l’import complet du 7z.

## Preuves et limites

Les journaux sont dans `E:\OpenDarkLivery\Development\qualification\ODL-LIVERY-AUDI-MOUTON-001B`. DLL testée de SHA-256 `4A3AE354DA7093ABF3F9E548BE80550044A4C3836CA655E313F3D255368F6306`.

| Preuve | Portée |
|---|---|
| reference.trx | 568 réussites sur 568 après ajout des deux DLL de contrats et de plug-ins absentes du banc initial. Le premier TRX definitive.trx contient 238 échecs. |
| actif/cas257.trx | Recette 306 sur guide officiel, export et installation isolée. Le lancement conditional sans ODL_MANUAL_RECIPE était inactif et n’est pas compté. |
| Q2/Rally.log | Trois transactions multipilotes ACR isolées. |
| [Check.cs](../Qualification/V1-2D/RallyWindows/Check.cs) et voitures.log | 20 voitures, 13 avec vitrage personnalisable et 7 sans. Vérification des noms, des exports, des paquets reçus, du comportement avec une carte fournie et de la restauration isolée. Seule l’Audi a été comparée en jeu. |
| installation.log, avant.csv et apres.csv | Transaction RallyDelivery.Commit après préflight, jeu fermé, sur la seule cible Audi existante. Retour arrière dans ODL-Sauvegarde-899e8a06bad5428ca31ec3de029af9ca. |

Le banc autonome se compile sous .NET 10 avec le nom d’assembly OpenDarkLivery.Candidate.Tests et les références du runtime 2D. Ses arguments sont le dossier du runtime, le dossier LiveryTemplates et un dossier de travail neuf. Le script ne cible aucune installation personnelle.

La correction générique est dans les sources et dans la fabrication isolée. La Release Bureau reste inchangée, car elle précède la candidate Q2B en attente de validation. Une réinstallation depuis l’ancienne Release risque de retirer la carte ajoutée. Aucune modification des autres livrées ou de Q2C.
