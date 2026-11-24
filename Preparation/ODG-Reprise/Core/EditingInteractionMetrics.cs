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

namespace OpenDarkLivery.Candidate.Core;

/// <summary>
/// Screen-space dimensions used only for editing feedback and pointer interaction.
/// They are converted to world units immediately before rendering on the transformed canvas.
/// </summary>
public static class EditingInteractionMetrics
{
    public const double ScreenHitTolerancePx = 8;
    public const double SelectionPreviewToleranceScreenPx = 5;
    public const double SelectionDragThresholdScreenPx = 4;
    public const double SelectionRectangleStrokeScreenPx = 1;
    public const double NormalShapeStrokeScreenPx = 3;
    public const double SelectedShapeStrokeScreenPx = 4;
    public const double NormalLineStrokeScreenPx = 4;
    public const double SelectedLineStrokeScreenPx = 5;
    public const double PreviewStrokeIncreaseScreenPx = 2;

    public static double ToWorldUnits(double screenPixels, double effectivePixelsPerMillimeter)
    {
        if (!double.IsFinite(screenPixels) || screenPixels < 0)
            throw new ArgumentOutOfRangeException(nameof(screenPixels));
        if (!double.IsFinite(effectivePixelsPerMillimeter) || effectivePixelsPerMillimeter <= 0)
            throw new ArgumentOutOfRangeException(nameof(effectivePixelsPerMillimeter));

        return screenPixels / effectivePixelsPerMillimeter;
    }

    public static bool IsSelectionDrag(double deltaScreenX, double deltaScreenY) =>
        deltaScreenX * deltaScreenX + deltaScreenY * deltaScreenY >
        SelectionDragThresholdScreenPx * SelectionDragThresholdScreenPx;

    public static bool ShouldClearSelectionOnEmptyRelease(bool isSelectionDrag, bool additive) =>
        !isSelectionDrag && !additive;
}
