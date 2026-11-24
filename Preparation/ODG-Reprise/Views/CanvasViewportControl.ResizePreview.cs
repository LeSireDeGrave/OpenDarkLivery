// SPDX-License-Identifier: GPL-3.0-or-later
using OpenDarkLivery.Candidate.Viewport;

namespace OpenDarkLivery.Candidate.Views;
public partial class CanvasViewportControl
{
    private TransformationOverlayLayout? _resizePreviewLayout;
    internal void SetResizePreviewLayout(TransformationOverlayLayout? layout)
    {
        _resizePreviewLayout = layout;
        RedrawTransformationOverlay();
    }
}
