/*
 * OpenDarkGrave - Logiciel de gravure laser open-source
 * 
 * Copyright (C) 2026 LeSireDeGrave (Pinel S.)
 * 
 * Ce programme est un logiciel libre : vous pouvez le redistribuer
 * et/ou le modifier selon les termes de la GNU General Public License
 * telle que publiée par la Free Software Foundation, version 3 ou
 * (à votre choix) toute version ultérieure.
 * 
 * Ce programme est distribué dans l'espoir qu'il sera utile,
 * mais SANS AUCUNE GARANTIE ; sans même la garantie implicite de
 * COMMERCIALISATION ou d'ADAPTATION À UN OBJET PARTICULIER.
 * Consultez la GNU General Public License pour plus de détails.
 * 
 * Vous avez dû recevoir une copie de la GNU General Public License
 * avec ce programme. Si ce n'est pas le cas, consultez :
 * <https://www.gnu.org/licenses/gpl-3.0.html>.
 */

using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core.Services;

/// <summary>
/// Implémentation du service de sélection des formes.
/// Gère la sélection, la désélection et la multi-sélection avec synchronisation
/// de la propriété IsSelected de chaque forme.
/// 
/// Détails d'implémentation:
/// - Utilise List<IShape> pour préserver l'ordre de sélection.
/// - Cache une vue ReadOnlyCollection pour éviter allocations répétées en GetSelectedShapes().
/// - Complexité: Select() O(n), AddToSelection() O(n), RemoveFromSelection() O(n), DeselectAll() O(n).
/// </summary>
public sealed partial class SelectionService : ISelectionService
{
    private readonly List<IShape> _selectedShapes = new();
    private System.Collections.ObjectModel.ReadOnlyCollection<IShape>? _readOnlyView;

    public event Action<SelectionChangedEventArgs>? SelectionChanged;

    public void ReplaceSelection(IEnumerable<IShape> shapes)
    {
        EnsureNoContractMutation();
        using var performance = OpenDarkLivery.Candidate.Core.InteractionPerformance.Measure("SelectionService.ReplaceSelection");
        ArgumentNullException.ThrowIfNull(shapes);
        var next = shapes.Distinct().ToArray();
        if (next.Any(shape => shape == null)) throw new ArgumentException("La sélection contient un objet null.", nameof(shapes));
        if (_selectedShapes.SequenceEqual(next)) return;
        var removed = _selectedShapes.Except(next).ToArray();
        var added = next.Except(_selectedShapes).ToArray();
        foreach (var shape in removed) shape.IsSelected = false;
        _selectedShapes.Clear();
        _selectedShapes.AddRange(next);
        // Removing a selected parent also clears its descendants' flags.
        foreach (var shape in next) shape.IsSelected = true;
        using var publication = InteractionPerformance.Measure("SelectionService.Publish");
        SelectionChanged?.Invoke(new SelectionChangedEventArgs
        {
            Added = added, Removed = removed, IsCleared = next.Length == 0
        });
    }

    public void Select(IShape shape)
    {
        EnsureNoContractMutation();
        if (shape == null)
            throw new ArgumentNullException(nameof(shape));

        // Si la forme est déjà la seule sélectionnée, rien à faire
        if (_selectedShapes.Count == 1 && _selectedShapes[0] == shape)
            return;

        // Collecter les formes à retirer (toutes sauf celle-ci)
        var removed = new List<IShape>(_selectedShapes);
        var added = new List<IShape>();

        // Si la forme était déjà sélectionnée, la retirer de la liste des retraits
        var shapeWasAlreadySelected = removed.Remove(shape);

        // Désélectionner les formes qui ne font plus partie de la sélection
        foreach (var s in removed)
        {
            s.IsSelected = false;
        }

        // Vider et reconstruire avec la seule forme désirée
        _selectedShapes.Clear();
        _selectedShapes.Add(shape);
        // NE PAS invalider _readOnlyView - elle wraps _selectedShapes et se met à jour automatiquement

        // Marquer la forme comme sélectionnée si elle ne l'était pas
        if (!shapeWasAlreadySelected)
        {
            shape.IsSelected = true;
            added.Add(shape);
        }

        // Déclencher l'événement seulement si changement réel
        if (added.Count > 0 || removed.Count > 0)
        {
            SelectionChanged?.Invoke(new SelectionChangedEventArgs
            {
                Added = added,
                Removed = removed,
                IsCleared = false
            });
        }
    }

    public void AddToSelection(IShape shape)
    {
        EnsureNoContractMutation();
        using var performance = OpenDarkLivery.Candidate.Core.InteractionPerformance.Measure("SelectionService.AddToSelection");
        if (shape == null)
            throw new ArgumentNullException(nameof(shape));

        // Éviter les doublons: si déjà sélectionnée, ne rien faire
        if (_selectedShapes.Contains(shape))
            return;

        // Ajouter à la fin (préserve l'ordre)
        _selectedShapes.Add(shape);
        // NE PAS invalider _readOnlyView - elle wraps _selectedShapes et se met à jour automatiquement
        shape.IsSelected = true;

        SelectionChanged?.Invoke(new SelectionChangedEventArgs
        {
            Added = new List<IShape> { shape },
            Removed = new List<IShape>(),
            IsCleared = false
        });
    }

    public void RemoveFromSelection(IShape shape)
    {
        EnsureNoContractMutation();
        if (shape == null)
            throw new ArgumentNullException(nameof(shape));

        // Si la forme n'est pas sélectionnée, rien à faire
        if (!_selectedShapes.Contains(shape))
            return;

        _selectedShapes.Remove(shape);
        // NE PAS invalider _readOnlyView - elle wraps _selectedShapes et se met à jour automatiquement
        shape.IsSelected = false;

        SelectionChanged?.Invoke(new SelectionChangedEventArgs
        {
            Added = new List<IShape>(),
            Removed = new List<IShape> { shape },
            IsCleared = false
        });
    }

    public void Toggle(IShape shape)
    {
        EnsureNoContractMutation();
        if (shape == null)
            throw new ArgumentNullException(nameof(shape));

        if (_selectedShapes.Contains(shape))
        {
            RemoveFromSelection(shape);
        }
        else
        {
            AddToSelection(shape);
        }
    }

    public void DeselectAll()
    {
        EnsureNoContractMutation();
        if (_selectedShapes.Count == 0)
            return;

        // Copier la liste avant de la vider (pour l'événement)
        var removed = new List<IShape>(_selectedShapes);

        // Désélectionner chaque forme - O(n)
        foreach (var shape in removed)
        {
            shape.IsSelected = false;
        }

        // Vider - O(1)
        _selectedShapes.Clear();
        // NE PAS invalider _readOnlyView - elle wraps _selectedShapes et se met à jour automatiquement

        SelectionChanged?.Invoke(new SelectionChangedEventArgs
        {
            Added = new List<IShape>(),
            Removed = removed,
            IsCleared = true
        });
    }

    public IReadOnlyList<IShape> GetSelectedShapes()
    {
        // Cache la vue ReadOnly pour éviter allocations répétées
        // AsReadOnly() wraps la liste interne, donc reste à jour automatiquement
        if (_readOnlyView == null)
        {
            _readOnlyView = _selectedShapes.AsReadOnly();
        }
        return _readOnlyView;
    }

    public int GetSelectionCount()
    {
        return _selectedShapes.Count;
    }

    public bool IsSelected(IShape shape)
    {
        if (shape == null)
            return false;

        return _selectedShapes.Contains(shape);
    }

    public bool HasSelection => _selectedShapes.Count > 0;
}
