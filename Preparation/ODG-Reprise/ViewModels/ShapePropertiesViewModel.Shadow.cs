// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.ViewModels;

public sealed partial class ShapePropertiesViewModel
{
    private static bool SupportsShadow(IShape shape) => shape is not IGroupShape and not LinkedCloneShape && shape.VisualStyle.StainedGlass == null;
    public bool ShowsShadow => _selectionService.GetSelectedShapes().Any(SupportsShadow);
    public bool? ShadowEnabled
    {
        get => CommonValue<bool>(s => SupportsShadow(s) ? s.VisualStyle.Shadow.Enabled : null);
        set { if (value.HasValue) EditShadow(s => s with { Enabled = value.Value }, nameof(ShadowEnabled)); }
    }
    public bool ShowsShadowDetails => ShowsShadow && ShadowEnabled == true;
    public string ShadowColor
    {
        get => CommonText(s => SupportsShadow(s) ? s.VisualStyle.Shadow.Color.ToHex() : null);
        set
        {
            if (value == "Multiple") return;
            if (VectorColor.TryParse(value, out var color)) EditShadow(s => s with { Color = color }, nameof(ShadowColor));
            else { ErrorMessage = "Couleur invalide (#RRGGBB)."; RaisePropertyChanged(nameof(ShadowColor)); }
        }
    }
    public string ShadowOpacity { get => ShadowNumber(s => s.Opacity); set => EditShadowNumber(value, (s,n) => s with { Opacity = n }, nameof(ShadowOpacity)); }
    public string ShadowOffsetX { get => ShadowNumber(s => s.OffsetX); set => EditShadowNumber(value, (s,n) => s with { OffsetX = n }, nameof(ShadowOffsetX)); }
    public string ShadowOffsetY { get => ShadowNumber(s => s.OffsetY); set => EditShadowNumber(value, (s,n) => s with { OffsetY = n }, nameof(ShadowOffsetY)); }
    public string ShadowBlur { get => ShadowNumber(s => s.Blur); set => EditShadowNumber(value, (s,n) => s with { Blur = n }, nameof(ShadowBlur)); }
    private string ShadowNumber(Func<ShadowStyle,double> read) => CommonText(s => SupportsShadow(s) ? read(s.VisualStyle.Shadow).ToString("0.##########", _culture) : null);
    private void EditShadow(Func<ShadowStyle,ShadowStyle> edit, string property) =>
        ApplySelection(s => s.VisualStyle.Shadow = edit(s.VisualStyle.Shadow), property, SupportsShadow);
    private void EditShadowNumber(string text, Func<ShadowStyle,double,ShadowStyle> edit, string property)
    {
        if (text == "Multiple") return;
        if (TryParseNumber(text, out var value)) EditShadow(s => edit(s,value), property);
        else { ErrorMessage = "Valeur numérique invalide."; RaisePropertyChanged(property); }
    }
    private void NotifyShadowProperties()
    {
        foreach (var property in new[] { nameof(ShowsShadow), nameof(ShadowEnabled), nameof(ShowsShadowDetails), nameof(ShadowColor),
            nameof(ShadowOpacity), nameof(ShadowOffsetX), nameof(ShadowOffsetY), nameof(ShadowBlur) }) RaisePropertyChanged(property);
    }
}
