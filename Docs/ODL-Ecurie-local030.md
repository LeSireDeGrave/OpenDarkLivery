# Production d’une écurie · local030

PC Gaming · 1.0.0-rc.2.local030 · base 05077eb6238a1d18a1f33a411ef9a32843e22cff · Avalonia 12.2.2. Compilation Release sans erreur ni avertissement.

## Utilisation

Ouvrir la livrée qui servira de maître, puis **Variantes d’équipe → Produire une écurie…**. Le tableau reste dans la fenêtre des variantes. Le véhicule et le gabarit sont ceux du projet ouvert. Aucun transfert entre projets.

Pour le mode individuel, choisir éventuellement une équipe, puis **Pilotes…**. Pour les équipages enregistrés et les CSV, utiliser **Équipages et CSV… → Livrée maître → Générer ou actualiser les variantes…**. Contrôler les remplacements proposés. Les variantes dissociées sont exclues de cette actualisation.

Les cases déterminent la sélection. La recherche masque les lignes sans les désélectionner. **Aucune** puis **Tout visible** limite les opérations aux résultats filtrés. Les boutons d’affectation modifient les voitures cochées. Chaque ligne donne accès au numéro, aux noms, aux drapeaux, au sponsor et à la couleur. La dissociation reste disponible dans la fenêtre des variantes après application.

Choisir une couleur préalablement liée sur le maître. Le sélecteur commun affecte la sélection et la pastille de ligne personnalise une voiture. La flèche reprend la valeur du maître. Les associations ciblent les identifiants des couleurs. Les changements individuels de remplissage gardent la priorité. Les valeurs sont enregistrées dans le champ facultatif TeamInks du projet. Les textes dynamiques existants portent les identités. Un numéro déjà peint dans une image reste inchangé.

**Comparer…** place la première voiture cochée dans l’ordre du projet à gauche. Le Studio actif peut fournir les vues si le modèle et son atlas sont confirmés. Le repli utilise la texture 2D. **Vérifier** lance le préflight. **Appliquer et exporter…** enregistre les changements dans le document et présélectionne les voitures dans l’export existant. Ce dernier contrôle chaque sortie et relit les fichiers.

## Recette ciblée

Une référence LMU, une Chevrolet Corvette Z06 LMGT3.R, trois variantes, sur copie de Recette-029.odl. Le scénario automatisé construit les identités avec le convertisseur CSV existant, ajoute une bande liée et un texte dynamique, dissocie la troisième voiture puis déplace la bande. Il contrôle la réouverture et exporte par le service de production. Il ouvre ensuite le tableau Windows, teste la saisie du numéro, lance le préflight et ouvre la comparaison.

| Voiture | Couleur relevée dans le TGA | Propagation | Relecture ODL | Préflight et export |
|---|---|---|---|---|
| 07 | #F14237 | Suit le maître | Conforme | Réussi |
| 21 | #28AE77 | Suit le maître | Conforme | Réussi |
| 38 | #407DF0 | Rendu conservé après dissociation et déplacement | Conforme | Réussi |

Pour chaque contrôle ci-dessus, 3 voitures prévues et testées, 3 réussites, 0 échec, 0 non vérifiable et 0 restante. Les trois dossiers distincts contiennent chacun customskin.tga et customskin_region.tga. Les couleurs ont été vérifiées par échantillonnage des TGA. L’illustration d’origine comporte encore un 68 fixe. Les ajouts servent au test de propagation.

[Tableau Windows](local030/Tableau.png) · [Comparaison 2D](local030/Comparaison.png). Projet de test, journal et exports sous `E:\OpenDarkLivery\Development\local030\proof3`.

## Installation et limites

Application installée sous `E:\OpenDarkLivery\Installations\1.0.0-rc.2.local030\Application`. Raccourci du Bureau actualisé, sauvegarde **Retour local029.lnk** dans le dossier local030. Profil partagé rc.1 conservé. Empreinte SHA-256 de equipages-v1.json identique avant et après installation, 891CFB06CC891BBE80E8B453B63A0A29B9548FA87E05205C7AE8E87FCF410592. Jonction vers les 777 dossiers existants. Ce décompte ne mesure pas les véhicules physiques uniques.

La recette couvre le mode individuel et la comparaison 2D. Parcours CSV interactif, rallye, endurance, second thème, comparaison 3D, effets et raccords complexes non qualifiés sur cette version. Installation en jeu individuelle via l’assistant existant. Pas d’installation groupée ni de confirmation de slots implémentée. Aucune vérification en jeu. AMS2, Assetto Corsa 2014, Rally, EVO, Project Motor Racing et modèles personnels hors campagne, zéro essai chacun. La validation ergonomique revient à l’auteur.

Le sélecteur CompactColorPickerControl réutilise la même propriété ColorHex que dans ODG et ODV. Aucune correction commune à reporter. Aucun changement dans ces projets.
