# Raccord UV · 1.0.0-rc.2.local031-fix1

Sur le PC Gaming, le raccourci officiel ouvre la version corrigée. La version local031 reste disponible en secours. Compilation Release finale sous Avalonia 12.2.2, sans erreur ni avertissement.

## Utilisation

Dessiner un motif qui dépasse du bord de la première pièce et le sélectionner. Le parcours simple demande cinq clics.

1. Faire un clic droit sur le motif.
2. Choisir « Raccorder à une autre pièce UV… ».
3. Cliquer près du bord de départ sur la pièce source.
4. Cliquer près du bord correspondant sur la destination.
5. Vérifier le sens et valider le raccord.

Le bleu désigne la source et l’orange la destination. La molette zoome et le glissement avec le bouton droit déplace la vue. Si le maillage ne confirme pas une arête commune, contrôler l’alignement assisté. En cas d’ambiguïté, préciser les bords ou désigner les deux segments dans les ajustements avancés. Ces gestes s’ajoutent aux cinq clics.

Les deux masques préservent la géométrie complète. La copie liée suit les changements de couleur. Sélectionner la copie pour modifier le raccord, la dissocier ou supprimer le raccord et récupérer le motif original. Un ancien raccord lié sans masque source demande de redésigner la source. Une ancienne copie indépendante sans identifiant de liaison ne peut pas être reconnue automatiquement.

## Contrôles ciblés

Deux véhicules contrôlés, deux réussites sur les fonctions exercées. Le scénario automatisé appelle les gestionnaires de la fenêtre ouverte. Le décompte des clics décrit le parcours, sans chronométrage comparatif.

- **LMU, Mercedes-AMG LMGT3** — Après un premier essai sur copie, reprise sur le gabarit technique à fond blanc, sans peinture personnelle. Le scénario supprime une ancienne liaison de test avant les deux désignations. Un seul rectangle neuf reste sur la voiture. Alignement assisté, modification de 1 px, annulation et rétablissement, couleur liée, sauvegarde et relecture ODL, dissociation et restauration réussis. Relecture de customskin.tga et customskin_region.tga. Sur 4 096 × 4 096 pixels, aucun recouvrement des masques. En changeant uniquement la couleur de la bande, 38 445 pixels changent sur la source, 18 859 sur la destination et zéro ailleurs. Les 175 894 pixels à dominante verte hors masques restent identiques et se situent dans les éléments protégés.
- **Studio 3D, BMW M4 GT3, modèle AC** — Maillage confirmé et aperçu valide synchronisé, séquences 1 puis 2 reçues. Un brouillon invalide ne doit plus remplacer la vue Studio. Ce test porte sur la synchronisation, sans qualification de l’export AC.

Les deux essais ont utilisé l’assistance. La continuité physique exige un contrôle visuel sur modèle compatible. Aucun essai en jeu. AMS2, AC Rally, AC EVO, PMR, autres véhicules et modèles personnels hors campagne. Aucune correction commune à reporter identifiée pour cette commande spécifique à ODL. Recette ergonomique et comparaison de rapidité en attente.

Captures et journaux locaux dans `E:\OpenDarkLivery\Development\local031-fix1`, dossiers `Blanche` et `VueStudio`.
