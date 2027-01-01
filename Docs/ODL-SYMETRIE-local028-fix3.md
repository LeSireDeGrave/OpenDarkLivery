# Dupliquer symétriquement · local028-fix3

PC Gaming · 22 décembre 2026 · Avalonia 12.2.2 · une compilation Release, zéro erreur et zéro avertissement.

Sans axe de symétrie, le menu propose les deux axes visuels au centre de la page, le tracé par deux points, le réglage personnalisé et le placement manuel. Le canevas convertit les coordonnées affichées en millimètres natifs. Le menu multiaxe reste accessible dès qu’un axe existe.

L’aperçu et les copies passent par GuideDuplication et GuideClonePlacement. Le survol et l’annulation ne modifient pas le projet. Un axe temporaire est inscrit avec son identifiant lors de la validation d’une copie liée. Une seule annulation retire les deux. Une copie indépendante ou un placement manuel ne requiert aucun nouvel axe. La duplication depuis la sélection ne réaffecte ni l’axe actif ni les copies précédentes.

## Contrôle ciblé

Copie isolée de la récupération Lancia Delta S4 Motörhead, ACR, atlas 4 096 × 4 096. Fenêtre Windows et événements Avalonia. Clic droit, cinq commandes, aperçu et fermeture sans ajout vérifiés. À 180°, copie horizontale indépendante. À 270°, tracé par deux points. À 90°, axe personnalisé, destination manuelle et miroir vertical lié autour de l’axe horizontal natif. Annulation et rétablissement avec le même identifiant. Avec un axe puis deux, choix explicite sans activation forcée. Transformations des dix clones antérieurs inchangées. Relecture ODL des axes et du lien validée. Aucun test en simulateur.

ODG et ODV conservent leur dessin symétrique existant. Si la duplication multiaxe leur est portée, reprendre la distinction entre axe temporaire et axe enregistré, le choix explicite de la liaison et l’annulation groupée. Les commandes de placement UV restent propres à ODL.

SHA-256 de la DLL candidate `1E535D01CA6E027EC362654BEB3AAE87A04A1E2696A8DE6180D44D54A9AC2A47`.
