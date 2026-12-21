# ODL-V1-INSTALL-PREFLIGHT-004 — local017

**GO installation — recette utilisateur en attente.** Candidate privée lancée depuis le raccourci officiel le 21 décembre 2026 à 00 h 04. local016 est conservée pour retour arrière, Avalonia 12.2.2 et les 777 dossiers automobiles sont vérifiés.

## Corrections

Le moteur précédent arrêtait la vérification dès qu'une ressource technique ou sa preuve manquait. L'extracteur LMU limitait également la préparation complète à un véhicule et ne reconnaissait pas l'appellation officielle Numplates. Le PSD Mercedes-AMG LMGT3 2025 contient pourtant les plaques, les régions de matériaux et les niveaux requis.

Le précontrôle commun recherche la référence locale du véhicule, compare les empreintes et le contenu normalisé des pixels, puis récupère les informations vérifiables. La récupération est utilisée à l'ouverture des projets ainsi qu'au précontrôle, à l'export et à l'installation. Les ressources techniques récupérées sont intégrées avec l'historique d'annulation. Les ressources modifiées ou incompatibles exigent la résolution du conflit. Le précontrôle propre à chaque profil demeure actif.

L'extracteur LMU reconnaît les appellations de plaques, récupère les groupes visibles, les régions et les niveaux et peut reconnaître l'ancienne protection partielle pour la compléter. Les réglages personnalisés présents dans le projet sont conservés. Le profil et le transfert utilisent le même encodeur TGA non compressé, 24 bits RVB par défaut, peinture RGBA 32 bits si l'option existante est cochée, régions RVB 24 bits. La sauvegarde et la restauration de la paire restent transactionnelles. [Guide officiel LMU](https://guide.lemansultimate.com/hc/en-gb/articles/13211180344719-How-to-Create-Upload-and-Manage-custom-liveries-in-Le-Mans-Ultimate).

L'assistant Choisir / Installer / Visualiser, les parcours AMS2 et EVO et les autres fonctionnalités de local016 sont conservés. Le libellé de l'option TGA correspond désormais à son encodage réel.

## Contrôles et limites

- A — PSD officiel Mercedes 4096 × 4096, projet témoin avec preuve, régions et protection complète manquantes : récupération réussie.
- B — guide de même résolution avec pixels différents : refus et aucune preuve attribuée.
- C — vérification des deux formats TGA non compressés, écriture de la paire, remplacement, sauvegarde et restauration avec conservation d'un troisième fichier : réussi.

Trois contrôles techniques réussis en 8 secondes de tests. Compilation Release réussie, 0 erreur et 24 avertissements des projets Studio et tests. Lancement de l'installation réelle confirmé. Les contrôles portent sur le moteur et le transfert isolé. La recette de l'assistant dans les six simulateurs, les ressources personnalisées et les autres véhicules restent à qualifier. Aucun projet personnel utilisé et aucun jeu lancé. Aucun commit ni push.
