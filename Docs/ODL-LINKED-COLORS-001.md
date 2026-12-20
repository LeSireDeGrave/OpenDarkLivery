# Couleurs liées et nuances · V1-006

Le 20 décembre 2026, candidate **1.0.0-rc.2.local008** Windows x64, en attente de recette utilisateur.

`C:\Dev\OpenDarkLivery\artifacts\V1-002\local008\OpenDarkLivery.Candidate.exe`

Compilation Release sans avertissement ni erreur. Le lancement par **OpenDarkLivery - Recette** a ouvert ce chemin, exécuté les commandes de liaison et de remplacement sous profil isolé puis quitté avec le code 0. Icône officielle conservée. Empreintes du raccourci canonique, de la DLL rc.1 et de la DLL local007 inchangées. Préférences et disposition reprises depuis local007. Aucun fichier de palettes personnelles présent à la racine du profil local007 lors de la copie. Le magasin et le format des palettes v2 restent communs. Aucun commit ni push.

## Parcours conseillé

1. Dans **Couleurs et palettes**, choisir une teinte et ouvrir **Couleurs liées**. Nommer la couleur et cliquer sur **Créer**.
2. Sélectionner des formes. Choisir le remplissage, le contour ou un point de dégradé dans la section active puis cliquer sur **Lier**. **Appliquer** donne une valeur indépendante. **Dissocier** garde la valeur effective.
3. Choisir la ligne liée, changer la couleur active, puis cliquer sur **Modifier**. Cette validation groupe les mouvements des curseurs en une opération. Les objets de même couleur sans ce lien gardent leur apparence.
4. **Remplacer une couleur** agit par valeur RGBA. Choisir la portée et les propriétés, vérifier le décompte puis appliquer. L’option de conservation des indépendantes limite les correspondances aux propriétés déjà liées. Sans nouvelle liaison, les propriétés remplacées deviennent indépendantes.
5. Pour supprimer une couleur utilisée, choisir le remplacement par un autre identifiant, la dissociation ou l’annulation.

Le clic droit sur une nuance propose l’application ordinaire, la création liée, la création avec application liée et l’ajout à la palette personnelle. Les harmonies et l’extraction créent aussi des collections de couleurs du document. La pipette conserve le fonctionnement non destructif.

## Fonctionnement et portabilité

Le moteur `Core/LinkedInks.cs` parcourt les propriétés vectorielles compatibles et conserve les valeurs sur les formes. Chaque canal de remplissage, de contour ou de dégradé porte sa propre référence. Les groupes sont parcourus par feuilles. Les clones liés suivent leur source. Les pixels des images ne sont pas modifiés. Les variantes utilisent la projection existante, qui applique ses éventuelles surcharges locales. Les commandes de modification passent par l’historique du document. La réorganisation des nuances personnelles restaure leur ordre par identifiant, dans le magasin personnel.

ODL **V9** ajoute `globalColors` à la scène, avec un GUID, un nom et un HEX #RRGGBB ou #AARRGGBB par définition. Les styles portent `fillKey`, `strokeKey` et les points de dégradé une clé `key`. La valeur effective reste intégrée. Une référence absente entraîne une dissociation locale avec signalement dans le panneau. Le collage reprend les identifiants compatibles et en réattribue en cas de conflit. La palette d’origine n’est pas nécessaire à la réouverture. Le choix de V9 dépend de la présence de définitions, y compris inutilisées. Sans définition, le sélecteur de version antérieur reste actif. Les anciennes candidates ne lisent pas V9. Utiliser **Enregistrer sous** pour conserver aussi un exemplaire ancien.

La composition UV et Studio réutilise les textures et le moteur de rendu en place. Les changements de métadonnées seuls ne déclenchent pas le rendu Studio. Une modification RVB conserve les cartes techniques. Pour l’alpha, les masques de contributions inchangées sont réutilisés et les cartes sont recomposées avec les masques nécessaires. Les clones et les projections suivent le chemin prudent de recalcul. Aucun traitement spécifique au véhicule dans le moteur.

## Contrôles ciblés

Essais automatisés dans la candidate Windows réelle, avec événements Avalonia, appels directs et captures. Les chiffres proviennent d’exécutions ponctuelles.

