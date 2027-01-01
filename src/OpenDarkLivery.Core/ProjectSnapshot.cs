// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Immutable;

namespace OpenDarkLivery.Core;

public sealed record ItemAppearance(uint FillArgb, uint StrokeArgb = 0xFF483D8B, double StrokeWidth = 1, double Opacity = 1)
{
    public static ItemAppearance For(ItemKind kind) => new(kind switch
    {
        ItemKind.Rectangle => 0xFF6495ED,
        ItemKind.Ellipse => 0xFFFF7F50,
        ItemKind.Text => 0xFF000000,
        _ => 0x00000000
    });
}

public sealed record ProjectSnapshot(Guid Id, double PageWidth, double PageHeight, ImmutableArray<LiveryItem> Items)
{
    public void Validate()
    {
        if (Id == Guid.Empty || !ValidDimension(PageWidth) || !ValidDimension(PageHeight) || Items.IsDefault || Items.Length > 10000)
            throw new ArgumentException("Identité, dimensions de page ou nombre d'objets invalides.");
        var ids = new HashSet<Guid>();
        var images = new HashSet<ImageAsset>();
        long bytes = 0, pixels = 0;
        foreach (var item in Items)
        {
            if (item == null || item.Id == Guid.Empty || !ids.Add(item.Id) || !Enum.IsDefined(item.Kind) ||
                !ValidDimension(item.Width) || !ValidDimension(item.Height) || item.Text == null || item.Text.Length > 10000)
                throw new ArgumentException("Objet invalide, identité vide/dupliquée ou type non pris en charge.");
            item.Transform.Validate();
            var style = item.VisualStyle;
            if (!double.IsFinite(style.StrokeWidth) || style.StrokeWidth < 0 || style.StrokeWidth > 1000 ||
                !double.IsFinite(style.Opacity) || style.Opacity < 0 || style.Opacity > 1)
                throw new ArgumentException("Apparence d'objet invalide.");
            if (item.Kind != ItemKind.Text && item.Text.Length != 0)
                throw new ArgumentException("Contenu texte inattendu pour ce type d'objet.");
            if (item.Kind == ItemKind.Image)
            {
                var image = item.Image ?? throw new ArgumentException("Ressource image absente.");
                if (image.Bytes.IsDefaultOrEmpty || image.Bytes.Length > 16 * 1024 * 1024 || image.PixelWidth <= 0 || image.PixelHeight <= 0 ||
                    (long)image.PixelWidth * image.PixelHeight > 16_000_000)
                    throw new ArgumentException("Ressource image invalide.");
                if (images.Add(image)) { bytes += image.Bytes.Length; pixels += (long)image.PixelWidth * image.PixelHeight; }
            }
            else if (item.Image != null) throw new ArgumentException("Référence image inattendue.");
        }
        if (images.Count > 128 || bytes > 64 * 1024 * 1024 || pixels > 16_000_000)
            throw new ArgumentException("Budget des ressources du projet dépassé.");
    }
    private static bool ValidDimension(double value) => double.IsFinite(value) && value > 0 && value <= 10000;
}
