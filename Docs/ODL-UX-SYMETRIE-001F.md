# ODL-UX-SYMETRIE-001F — Rapport de clôture

**14 décembre 2026 · PC-GAMING · Lots ODL-UX-SYMETRIE-001 à 001F clôturés sur le périmètre 2D.**

Le propriétaire a validé les **sept contrôles sur sept** de la livrée PX dans le showroom natif d’Automobilista 2, build 25391793, Oreca 07 LMP2 IMSA, variante `oreca_07`. La vue en plongée fournie a été conservée au format PNG, 2 048 × 857 pixels. Le verdict sur les sept contrôles est celui du propriétaire. Réserve colorimétrique levée le 14 décembre 2026. Le propriétaire confirme que l’écart apparent de teinte entre le canevas et le showroom AMS2 provient de la capture d’écran.

## Restauration AMS2

Après vérification du XML de recette, de la sauvegarde et du DDS, le XML original a été rétabli. Seul le fichier temporaire `odl-001f-px-recette.dds` a été supprimé du jeu. Les sept fichiers d’origine ont été contrôlés deux fois sur disque. Le jeu était ouvert lors de la restauration. Le résultat après rechargement du jeu n’a pas été observé.

| Fichier ou contrôle | SHA-256 vérifié |
| --- | --- |
| oreca_07.xml restauré | `28D317E912F30A48A46A9605AC4B90B5FB5F711DB521104F0D1353E42D7B4BA0` |
| odl-body-53.dds et odl-body-55.dds inchangés | `1CB5947C4A253C84958F5DDFE58F3F120F6B57DD549058C05DC2EC16104CEE84` |
| Projet PX original inchangé | `4FE01C6593D740D9C60D5A178C55466C99A16BF3D9D30C53F241CA1DB0DB4A01` |
| DDS 001E validé et réexporté depuis la Release installée | `8AFC2621A537A0D1FEF1BB48D780F22005B338D7CD039C1D56C9A1DB349C27B5` |

Le XML associe à nouveau 53 à `odl-body-53.dds` et maintient 55 sur `odl-body-55.dds`. La transaction initiale reste intacte pour l’historique. Le relevé final `restauration.csv` fait foi pour les sept fichiers.

## Release canonique et portée de la qualification

Le raccourci Bureau `OpenDarkLivery.lnk` a lancé OpenDarkLivery, processus 32612 répondant, depuis l’unique répertoire marqué `.odl-launch-complete` sur E:.

`E:\OpenDarkLivery\Development\desktop-runtime\release-f68ffd478bdcaecedd017804fc347e81f346acb934f9dff302c22c32a52a856a`

La [campagne 001E](ODL-UX-SYMETRIE-001E.md) conserve **634 scénarios distincts réussis, zéro échec** pour `OpenDarkLivery.Studio3D.dll` de SHA-256 `2A952712AB9CC97EA3DA260A5259FB5588EDD846E60F9AE977336D78A1F523E6`. Le lanceur du Bureau utilise une autre cible. La Release 2D a été compilée depuis les sources disponibles sans changement de code et sans restaurer de dépendances. Son fichier `OpenDarkLivery.Candidate.dll` a pour SHA-256 `9A160A91231781971023E3568C925A03E5F878734BF4ECF9255E6E8868307FFC`.

**L’identité binaire avec Studio 001E n’est pas établie.** Les empreintes de 626 fichiers C# communs figurent dans les deux PDB. Deux autres empreintes recherchées sont absentes des deux fichiers. Ce contrôle ne permet pas de reporter les 634 résultats sur la Release 2D.

Le banc Windows a utilisé un lien physique temporaire vers la DLL installée, avec un profil isolé. **18 contrôles ciblés réussis, zéro échec, zéro ignoré.** La recette a déplacé le maître, contrôlé la propagation et les corrections locales, sauvegardé une copie ODL de schéma 6, puis rouvert celle-ci dans une seconde fenêtre. Le lien, les transformations et les limites du clone sont conservés. Réinitialisation, annulation et dissociation ont été vérifiées. La répétition avec export a reproduit à l’octet près le PNG, le DDS et la capture du clone de 001E. Elle ne s’ajoute pas au décompte distinct.

## Preuves et stockage

Dossier de référence sous `E:\OpenDarkLivery\Development\qualification\ODL-UX-SYMETRIE-001F`.

- `AMS2-PX-utilisateur.png` contient la capture fournie. SHA-256 du PNG archivé `A53130C016C6D4EED18159D74BE4DDA563ECFEF55D508DED965B1E069362D917`.
- `Release-001F.png` montre la fenêtre réelle lancée par le Bureau. `Oreca\01-oreca-clone-lie-corrige.png` montre le banc Windows sur la DLL installée.
- `lancement.json`, `identite.txt`, `sources.csv`, `release.trx`, `export.trx`, `comparaison.csv`, les copies V6 et `empreintes.csv` documentent les contrôles. Les exports de référence restent dans le dossier 001E.

La Release occupe 77 185 216 octets et le dossier de preuves 21 996 834 octets. La précédente Release 001 sert de retour arrière sous `E:\OpenDarkLivery\Recovery\avant-001F-86B303C23323`. Les sorties bin et obj du banc Windows ont été retirées (869 983 342 octets logiques, lien physique inclus), ainsi que les profils isolés et les doublons d’export vérifiés. Les sorties usuelles du lanceur restent nécessaires. Au relevé après nettoyage, l’espace libre a diminué de 587 079 680 octets sur C: et de 103 460 864 octets sur E: depuis le premier relevé. Ces variations concernent les volumes entiers.

[ODL-PERFORMANCE-CLONES-001](FEUILLE-DE-ROUTE.md#qualification-et-livraison) reste à planifier. Aucun changement de code ni de charte UX. Studio 3D et AutoMesh restent suspendus. Aucun commit ni push.
