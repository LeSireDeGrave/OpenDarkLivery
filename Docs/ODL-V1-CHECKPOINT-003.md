# ODL-V1-CHECKPOINT-003 · Conservation de Q2 et Q2B

15 décembre 2026 · Branche locale `checkpoint/odl-v1-stabilisation-001` · Parent `8f34347f966543cac7d76efef3367811aaae2e45`

**Les 18 validations visuelles Q2C restent en attente. Aucun verdict favorable enregistré.** La candidate Q2B reste distincte de la Release canonique. Les installations temporaires du premier passage sont conservées. Aucune campagne automatisée rejouée, aucune promotion, aucune fusion, aucun push.

[Manifeste des fichiers](ODL-V1-CHECKPOINT-003.csv) · [Q2](ODL-V1-MULTIDRIVER-DELIVERY-001.md) · [Q2B](ODL-V1-MULTIDRIVER-DELIVERY-001-Q2B.md) · [Fiche de recette Q2C](ODL-V1-MULTIDRIVER-DELIVERY-001C.html)

Le manifeste référence les fichiers de ce changement, sauf le CSV lui-même pour éviter une empreinte circulaire. Les empreintes SHA-256 portent sur le contenu Git après normalisation des fins de ligne.

## Fabrication conservée

La DLL Q2B porte l’empreinte SHA-256 `7E119EEF914EAC2587FF600FB214F62047FA94306DD0FB2A3CD45FC16D812701` et le MVID `edf0a9968d71422a9b25858588a52121`. Les preuves antérieures couvrent 568 scénarios généraux, dont 41 recettes conditionnelles rejouées, 42 contrôles graphiques Q1 et 18 livraisons isolées. Les 97 fichiers communs et les cinq fichiers propres à Q2B sont décrits dans [versions.csv](file:///E:/OpenDarkLivery/Development/qualification/ODL-V1-MULTIDRIVER-DELIVERY-001-Q2B/versions.csv). Conserver le répertoire voisin `delta-Q2B` et les paquets de `livraison`.

## État du passage 1

| Jeu | Voiture | Installation temporaire | Lina 07 | Nuno 28 | Iris 91 |
|---|---|---|---|---|---|
| AC | Abarth 500 | Trois dossiers de recette | En attente | En attente | En attente |
| Rally | Peugeot 306 Maxi | Trois dossiers de recette | En attente | En attente | En attente |
| PMR | Porsche 911 GT3 Cup 2022 | Trois ZIP distincts | En attente | En attente | En attente |
| AMS2 | Mercedes-AMG GT3 Evo | Slots 51, 52 et 53 | En attente | En attente | En attente |
| LMU | Porsche RSR | Lina seule, passage successif | En attente | En attente | En attente |
| EVO | Porsche 992 GT3 Cup | Voiture Kunos distincte, Lina seule | En attente | En attente | En attente |

Les contrôles d’intégrité à la prise du checkpoint retrouvent 31 fichiers actifs sur 31 et les trois originaux sauvegardés. Les chemins personnels, profils, sauvegardes, fichiers de jeux, paquets et binaires restent hors Git.

## Restauration différée

**Ne rien retirer pendant les essais.** Après instruction du propriétaire et fermeture du jeu concerné, utiliser le dossier local `E:\OpenDarkLivery\Development\qualification\ODL-V1-MULTIDRIVER-DELIVERY-001C`. Les empreintes suivantes correspondent au premier passage uniquement.

| Fichier local | SHA-256 |
|---|---|
| passage-01.csv | `44B199B8F5757AF41BAEBDDE882AF262A6107C3E777B29F0436EAB1952AB6B0B` |
| ajouts.csv | `35F5D232CDDAD265285B13C9034836878E7BE83253C36CD8C5EDB0CF9C951196` |
| AMG-Q2C.xml | `3E80015EB0AC55CDB2A66DC3E1C0764CC517C46171E443E5EC5BBF4AD38E1820` |
| originaux/mercedes_amg_gt3_evo.xml | `D824BF47A48A1726DA21AE8E2295A66C1EE24C39C56DCDF3D7775B2354AF0EB9` |
| originaux/customskin.tga | `9DB655E2FB037E71672C146D9FDED3672CDC13924AB402C1C907F91423AD612A` |
| originaux/customskin_region.tga | `608B2F4F1125AB6FE909A517D344EF073354FC4E6046872D7F40AA1771797C07` |

1. Vérifier les manifestes, la fermeture du jeu et les empreintes des fichiers visés avant toute opération. Comparer chaque cible de `passage-01.csv` à sa colonne SHA256 et chaque sauvegarde à la colonne Original. Arrêter en cas de différence, de lien, de fichier inattendu ou de conflit. Préserver les données modifiées.
2. **AC, Rally et PMR**. Utiliser uniquement les 21 cibles de `ajouts.csv`. Retirer les fichiers ajoutés qui correspondent exactement au relevé, puis les six répertoires de recette AC et Rally s’ils sont vides. Conserver les dossiers parents et tous les autres mods. Le premier retrait a été contrôlé avant remise en place à la demande du propriétaire.
3. **AMS2**. Restaurer le XML AMG depuis `originaux`, vérifier son SHA-256 avant de retirer les trois DDS de `ODL_Q2C`, puis retirer ce seul dossier vide. Ne toucher à aucune texture antérieure.
4. **LMU**. Restituer ensemble les deux TGA de `originaux` aux chemins du manifeste et vérifier leurs empreintes. Avant chaque nouveau passage, conserver les originaux et relever les empreintes de la nouvelle paire.
5. **EVO**. Retirer uniquement les trois fichiers vérifiés de `ExternalLiveries/ODL-Q2C-Cup` et ce dossier s’il est vide. Conserver la Porsche témoin pour les pilotes suivants. À la fin seulement, retirer la seule voiture ajoutée si son empreinte est inchangée. Ne modifier ni les deux voitures préexistantes ni leurs profils.
6. Contrôler le retour des empreintes originales et l’absence des seuls ajouts concernés. Conserver les sauvegardes jusqu’à confirmation. Tracer séparément les passages ultérieurs de Nuno et Iris et la restauration finale. La sélection et le rendu en jeu requièrent un verdict explicite pour chacun des 18 couples.

