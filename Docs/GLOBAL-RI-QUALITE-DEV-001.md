## GLOBAL-RI-QUALITE-DEV-001 — Qualité du développement du studio Le Sire de Grave

Cette méthode est permanente pour tous les logiciels actuels et futurs du studio, sous Windows, Linux et macOS selon leurs plateformes. Elle couvre notamment OpenDarkLivery, OpenDarkGrave, OpenDarkVector, OpenDarkProject, OpenDarkMonitor, OpenDarkAI Core, OpenDarkAI Studio, Opus Nova, SURGO-VIVAM, Lecteur Word et CM-ACR.

Comprendre avant de coder. Prévenir avant de corriger. Préserver avant d'optimiser. Tester intelligemment, pas massivement.

Les règles locales et les contrôles obligatoires de chaque projet restent applicables. Les deux à cinq contrôles sont un repère pour les corrections ciblées, sans plafond pour les exigences de sécurité, de santé, d'intégrité ou de qualification. Si une exigence dépasse l'autorisation du lot, suspendre l'action concernée et demander une décision. Chaque autorisation reste limitée à son objet.

### RI-DEV-QUALITE-001 — Comprendre avant de modifier

Avant toute modification du code :

- Comprendre le fonctionnement existant.
- Identifier la cause réelle du problème.
- Examiner les dépendances directement concernées.
- Vérifier si une solution existe déjà.
- Identifier les conséquences de la correction.

Ne pas programmer à l'aveugle.
Ne pas multiplier les hypothèses non vérifiées.
Ne pas recréer une fonction existante.

Limiter cette analyse au périmètre utile.

### RI-DEV-QUALITE-002 — Corriger la cause et non le symptôme

Privilégier les corrections à la source.

Interdiction de :

- Masquer un dysfonctionnement.
- Supprimer une fonctionnalité pour éviter une erreur.
- Dégrader une fonctionnalité pour en corriger une autre.
- Ajouter des exceptions arbitraires.
- Introduire des contournements non justifiés.
- Masquer les avertissements du compilateur.
- Désactiver les protections pour faire réussir un test.

Tout contournement exceptionnel doit être justifié,
documenté et signalé à l'utilisateur.

### RI-DEV-QUALITE-003 — Prévention des régressions

Toute correction doit préserver les acquis.

Avant de modifier une fonction, identifier ses
interactions avec les fonctions qui en dépendent.

Exemple :

Une optimisation du rendu peut affecter :

- Le zoom.
- Le cache.
- Les transformations.
- La perspective.
- Les masques.
- La composition des calques.
- L'export.
- La sauvegarde et la réouverture.

Ne pas considérer ces interactions comme indépendantes
lorsqu'elles utilisent le même moteur.

La prévention des régressions doit être réalisée
principalement par la compréhension du code et
la conception de la correction.

Elle ne doit pas servir de prétexte à des heures de tests.

### RI-DEV-QUALITE-004 — Mutualisation et cohérence

Privilégier les composants existants et réutilisables.

Lorsque plusieurs logiciels partagent une architecture
ou un moteur commun :

- Identifier les corrections mutualisables.
- Éviter les implémentations divergentes inutiles.
- Respecter les spécificités de chaque application.
- Documenter les corrections à reporter.

Ne pas modifier automatiquement les autres logiciels
sans autorisation de l'utilisateur.

Ne pas entreprendre de refonte architecturale
non demandée.

### RI-DEV-QUALITE-005 — Autocontrôle avant compilation

Relire systématiquement les modifications avant
de lancer la compilation.

Vérifier notamment :

- Déclaration et initialisation des variables.
- Portée des variables.
- Conflits de noms.
- Nullabilité.
- Signatures des méthodes.
- Références et dépendances.
- Gestion des événements.
- Gestion des ressources.
- Libération de la mémoire.
- Cohérence des modifications.

Ne pas utiliser le compilateur comme un outil
de recherche répétitive d'erreurs élémentaires.

Ne lancer aucune compilation intermédiaire
sans nécessité réelle ou autorisation.

Lorsque l'utilisateur autorise une seule compilation,
cette limite est impérative.

En cas d'échec, identifier et documenter le problème.

Ne jamais dépasser le nombre de compilations autorisé.

