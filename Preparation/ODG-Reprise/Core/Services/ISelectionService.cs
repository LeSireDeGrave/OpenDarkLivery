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

namespace OpenDarkLivery.Candidate.Core.Services;

/// <summary>
/// Service de gestion de la sélection des formes.
/// Encapsule la logique de sélection, désélection et multi-sélection.
/// </summary>
public interface ISelectionService
{
    /// <summary>
    /// Déclenché quand l'ensemble des formes sélectionnées change.
    /// </summary>
    event Action<SelectionChangedEventArgs>? SelectionChanged;

    /// <summary>
    /// Sélectionne une forme unique, en remplaçant la sélection actuelle.
    /// </summary>
    void Select(IShape shape);

    /// <summary>Remplace la sélection en une seule notification, dans l'ordre fourni.</summary>
    void ReplaceSelection(IEnumerable<IShape> shapes);

    /// <summary>
    /// Ajoute une forme à la sélection (multi-sélection).
    /// N'a pas d'effet si la forme est déjà sélectionnée.
    /// </summary>
    void AddToSelection(IShape shape);

    /// <summary>
    /// Retire une forme de la sélection.
    /// N'a pas d'effet si la forme n'est pas sélectionnée.
    /// </summary>
    void RemoveFromSelection(IShape shape);

    /// <summary>
    /// Toggle la sélection d'une forme.
    /// - Si elle est sélectionnée, la retire.
    /// - Si elle n'est pas sélectionnée, l'ajoute.
    /// </summary>
    void Toggle(IShape shape);

    /// <summary>
    /// Désélectionne toutes les formes.
    /// </summary>
    void DeselectAll();

    /// <summary>
    /// Retourne une copie en lecture seule de la collection des formes sélectionnées.
    /// </summary>
    IReadOnlyList<IShape> GetSelectedShapes();

    /// <summary>
    /// Retourne le nombre de formes sélectionnées.
    /// </summary>
    int GetSelectionCount();

    /// <summary>
    /// Vérifie si une forme est sélectionnée.
    /// </summary>
    bool IsSelected(IShape shape);

    /// <summary>
    /// Retourne true si au moins une forme est sélectionnée.
    /// </summary>
    bool HasSelection { get; }
}

/// <summary>
/// Arguments d'événement pour les changements de sélection.
/// </summary>
public class SelectionChangedEventArgs : EventArgs
{
    /// <summary>
    /// Formes ajoutées à la sélection.
    /// </summary>
    public IReadOnlyList<IShape> Added { get; init; } = new List<IShape>();

    /// <summary>
    /// Formes retirées de la sélection.
    /// </summary>
    public IReadOnlyList<IShape> Removed { get; init; } = new List<IShape>();

    /// <summary>
    /// Indique si la sélection a été complètement vidée.
    /// </summary>
    public bool IsCleared { get; init; }
}