| Contrôle | Résultat observé |
| --- | --- |
| A · Identité | Deux liens initialement rouges et une couleur indépendante. Seule la liaison modifiée passe au bleu. Dissociation et restauration par les commandes du panneau. |
| B · Propriétés | Fond et contour distincts, groupe, texte, points linéaire et radial, clone miroir, portée de sélection et de groupe, masquage et verrouillage. |
| C · Matériaux | Conservation du brillant et du mat sur deux objets liés. Révision des finitions stable à 1 en RVB. Un masque indépendant réutilisé après modification d’alpha. |
| D · Persistance | Sauvegarde et réouverture V9, quatre références retrouvées pour la couleur principale. Copie interdocuments, collision remappée et simulation d’une définition manquante. Lecture de trois témoins V6, V7 et V8. |
| E · Interface | Douze nuances extraites. Navigation en fin de palette de 1 800 nuances. Largeurs logiques 320, 390 et 450, avec respectivement 11, 8 et 8 lignes matérialisées. Triade de référence conservée. |
| F · Studio | Sur Corvette C7 Stingray AC 2014, réception de texture de 2 à 3. Édition 4,96 ms et mise à jour texture 345 ms. |
| G · Historique | Modification de 100 objets en 0,112 ms dans le moteur hors rendu. Retour aux 100 valeurs initiales en une annulation. Rétablissement, annulation du remplacement et déplacement de nuance vérifiés. |
| H · Exports | DDS RGBA8 relu identique octet par octet à la surface Studio protégée de 2 048 × 2 048. PNG graphique de même taille relu avec les deux couleurs effectives. |

Le premier contrôle DDS sondait un pixel protégé par le profil Studio. Le contrôle final compare tous les octets à la surface de référence après protection et compte les deux couleurs. Le PNG graphique suit le rendu documentaire sans cette protection. Les deux exports ont donc des populations différentes. Un essai intermédiaire a aussi refusé d’écraser un export de test préexistant. La réécriture est limitée au fichier de preuve.

[Commandes](../artifacts/V1-002/proof008/ink-actions.json) · [Moteur](../artifacts/V1-002/proof008/ink-core.json) · [Anciens documents](../artifacts/V1-002/proof008/ink-old.json) · [Interface](../artifacts/V1-002/proof008/ink-ui.json) · [Studio et exports](../artifacts/V1-002/proof008/ink-studio.json) · [Journal complet](../artifacts/V1-002/proof008/progression.txt)

## Captures Windows

[Liaisons](../artifacts/V1-002/proof008/liaisons.png) · [Remplacement](../artifacts/V1-002/proof008/remplacer.png) · [Compact](../artifacts/V1-002/proof008/mode0.png) · [Standard](../artifacts/V1-002/proof008/mode1.png) · [Détaillé](../artifacts/V1-002/proof008/mode2.png) · [Extraction](../artifacts/V1-002/proof008/extraction.png) · [Harmonie](../artifacts/V1-002/proof008/harmonie.png) · [Studio avant](../artifacts/V1-002/proof008/avant.png) · [Studio après](../artifacts/V1-002/proof008/apres.png)

## Périmètre et limites

Échantillon Studio AC 2014 de **1 véhicule concerné, 1 testé, 1 réussite, 0 échec final, 0 bloqué**. Atelier 2D indépendant également testé. LMU, AMS2, AC EVO, AC Rally, Project Motor Racing et modèles personnels comptent chacun zéro modèle Studio testé dans ce lot. Les lectures de documents ne valent pas essais de véhicules. Aucun inventaire exhaustif ni essai en jeu. La validation des six simulateurs reste au jalon V1.

Restent à vérifier physiquement les trois configurations d’écran et de mise à l’échelle, les trois thèmes, le glisser-déposer avec défilement, le presse-papiers entre deux processus et les dialogues de suppression. Les variantes d’équipe, la duplication de projet complète, les autres finitions et la symétrie hors clone miroir n’ont pas fait l’objet d’une recette distincte. La grille virtualise les contrôles, le JSON des palettes reste lu en entier à l’ouverture de sa section. Les captures et mesures ont été produites au fil des contrôles ciblés. La dernière compilation a été vérifiée par le parcours des commandes via le raccourci.

## Mutualisation et suivi

Comparaison en lecture seule des panneaux ODG et ODV. Leurs panneaux reposent encore sur les listes de nuances en WrapPanel et le sélecteur compact. Reporter ensemble les trois présentations, les références en infobulle, les actions de clic droit, le déplacement de nuances, la conservation des identifiants dans les styles et l’historique, le remappage au collage et les contrôles de remplacement. Le stockage V9 et la synchronisation Studio restent propres à ODL. Aucun changement dans les deux autres applications.

[GLOBAL-AI-TIME-001 JSON v1](../artifacts/V1-002/proof008/ai-time-v1.json) · [CSV v1](../artifacts/V1-002/proof008/ai-time-v1.csv). Début attesté par les métadonnées de session. Fin non encore attestée, durées et coût laissés vides. Aucun collecteur activé.