### RI-DEV-QUALITE-006 — Tests intelligents et proportionnés

La qualité des tests prime sur leur quantité.

Pour une correction ciblée :

- Vérifier le problème réellement signalé.
- Vérifier les fonctions directement dépendantes.
- Reproduire les manipulations réelles de l'utilisateur.

Privilégier généralement deux à cinq contrôles
représentatifs lorsque le périmètre le permet.

Réutiliser les contrôles existants lorsqu'ils sont adaptés.

Ne pas lancer systématiquement :

- Toute la suite de tests.
- Des audits généraux.
- Des qualifications multi-OS.
- Des tests redondants.
- Des centaines de scénarios.
- Des campagnes de performance interminables.
- Des tests sur des fonctions non modifiées.

Le nombre de tests exécutés n'est pas un indicateur
suffisant de la qualité d'un logiciel.

Les contrôles supplémentaires réellement nécessaires,
notamment pour la sécurité, l'intégrité des données
ou les fonctionnalités médicales, restent obligatoires.

Si leur périmètre dépasse les limites autorisées,
signaler le blocage et demander une décision utilisateur.

### RI-DEV-QUALITE-007 — Recette utilisateur réelle

Distinguer obligatoirement :

- Compilation réussie.
- Tests techniques réussis.
- Contrôles fonctionnels réalisés.
- Recette utilisateur validée.

Ne jamais annoncer une validation utilisateur
sans confirmation explicite de l'utilisateur.

Lorsqu'il indique qu'il réalisera lui-même la recette,
ne pas multiplier les simulations de cette recette.

Installer la version autorisée après les contrôles
indispensables, puis STOP pour recette utilisateur.

### RI-DEV-QUALITE-008 — Économie de temps et de crédits

Limiter la consommation de ressources.

Interdiction de :

- Recommencer des analyses déjà réalisées sans raison.
- Répéter des tests dont le résultat reste valable.
- Produire des rapports disproportionnés.
- Multiplier les agents sans nécessité.
- Recompiler uniquement pour produire une preuve.
- Réinstaller une version déjà installée et vérifiée.
- Multiplier artificiellement les versions candidates.
- Relancer automatiquement une opération en échec
  sans avoir identifié sa cause.

Concentrer le travail sur la réalisation du résultat.

### RI-DEV-QUALITE-009 — Préservation et réversibilité

Préserver systématiquement :

- Les fonctionnalités déjà validées.
- Les documents et données utilisateur.
- Les préférences.
- Les ressources personnelles.
- Les configurations.
- Les versions précédemment opérationnelles.

Conserver une solution de retour arrière adaptée.

Ne pas supprimer les données ou les protections
pour faciliter une correction.

Respecter les règles de confidentialité et de sécurité
propres à chaque logiciel.

### RI-DEV-QUALITE-010 — Gel fonctionnel et maturation

Lorsqu'un logiciel approche de sa V1 :

- Respecter le gel fonctionnel demandé.
- Corriger les anomalies existantes.
- Améliorer l'ergonomie.
- Optimiser les performances.
- Finaliser la documentation.
- Préserver les acquis.

Ne pas ajouter de nouvelles fonctionnalités
sans demande explicite.

Ne pas transformer une correction ciblée
en chantier de refonte générale.

### RI-DEV-QUALITE-011 — Honnêteté des résultats

Ne jamais inventer :

- Des résultats de tests.
- Des mesures de performances.
- Des compatibilités.
- Des installations.
- Des validations.
- Des corrections prétendument effectuées.

Distinguer les résultats mesurés des objectifs.
Signaler les limites et les fonctions non vérifiées.

Ne pas présenter une compilation réussie comme
une garantie de fonctionnement complet.

### RI-DEV-QUALITE-012 — Livraison synthétique

À la fin d'un chantier, fournir :

- Cause du problème.
- Correction apportée.
- Fonctionnalités préservées.
- Résultat de la compilation.
- Résultat des contrôles ciblés.
- Version éventuellement installée.
- Anomalies ou limitations restantes.

Ne pas produire de rapports volumineux
lorsqu'un bilan synthétique suffit.

Respecter les autorisations relatives aux commits,
push, tags, publications et installations.
