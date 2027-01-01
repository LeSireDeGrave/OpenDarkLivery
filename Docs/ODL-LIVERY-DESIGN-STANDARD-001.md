# ODL-LIVERY-DESIGN-STANDARD-001 — Concevoir une livrée sur la voiture

Charte commune à OpenDarkLivery et Studio 3D Lab. Version 1. L’unité de conception est le véhicule identifié dans son simulateur, avec son millésime, sa carrosserie et son gabarit. Une autre variante peut avoir les mêmes proportions et un atlas différent.

## Construire la composition

Partir du profil et du trois-quarts à hauteur de voiture. Tracer les lignes qui restent lisibles entre les essieux, repérer le volume dominant et les interruptions visibles depuis ces angles. Décider d’un motif principal, de ses accompagnements et des surfaces laissées libres. À taille de vignette, vérifier ce que l’œil lit en premier. À pleine taille, contrôler les proportions, les lettres, les joints et les détails réglementaires.

Donner un rôle à chaque vue. Un mouvement commencé sur le flanc peut revenir sur le capot par un filet ou une couleur. Le toit doit se lire depuis le dessus et la poupe depuis la voiture qui suit. Une ligne qui traverse un joint garde une direction et une largeur apparente cohérentes. Une coupure volontaire doit pouvoir se lire sous deux angles. Si une décoration perd sa fonction sur toutes les surfaces disponibles, la simplifier ou la retirer en conservant la source. Une surface peu visible ne sert jamais de solution de repli technique.

Tester les masses claires et sombres sous lumière diffuse et rasante. Un reflet peut effacer une inscription dorée. Ajuster sa taille ou le contraste du fond avant de modifier un matériau. Conserver les protections officielles, leurs bords semi-transparents, les emplacements réglementaires et les cartes techniques personnalisées. Toute intervention sur les régions requiert une intention matériau explicite et sa propre preuve.

## Du brief à la livraison

| Étape | Travail et décision attendue |
|---|---|
| 1 · Analyser | Identifier version, silhouette, vues d’usage, plaques officielles et contraintes du simulateur. |
| 2 · Orienter | Traduire le brief en palette, matière dominante, motif principal et ordre de lecture. |
| 3 · Cartographier | Reporter surfaces exploitables, exclusions, raccords et inconnues dans la fiche. |
| 4 · Proposer | Présenter **deux propositions visuelles distinctes** sur le même profil et le même trois-quarts. Faire varier la composition ou le rapport des masses. Deux recolorations ne suffisent pas. |
| 5 · Valider | Faire choisir la direction au responsable artistique ou au propriétaire. Consigner vues, version, choix et réserves. |
| 6 · Réaliser | Décliner uniquement la proposition retenue sur les autres faces. Préserver les sources éditables. |
| 7 · Adapter aux UV | Ajuster orientation, échelle apparente et continuité sur les îlots du gabarit officiel. Conserver son repère et ses protections. |
| 8 · Contrôler en 3D | Examiner profil, trois-quarts, dessus et arrière sur une géométrie qualifiée. Identifier le modèle employé et ses limites. |
| 9 · Vérifier en jeu | Charger la paire exacte dans le simulateur, relever véhicule, finition et éclairage. Conserver les captures des angles décisifs. |
| 10 · Exporter | Livrer sources, textures concordantes et grille renseignée pour cette version. Identifier les éventuelles réserves. |

Après le choix artistique, reprendre uniquement les points qui échouent à un critère convenu. Rouvrir la direction artistique si le brief change. Les deux propositions sont des études de composition et conduisent à une seule livrée finale.

## Documents de travail

- [Familles automobiles et styles](Conception-livrees/Familles-et-styles.md)
- [Fiche vierge, conventions et schéma](Conception-livrees/Modele-vehicule.md)
- [Première fiche qualifiée par observation, Porsche 911 RSR-19](Conception-livrees/Porsche-RSR-19.md)
- [Grille des cinq validations](Conception-livrees/Grille.md)

## Contrat avec Studio 3D Lab

La fiche accompagne le couple modèle–atlas. Un outil futur peut proposer une surface selon son usage, sa visibilité et son degré de qualification, afficher les exclusions et assister le placement. Pour activer cette assistance sur une voiture, vérifier la correspondance face–UV sur ses propres ressources. Afficher les zones estimées comme telles et demander une observation là où la donnée manque.

| Usage envisagé | Condition à démontrer sur la combinaison cible |
|---|---|
| Sélection de surfaces, exclusions et aide au placement | Sélectionner la bonne pièce, retrouver son îlot avec la mire et vérifier le masque au texel, y compris au bord. |
| Raccords et déformations | Identifier les deux bords homologues, projeter un trait et un damier, comparer continuité, échelle et étirement en vues obliques. |
| Symétrie | Vérifier les paires de pièces, l’orientation locale et les îlots UV partagés. Garder les textes lisibles de chaque côté. |
| Prévisualisation multiangle | Reproduire les repères observés en jeu, documenter les écarts de géométrie et d’éclairage du banc. |
| Génération des textures depuis une composition 3D | Reprojeter sur l’atlas officiel et vérifier recouvrements, coutures, protections, régions indépendantes et export rechargé dans le simulateur. |

Ces usages décrivent des possibilités conditionnelles. Le banc expérimental sur une GT documente une méthode de mesure. Chaque déclaration de compatibilité demande une qualification sur le véhicule cible. [Rapport du laboratoire](<../../OpenDarkLivery Studio 3D Lab/RAPPORT.md>) · [Point d’entrée Studio](<../../OpenDarkLivery Studio 3D Lab/AGENTS.md>)
