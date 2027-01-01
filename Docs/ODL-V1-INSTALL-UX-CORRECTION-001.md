# ODL-V1-INSTALL-UX-CORRECTION-001 — local016

**GO installation — recette utilisateur en attente.** Candidate privée installée et ouverte le 20 décembre 2026 à 23 h 47 depuis le raccourci officiel. local015 et son raccourci de retour, Avalonia 12.2.2 et les 777 dossiers automobiles vérifiés. Les sources de local013 à local015 sont reprises. Aucun commit ni push.

## Assistant d'installation restauré

Les six profils du catalogue actif (Assetto Corsa 2014, AC EVO, AC Rally, AMS2, LMU et Project Motor Racing) utilisent de nouveau l'assistant existant à trois étapes Choisir, Installer et Visualiser. Le mode guidé est l'entrée par défaut. Le panneau technique de local015 est réservé au mode manuel AMS2, LMU, Rally et EVO ; AC et PMR conservent leurs commandes manuelles spécialisées historiques. Les profils suspendus ou absents du catalogue actif, dont iRacing, ACC et rFactor 2, ne sont pas activés par cette correction. LibreCorsa conserve son parcours spécifique existant.

Le précontrôle commun réutilise les preuves du catalogue et les références officielles vérifiables. Pour un gabarit ou une ressource non vérifiés, l'étape Choisir identifie le problème et propose Vérifier le gabarit et les ressources, puis reprend l'assistant après correction. La correspondance du guide est contrôlée par ses pixels et ses dimensions. Les ressources d'origine LMU peuvent être reprises d'un PSD officiel reconnu ; une ressource différente nécessite une preuve ou la configuration manuelle. Les choix validés sont mémorisés dans le journal local et contrôlés à nouveau avant toute réutilisation. Les slots AMS2 restent liés au véhicule et au build. Les profils gardent leurs propres contrôles de destination.

- **AMS2** : sélection des livrées et slots vérifiés, reprise automatique d'un slot toujours valide, préparation DDS/BC3, remplacement avec sauvegarde et visualisation. En l'absence d'identifiant vérifié, le guide explique comment le relever.
- **LMU** : ancien assistant restauré, utilisation du moteur d'installation des deux TGA RVB 24 bits non compressés pour les projets ODL, écriture limitée à la paire dans UserData/Liveries et restauration transactionnelle en cas d'échec. Les sauvegardes des versions précédentes sont conservées dans le profil ODL, hors du dossier du jeu. L'assistant indique Reload et l'utilisateur demeure maître de toute publication en ligne.
- **AC EVO** : une association compatible est proposée en mise à jour. Pour une livrée externe distincte liée à la même voiture sauvegardée, le remplacement est possible après choix et acceptation explicites dans l'assistant, si manifeste, texture et dossier ordinaire sont vérifiables. Le dossier précédent est sauvegardé intégralement et restaurable. Si la destination est ambiguë ou incompatible, l'assistant propose les autres sauvegardes compatibles, la création d'une sauvegarde dans EVO et l'export manuel.
- **AC, Rally et PMR** : assistants historiques et vérifications propres conservés, mémorisation des destinations et reprise de la préparation quand le choix est déterminé.

## Contrôles techniques ciblés

Quatre réussites : routage des six profils actifs et exclusion des profils suspendus ou absents ; précontrôle et réutilisation d'une preuve de guide ; paire LMU non compressée, remplacement, sauvegarde externe et restauration en préservant les autres fichiers ; remplacement EVO explicitement accepté et restauration intégrale du dossier précédent.

La première compilation a nécessité une correction de noms de variables. A, B et C ont réussi lors du premier passage de recette ; D a révélé une limitation de chemin long propre au lecteur de fichiers reçus, corrigée dans le contrôle des dossiers EVO existants. Seul D a ensuite été relancé, avec succès. Compilation Release finale sans erreur, 24 avertissements historiques des projets Studio3D et tests, aucun avertissement dans la candidate. Aucune campagne antérieure relancée.

Les contrôles ont utilisé des données synthétiques isolées, sans lancer les jeux ni rechercher de projets personnels. L'apparence du parcours dans la fenêtre réelle et les installations réelles dans les simulateurs restent à valider par l'utilisateur.
