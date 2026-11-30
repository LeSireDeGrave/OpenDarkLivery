// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO;
using System.Linq;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private void ApplyBasePaint(Document document, LiveryProject project, PaintMask mask, VectorColor color) =>
        ApplyPaintEdit(document, project, mask, color, null);

    private void ApplyPaintEdit(Document document, LiveryProject project, PaintMask mask, VectorColor color, double? opacity,
        bool recordHistory = true)
    {
        var guide = LiveryTextures.TechnicalImage(document, project.GuideLayer, project.GuideHash);
        var protection = LiveryTextures.TechnicalImage(document, project.ProtectedLayer, project.ProtectedHash);
        if (color.A != 255 || mask.Coverage.Length != checked(project.Width * project.Height)
            || !mask.IsFree && (guide == null || (guide.Width, guide.Height) != (project.Width, project.Height)
                || project.ProtectedLayer.HasValue && protection == null))
            throw new InvalidDataException("Le masque et les protections doivent correspondre à l’atlas de la voiture.");
        if (!mask.IsFree)
        {
            mask = BasePaint.ExcludeProtection(mask, protection);
            if (!BasePaint.IsLimited(mask)) throw new InvalidDataException("La peinture doit couvrir une partie vérifiée de l’atlas.");
        }
        var existing = document.Layers.FirstOrDefault(layer => layer.Id == project.Paint?.Layer);
        if (existing != null && (existing.Shapes.Count != 1 || existing.Shapes[0] is not ImageShape))
            throw new InvalidDataException("Le calque de peinture contient d’autres objets. Conservez ces objets dans un calque de décoration avant de recréer la peinture.");
        var pixels = BasePaint.Tint(mask, project.Width, project.Height, color);
        if (existing?.IsLocked == true)
            throw new InvalidDataException("Déverrouillez le calque Peinture de base dans ses propriétés.");
        var layer = existing ?? new Layer(BasePaint.LayerName);
        var prior = existing?.Shapes.Single();
        var page = document.PageBounds;
        var image = new ImageShape(pixels, new(page.CenterX, page.CenterY), prior?.Id, BasePaint.LayerName) { IsLocked = true };
        image.VisualStyle.Opacity = opacity ?? prior?.VisualStyle.Opacity ?? 1;
        image.SetSampling(ImageSampling.Pixelated);
        if (image.Width != page.Width || image.Height != page.Height) image.Resize(page.Width, page.Height);
        var paint = new LiveryBasePaint(layer.Id, project.Game, project.Vehicle, BasePaint.TextureRole(project.Game), project.GuideHash,
            mask.Origin, mask.Source, mask.SourceHash, project.ProtectedHash, color.ToHex(), pixels.ContentKey, mask.OriginalSourceHash);
        if (paint == project.Paint && prior?.VisualStyle.Opacity == image.VisualStyle.Opacity
            && BasePaint.Pixels(document, project) != null) return;
        var updated = project with { Paint = paint };
        updated.Validate();
        if (recordHistory)
        {
            document.History.Push(new LiveryEdit(BasePaint.LayerName, () => Edit(true), () => Edit(false)));
            RedrawShapes();
        }
        else Edit(true);

        void Edit(bool forward)
        {
            using var batch = document.DeferStateChanges();
            if (forward && existing == null)
            {
                document.AddLayer(layer);
                document.MoveLayer(layer, 0);
            }
            layer.Shapes.Clear();
            if (forward) layer.Shapes.Add(image);
            else if (prior != null) layer.Shapes.Add(prior);
            document.Livery = forward ? updated : project;
            if (!forward && existing == null) document.RemoveLayer(layer);
        }
    }
}
