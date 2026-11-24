# Contrats documentaires expérimentaux — 0.1.0 / schéma 1

Premier socle ODG/ODV, ciblant .NET 10. Aucune dépendance à Avalonia, au Core ODG,
au laser, au GCode, aux licences ou au matériel. Ce projet n'est pas un SDK de
plugins publié et ne fournit ni chargeur, ni découverte, ni cycle de vie.

## Lecture

L'hôte possède `IDocumentContractSession`. Il le crée, l'utilise et le libère sur
le thread propriétaire du document (thread UI dans l'application). Les appels
sont synchrones ; un worker peut analyser un snapshot déjà obtenu, sans rappeler
le document. Aucun objet mutable du Core ne traverse cette interface.

`Capture(Selection)` copie uniquement les racines sélectionnées et leurs enfants.
Un enfant déjà couvert par un ancêtre sélectionné n'est pas dupliqué ; les IDs de
la sélection restent complets. Les métadonnées des calques sont toujours présentes.
`Capture(Document)` copie les racines de tous les calques. Les collections sont des
`ImmutableArray` de valeurs ou de records scellés eux-mêmes immuables.

Les objets Path et CompoundPath exposent nœuds, segments droits/cubiques, fermeture,
règle de remplissage et styles simples. Les autres objets ont des métadonnées avec
`Kind = Unsupported`, sans conversion implicite ni copie de pixels. Les groupes
natifs simples exposent leurs enfants ; les groupes paramétriques restent unsupported.
Un style complexe est signalé par `HasUnsupportedEffects` et n'est pas réinsérable
comme s'il était intégralement représenté.

Les coordonnées sont exprimées en millimètres. La géométrie conserve les coordonnées
natives des contours. `LocalToDocument` est déjà la matrice composée du snapshot :
ne pas appliquer une seconde fois les matrices des ancêtres. Pour une définition
d'insertion, `LocalToParent` est au contraire relatif au parent. L'ordre des enfants,
racines et contours est significatif. Les calques ne portent pas de transformation.

Les IDs d'objets, nœuds et segments sont conservés, y compris par le format ODG.
`ContourSnapshot.Index` est une position ordonnée, pas un identifiant persistant :
les IDs privés des sous-contours sont recréés au rechargement natif. Les tokens
`DocumentRevision` sont opaques et liés à une session ; ne pas fabriquer un token,
ni réutiliser celui d'une autre session ou d'un fichier rechargé. La révision porte
sur le document, pas sur la sélection UI.

## Écriture limitée et contrôlée

Seule écriture de ce schéma : `InsertVectorGroup`, une racine Group non vide dans
un calque existant, visible et déverrouillé. Les enfants peuvent être des Group,
Path ou CompoundPath imbriqués, avec IDs nouveaux non vides, styles solides et
ordre explicite. L'index d'insertion est l'index natif dans le calque.

Un Path simple a un contour et `FillRule.Legacy`. Une règle EvenOdd ou NonZero
exige CompoundPath, y compris pour un seul contour. Les segments suivent l'ordre
canonique des nœuds : N segments pour un contour fermé, N−1 pour un contour ouvert.
Un segment droit n'a pas de contrôles ; les contrôles cubiques sont absolus dans
le repère natif du contour. Les indices de contours commencent à zéro et se suivent.
Un groupe n'accepte que `StyleSnapshot.Group(opacity)` : seul son facteur d'opacité
est persisté par le format natif. Les autres styles sont refusés, jamais ignorés.

```csharp
// Sur le thread propriétaire ; group est une définition détachée préparée par l'appelant.
var snapshot = session.Capture(SnapshotScope.Selection);
var operation = new InsertVectorGroup(snapshot.Revision, snapshot.ActiveLayerId,
    0, group, "Insérer les formes");
var result = session.Insert(operation);
if (result.Status == TransactionStatus.StaleRevision)
{
    // Reprendre une capture et recalculer l'opération : ne pas remplacer seulement le token.
}
```

La racine, l'historique, la sélection et l'état dirty sont préparés avant publication.
Une erreur ou annulation avant publication restaure exactement l'état initial, dont
Redo et le savepoint, sans notification intermédiaire. Un succès produit une seule
commande native Undo/Redo. Undo restaure la sélection antérieure ; Redo sélectionne
le groupe si `SelectInsertedGroup` est vrai, sinon rétablit la sélection antérieure.
Les références natives gardées par l'historique ne contiennent aucun callback plugin.

Après validation de la transaction, une exception d'observateur devient
`AppliedWithWarnings` : l'insertion est déjà appliquée et ne doit pas être soumise
une seconde fois. Les avertissements sont bornés à 32. Les relectures ou réentrées
pendant la publication sont refusées ; l'observateur doit différer sa nouvelle capture.
Les annulations après ce point de validation n'annulent pas un succès déjà publié.

`Capture` peut lever une exception de thread, disponibilité, limite ou annulation.
`Insert` retourne un statut explicite. Les appels hors thread sont refusés ; aucun
dispatcher implicite ni accès concurrent au Core n'est ajouté. L'hôte interne doit
respecter cette discipline : ces contrats ne constituent pas une sandbox pour du
code natif détenant déjà des références arbitraires au Core.

## Limites et évolution

Budgets hôte : 20 000 objets, profondeur 32, 100 000 nœuds copiés/insérés ; collecte
des identités existantes limitée à 250 000 nœuds, empreinte de révision à 64 Mio.
Les valeurs doivent respecter les limites natives de coordonnées/transformation
(module ≤ 1 000 000), y compris après composition ; les matrices sont inversibles.
Ces limites rejettent l'opération et n'appliquent jamais un sous-ensemble tronqué.

La révision parcourt objets/styles du document, même pour une petite sélection ;
les nœuds non sélectionnés ne sont pas recopiés. Ne pas faire une capture par frame.
L'analyse lourde appartient au worker, après capture. Aucun cache complet de snapshot
n'est conservé par la session. Le versionnement public et la compatibilité binaire
du futur SDK restent à décider avant publication.
