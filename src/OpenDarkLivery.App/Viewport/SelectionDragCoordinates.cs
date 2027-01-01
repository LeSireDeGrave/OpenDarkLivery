// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 LeSireDeGrave (Pinel S.)
// Extracted/adapted for OpenDarkLivery, 2026-11-19. See Docs/ODL-PROVENANCE.json.
/*
 * OpenDarkGrave - Logiciel de gravure laser open-source
 *
 * Copyright (C) 2026 LeSireDeGrave (Pinel S.)
 *
 * Ce programme est un logiciel libre : vous pouvez le redistribuer
 * et/ou le modifier selon les termes de la GNU General Public License
 * telle que publiee par la Free Software Foundation, version 3 ou
 * (a votre choix) toute version ulterieure.
 *
 * Ce programme est distribue dans l'espoir qu'il sera utile,
 * mais SANS AUCUNE GARANTIE ; sans meme la garantie implicite de
 * COMMERCIALISATION ou d'ADAPTATION A UN OBJET PARTICULIER.
 * Consultez la GNU General Public License pour plus de details.
 *
 * Vous avez du recevoir une copie de la GNU General Public License
 * avec ce programme. Si ce n'est pas le cas, consultez :
 * <https://www.gnu.org/licenses/gpl-3.0.html>.
 */

using System;
using Avalonia;

namespace OpenDarkLivery.App.Viewport;

/// <summary>
/// Maintient séparés le rectangle visuel en pixels écran et le rectangle métier
/// en millimètres monde. Les points écran sont toujours relatifs à la surface
/// d'interaction non transformée.
/// </summary>
public readonly record struct SelectionDragCoordinates(Rect ScreenBounds, Rect WorldBounds)
{
    public static SelectionDragCoordinates Calculate(
        ViewportState viewport,
        Point startScreen,
        Point currentScreen)
    {
        ArgumentNullException.ThrowIfNull(viewport);
        var startWorld = viewport.ScreenToWorld(startScreen);
        var currentWorld = viewport.ScreenToWorld(currentScreen);
        return new SelectionDragCoordinates(
            CreateBounds(startScreen, currentScreen),
            CreateBounds(startWorld, currentWorld));
    }

    private static Rect CreateBounds(Point first, Point second) => new(
        Math.Min(first.X, second.X),
        Math.Min(first.Y, second.Y),
        Math.Abs(second.X - first.X),
        Math.Abs(second.Y - first.Y));
}
