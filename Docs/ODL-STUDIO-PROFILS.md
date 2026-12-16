# Ajouter un profil de véhicule à la RC

Un véhicule peut être ajouté localement après qualification dans le laboratoire. Placer son dossier sous Application/Parc-local/vehicles, à côté du parc livré. Le nom du dossier est l’identifiant du profil. Utiliser de 1 à 64 caractères parmi les minuscules ASCII, les chiffres et le tiret. Le premier caractère doit être alphanumérique. L’identifiant doit rester stable pour rouvrir les documents.

| Fichier | Contenu |
| --- | --- |
| vehicle.json | version 1, compatibility qualified, game, simulator, nativeId, label, manufacturer et provenance |
| profile.json | Profil de calcul qualifié au format 007C |
| catalogue.json | Entrée de catalogue 007C du véhicule, avec profile, triangles, pixels, mask et files |
| base.png, guide.png, guard.png | Images préparées et empreintes sous files dans catalogue.json |
| thumbnail.png | Vignette locale du véhicule |
| Ressources référencées | GLB autonome, DDS de base et éventuel masque complémentaire |

Le moteur lit les profils compatibles avec le contrat 007C. Ce contrat conserve TEXCOORD_0, la protection de couverture unique et les encodeurs DDS BGRA8 ou BC3 qualifiés. Le champ nativeId lie la fiche du catalogue au véhicule du simulateur indiqué par game. La cible Studio ne remplace pas l’atelier 2D lorsqu’un projet 2D existant est ouvert. Les couleurs, cartes techniques et protections doivent être vérifiées sur chaque couple maillage–atlas.

Le nom des ressources référencées contient des lettres ASCII, des chiffres, des tirets ou des traits de soulignement suivis d’une extension. Préparer les profils avec le pipeline de qualification du laboratoire. Le marqueur qualified est une déclaration du lot de qualification. Les contrôles à l’ouverture vérifient le couple, les empreintes des fichiers et la cohérence du catalogue. Conserver un relevé de provenance, de droits d’usage et des tests avec chaque profil.

Rouvrir le catalogue pour voir une nouvelle fiche. Aucune recompilation n’est nécessaire. Garder les dossiers de véhicules locaux lors d’une mise à jour de la fabrication. L’assistant utilisateur OBJ/GLB/glTF et l’enrichissement des véhicules restent suivis dans ODL-3D-LIBRARY-001. La RC active seulement les profils dont le paquet a été préparé.
