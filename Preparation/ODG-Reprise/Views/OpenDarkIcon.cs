// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Markup.Xaml.MarkupExtensions;

namespace OpenDarkLivery.Candidate.Views;

/// <summary>Shared 24-unit vector vocabulary; no font or platform glyph dependency.</summary>
public sealed class OpenDarkIcon : PathIcon
{
    protected override Type StyleKeyOverride => typeof(PathIcon);
    public static readonly StyledProperty<string> KeyProperty=AvaloniaProperty.Register<OpenDarkIcon,string>(nameof(Key),"select");
    public string Key { get=>GetValue(KeyProperty); set=>SetValue(KeyProperty,value); }
    private bool _attached;
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    { base.OnAttachedToVisualTree(e);_attached=true;Update(); }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    { _attached=false;base.OnDetachedFromVisualTree(e); }
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    { base.OnPropertyChanged(change);if(change.Property==KeyProperty) Update(); }
    private void Update()
    {
        if(_attached) Data=Geometry.Parse(OpenDarkIcons.Paths.TryGetValue(Key,out var path)?path:OpenDarkIcons.Paths["select"]);
    }
}
public static class OpenDarkIcons
{
    public static IReadOnlyDictionary<string,string> Paths { get; }=new Dictionary<string,string>
    {
        ["vehicle"]="F0 M2,18 V13 L5,11 L8,7 H16 L19,11 L22,13 V18 H19 A3,3 0 0 0 13,18 H11 A3,3 0 0 0 5,18 Z M7,12 H17 L15,9 H9 Z M6,18 A2,2 0 1 0 10,18 A2,2 0 1 0 6,18 Z M14,18 A2,2 0 1 0 18,18 A2,2 0 1 0 14,18 Z",
        ["pen-nib"]="F0 M2,2 L16,6 L18,12 L22,15 L15,22 L12,18 L6,16 Z M5,5 L7.8,14.4 L12.4,16 L16,12.4 L14.4,7.8 L6.4,5.4 L11,10 A2,2 0 1 1 10,11 Z M14,17 L15,19 L19,15 L17,14 Z",
        ["folder-open"]="F0 M1,20 V6 A3,3 0 0 1 4,3 H9 L12,6 H18 A3,3 0 0 1 21,9 H23 L20,18 A3,3 0 0 1 17,20 Z M3,6 V14 L5,9 H19 A1,1 0 0 0 18,8 H11 L8,5 H4 A1,1 0 0 0 3,6 Z M3.7,18 H17 A1,1 0 0 0 18,17.4 L20.2,11 H6.4 Z",
        ["cube"]="F0 M12,0 L23,6 V18 L12,24 L1,18 V6 Z M4,6.6 L12,2.2 L20,6.6 L12,11 Z M3,8.4 V16.8 L11,21.2 V12.8 Z M13,21.2 L21,16.8 V8.4 L13,12.8 Z",
        ["scan"]="M1,6 A5,5 0 0 1 6,1 H8 V3 H6 A3,3 0 0 0 3,6 V8 H1 Z M16,1 H18 A5,5 0 0 1 23,6 V8 H21 V6 A3,3 0 0 0 18,3 H16 Z M1,16 H3 V18 A3,3 0 0 0 6,21 H8 V23 H6 A5,5 0 0 1 1,18 Z M21,16 H23 V18 A5,5 0 0 1 18,23 H16 V21 H18 A3,3 0 0 0 21,18 Z",
        ["search"]="F0 M10,1 A9,9 0 1 1 10,19 A9,9 0 1 1 10,1 Z M10,3 A7,7 0 1 0 10,17 A7,7 0 1 0 10,3 Z M16,17 L17.5,15.5 L23,21 L21.5,22.5 Z",
        ["arrows-opposite"]="M8,1 L9.5,2.5 L5,7 H22 V9 H5 L9.5,13.5 L8,15 L1,8 Z M16,9 L23,16 L16,23 L14.5,21.5 L19,17 H2 V15 H19 L14.5,10.5 Z",
        ["landscape"]="F0 M9,1 A3.5,3.5 0 1 1 9,8 A3.5,3.5 0 1 1 9,1 Z M9,3 A1.5,1.5 0 1 0 9,6 A1.5,1.5 0 1 0 9,3 Z M2,16 L7,10 L11,14 L16,8 L22,16 V21 H2 Z M4,17 V19 H20 V17 L16,11 L11,17 L7,13 Z",
        ["speed"]="M2,18 A10,10 0 1 1 22,18 H19 A7,7 0 1 0 5,18 Z M10,17 L17,9 L13,19 Z",
        ["finish-flag"]="F0 M3,3 H5 V22 H3 Z M5,4 H21 V16 H5 Z M6,5 V8 H10 V5 Z M10,8 V12 H14 V8 Z M14,5 V8 H18 V5 Z M14,12 V15 H18 V12 Z M6,12 V15 H10 V12 Z",
        ["image"]="M2,3 H22 V21 H2 Z M4,5 V17 L9,11 L13,15 L16,11 L20,16 V5 Z M6,7 A2,2 0 1 0 10,7 A2,2 0 1 0 6,7 Z",
        ["layers"]="M2,6 L12,1 L22,6 L12,11 Z M2,10 L12,15 L22,10 V13 L12,18 L2,13 Z M2,16 L12,21 L22,16 V19 L12,24 L2,19 Z",
        ["tools"]="M14,2 L14,7 L18,9 L22,6 Q24,15 16,15 L7,23 L1,17 L10,9 Q8,2 14,2 Z M4,17 L7,20 L14,13 L11,10 Z",
        ["shapes"]="M2,2 H12 V12 H2 Z M4,4 V10 H10 V4 Z M17,10 L24,23 H10 Z M17,14 L13,21 H21 Z",
        ["swatches"]="M4,2 H12 V18 H4 Z M6,4 V8 H10 V4 Z M14,5 H21 V21 H14 Z M16,7 V11 H19 V7 Z M2,20 H12 V23 H2 Z",
        ["device"]="M2,3 H22 V21 H2 Z M4,5 V13 H20 V5 Z M5,16 H11 V19 H5 Z M16,16 H19 V19 H16 Z",
        ["settings"]="M2,5 H8 V3 H12 V9 H8 V7 H2 Z M14,5 H22 V7 H14 Z M2,16 H14 V14 H18 V20 H14 V18 H2 Z M20,16 H22 V18 H20 Z",
        ["repeat"]="M6,2 H18 L22,6 L18,10 V7 H6 Z M18,22 H6 L2,18 L6,14 V17 H18 Z M8,10 H16 V14 H8 Z",
        ["creations"]="M2,2 H10 V10 H2 Z M14,2 H22 V10 H14 Z M2,14 H10 V22 H2 Z M17,14 H19 V17 H22 V19 H19 V22 H17 V19 H14 V17 H17 Z",
        ["library"]="M2,3 H10 L12,5 L14,3 H22 V21 H14 L12,23 L10,21 H2 Z M4,5 V19 H10 L11,20 V7 L9,5 Z M13,7 V20 L14,19 H20 V5 H15 Z",
        ["agent-ai"]="M5,5 H19 V19 H5 Z M7,7 V17 H17 V7 Z M8,2 H10 V5 H8 Z M14,2 H16 V5 H14 Z M8,19 H10 V22 H8 Z M14,19 H16 V22 H14 Z M2,8 H5 V10 H2 Z M2,14 H5 V16 H2 Z M19,8 H22 V10 H19 Z M19,14 H22 V16 H19 Z M8.5,8.5 H11.5 V9 H12.5 V8.5 H15.5 V11.5 H15 V12.5 H15.5 V15.5 H12.5 V12.5 H13 V11 H11.5 V11.5 H8.5 Z",
        ["list"]="M2,3 H6 V7 H2 Z M9,4 H22 V6 H9 Z M2,10 H6 V14 H2 Z M9,11 H22 V13 H9 Z M2,17 H6 V21 H2 Z M9,18 H22 V20 H9 Z",
        ["reset"]="M12,2 A10,10 0 1 1 3,7 L1,9 V1 H9 L6,4 A8,8 0 1 0 12,4 Z",
        ["import"]="M8,2 H18 L22,6 V22 H8 V17 H10 V20 H20 V8 H16 V4 H10 V9 H8 Z M18,4 V6 H20 Z M1,12 H11 L8,9 L10,7 L17,13 L10,19 L8,17 L11,14 H1 Z",
        ["export"]="M2,2 H12 L16,6 V9 H14 V8 H10 V4 H4 V20 H14 V17 H16 V22 H2 Z M12,4 V6 H14 Z M7,12 H17 L14,9 L16,7 L23,13 L16,19 L14,17 L17,14 H7 Z",
        ["sun"]="M11,0 H13 V4 H11 Z M11,20 H13 V24 H11 Z M0,11 H4 V13 H0 Z M20,11 H24 V13 H20 Z M3,2 L6,5 L5,6 L2,3 Z M18,19 L19,18 L22,21 L21,22 Z M18,5 L21,2 L22,3 L19,6 Z M2,21 L5,18 L6,19 L3,22 Z M12,5 A7,7 0 1 1 11.99,5 Z M12,7 A5,5 0 1 0 12.01,7 Z",
        ["merge-layers"]="M1,3 L6,1 L11,3 L6,5 Z M1,7 L6,9 L11,7 L11,9 L6,11 L1,9 Z M1,12 L6,14 L11,12 L11,14 L6,16 L1,14 Z M9,18 H15 V15 L20,19 L15,23 V20 H9 Z M15,5 L19,3 L23,5 L19,7 Z M15,8 L19,10 L23,8 V10 L19,12 L15,10 Z",
        ["measure"]="M2,7 H22 V17 H2 Z M4,9 V15 H20 V9 H18 V12 H16 V9 H14 V14 H12 V9 H10 V12 H8 V9 H6 V14 H4 Z",
        ["stained-glass"]="M2,2 H22 V22 H2 Z M4,4 V10 L10,4 Z M13,4 L5,12 L13,18 L20,10 V4 Z M4,14 V20 H12 Z M15,20 H20 V13 Z",
        ["eyedropper"]="M16,2 L22,8 L19,11 L17,9 L7,19 L2,22 L3,17 L13,7 L11,5 Z M5,17 L5,19 L7,18 L16,9 L14,7 Z",
        ["gradient"]="M2,3 H22 V21 H2 Z M4,5 V19 H6 V5 Z M8,5 V19 H10 V5 Z M12,5 V19 H14 V5 Z M16,5 V19 H17 V5 Z M19,5 V19 H20 V5 Z",
        ["raster-brush"]="M9,13 L17,3 Q19,0 22,2 Q24,4 21,7 L13,16 Z M8,13 Q3,13 3,18 Q3,21 1,22 Q11,24 12,17 Z",
        ["raster-spray"]="M4,7 H12 V10 H14 V23 H2 V10 H4 Z M14,3 H17 V5 H14 Z M19,1 H22 V3 H19 Z M20,6 H23 V8 H20 Z",
        ["raster-smudge"]="M7,11 V5 Q7,2 10,2 Q12,2 12,5 V10 L15,8 Q20,8 21,13 L20,20 L16,23 H8 L3,16 Q2,13 5,13 L7,15 Z",
        ["raster-eraser"]="M3,12 L13,2 Q15,0 17,2 L23,8 Q25,10 22,13 L13,22 H8 L3,17 Q1,15 3,12 Z M6,12 L4,15 L9,20 H12 L15,17 Z",
        ["raster-selection"]="M2,2 H6 V4 H4 V7 H2 Z M9,2 H15 V4 H9 Z M18,2 H22 V7 H20 V4 H18 Z M2,10 H4 V14 H2 Z M20,10 H22 V14 H20 Z M2,17 H4 V20 H6 V22 H2 Z M9,20 H15 V22 H9 Z M18,20 H20 V17 H22 V22 H18 Z",
        ["select"]="M4,2 L19,12 L12,13 L9,21 Z",
        ["globe"]="M12,2 A10,10 0 1 1 11.99,2 Z M12,4 A8,8 0 1 0 12.01,4 Z M11,3 H13 V21 H11 Z M3,11 H21 V13 H3 Z M7,4 Q2,12 7,20 L9,20 Q4,12 9,4 Z M15,4 Q20,12 15,20 H17 Q22,12 17,4 Z",
        ["fill"]="M10,2 L22,14 L12,24 L0,12 Z M10,5 L3,12 H17 L19,14 Z",
        ["stroke"]="M3,3 H21 V21 H3 Z M6,6 V18 H18 V6 Z",
        ["palette"]="M12,2 C-2,2 -2,22 10,22 H14 V17 H19 C27,11 19,2 12,2 Z M6,7 A2,2 0 1 0 6,11 A2,2 0 1 0 6,7 M12,4 A2,2 0 1 0 12,8 A2,2 0 1 0 12,4 M18,8 A2,2 0 1 0 18,12 A2,2 0 1 0 18,8",
        ["dock-top"]="M2,2 H22 V22 H2 Z M4,9 V20 H20 V9 Z",
        ["move"]="M12,1 L17,6 H13 V11 H18 V7 L23,12 L18,17 V13 H13 V18 H17 L12,23 L7,18 H11 V13 H6 V17 L1,12 L6,7 V11 H11 V6 H7 Z",
        ["rotate"]="M12,2 A10,10 0 1 0 22,12 H20 A8,8 0 1 1 12,4 H16 L13,7 H22 V0 L18,4 Z",
        ["uv-rotate-left"]="M3,3 V10 H10 L7,7 A7,7 0 1 1 5,15 H3 A9,9 0 1 0 6,5 Z",
        ["uv-rotate-right"]="M21,3 V10 H14 L17,7 A7,7 0 1 0 19,15 H21 A9,9 0 1 1 18,5 Z",
        ["uv-rotate-half"]="M4,9 A8,8 0 0 1 17,5 L19,3 V10 H12 L15.6,6.6 A6,6 0 0 0 6,9 Z M20,15 A8,8 0 0 1 7,19 L5,21 V14 H12 L8.4,17.4 A6,6 0 0 0 18,15 Z",
        ["rectangle"]="M3,4 H21 V20 H3 Z M5,6 V18 H19 V6 Z",
        ["circle"]="M12,2 A10,10 0 1 1 11.99,2 Z M12,4 A8,8 0 1 0 12.01,4 Z",
        ["line"]="M3,19 L19,3 L21,5 L5,21 Z",
        ["polyline"]="M2,19 L8,4 L16,16 L21,3 L23,4 L16,21 L8,9 L4,20 Z",
        ["text"]="M3,3 H21 V7 H19 V5 H13 V21 H11 V5 H5 V7 H3 Z",
        ["path"]="M2,17 H6 V21 H2 Z M18,3 H22 V7 H18 Z M5,17 C5,4 19,20 19,7 L21,7 C21,23 3,7 3,17 Z",
        ["path-division-blade"]="M0.12,14.97 L14.97,0.12 L17.20,2.35 L14.97,4.58 L19.42,9.03 L21.65,6.80 L23.88,9.03 L9.03,23.88 L6.80,21.65 L9.03,19.42 L4.58,14.97 L2.35,17.20 Z M7.55,14.97 L9.03,16.45 L16.45,9.03 L14.97,7.55 Z",
        ["cut-shape"]="M2,3 H15 V5 H4 V19 H15 V21 H2 Z M11,7 H22 V17 H11 Z M13,9 V15 H20 V9 Z M7,11 H9 V13 H7 Z",
        ["scissors"]="M4,2 L12,11 L20,2 L21,3 L15,13 L18,16 A4,4 0 1 1 15,19 L12,15 L9,19 A4,4 0 1 1 6,16 L9,13 L3,3 Z M6,17 A2,2 0 1 0 6,21 A2,2 0 1 0 6,17 Z M18,17 A2,2 0 1 0 18,21 A2,2 0 1 0 18,17 Z M12,11.5 A1,1 0 1 0 12,13.5 A1,1 0 1 0 12,11.5 Z",
        ["flatten"]="M12,2 L22,6 L12,10 L2,6 Z M12,4 L7,6 L12,8 L17,6 Z M3,8 L12,11.5 L21,8 L22,9.5 L12,13.5 L2,9.5 Z M11,13 H13 V15 H15 L12,18 L9,15 H11 Z M12,18.5 L22,21 L12,23.5 L2,21 Z",
        ["star"]="M12,2 L15,8 L22,9 L17,14 L18,21 L12,18 L6,21 L7,14 L2,9 L9,8 Z",
        ["triangle"]="M12,2 L23,22 H1 Z M12,6 L5,20 H19 Z",
        ["diamond"]="M12,1 L23,12 L12,23 L1,12 Z M12,4 L4,12 L12,20 L20,12 Z",
        ["polygon"]="M7,2 H17 L23,12 L17,22 H7 L1,12 Z M8,4 L3,12 L8,20 H16 L21,12 L16,4 Z",
        ["spiral"]="M12,10 C17,7 18,17 11,17 C2,17 4,3 13,3 C24,3 25,23 10,23 L10,21 C23,21 22,5 13,5 C6,5 4,15 11,15 C16,15 15,10 12,12 Z",
        ["union"]="M2,2 H15 V9 H22 V22 H9 V15 H2 Z",
        ["difference"]="M2,2 H16 V8 H8 V16 H2 Z M11,11 H22 V22 H11 V20 H20 V13 H11 Z",
        ["intersection"]="M2,2 H16 V8 H14 V4 H4 V14 H8 V16 H2 Z M10,10 H16 V16 H10 Z M18,10 H22 V22 H10 V18 H12 V20 H20 V12 H18 Z",
        ["xor"]="M2,2 H16 V9 H22 V22 H9 V16 H2 Z M9,9 V16 H16 V9 Z",
        ["offset"]="M2,2 H22 V22 H2 Z M4,4 V20 H20 V4 Z M7,7 H17 V17 H7 Z M9,9 V15 H15 V9 Z",
        ["repair"]="M14,2 L13,8 L17,11 L22,8 C23,14 18,17 14,14 L6,22 L2,18 L10,10 C7,5 10,1 14,2 Z",
        ["mirror-horizontal"]="M2,11 H22 V13 H2 Z M4,3 H19 L4,9 Z M4,15 L19,21 H4 Z",
        ["mirror-vertical"]="M11,2 H13 V22 H11 Z M3,4 V19 L9,19 Z M15,19 L21,4 V19 Z",
        ["symmetry"]="M11,2 H13 V22 H11 Z M3,5 L9,9 V15 L3,19 Z M21,5 V19 L15,15 V9 Z",
        ["group"]="M2,2 H8 V4 H4 V8 H2 Z M16,2 H22 V8 H20 V4 H16 Z M2,16 H4 V20 H8 V22 H2 Z M20,16 H22 V22 H16 V20 H20 Z M7,7 H13 V13 H7 Z M11,11 H17 V17 H11 Z",
        ["ungroup"]="M2,2 H10 V10 H2 Z M4,4 V8 H8 V4 Z M14,14 H22 V22 H14 Z M16,16 V20 H20 V16 Z M14,3 H21 V10 H19 V5 H14 Z M3,14 H5 V19 H10 V21 H3 Z",
        ["center"]="M11,1 H13 V7 H11 Z M11,17 H13 V23 H11 Z M1,11 H7 V13 H1 Z M17,11 H23 V13 H17 Z M9,9 H15 V15 H9 Z",
        ["align-left"]="M2,2 H4 V22 H2 Z M7,5 H22 V10 H7 Z M7,14 H17 V19 H7 Z",
        ["align-top"]="M2,2 H22 V4 H2 Z M5,7 H10 V22 H5 Z M14,7 H19 V17 H14 Z",
        ["align-bottom"]="M2,20 H22 V22 H2 Z M5,2 H10 V17 H5 Z M14,7 H19 V17 H14 Z",
        ["align-middle"]="M1,11 H23 V13 H1 Z M5,3 H10 V21 H5 Z M14,6 H19 V18 H14 Z",
        ["distribute-h"]="M2,3 H4 V21 H2 Z M20,3 H22 V21 H20 Z M7,8 H10 V16 H7 Z M14,6 H17 V18 H14 Z",
        ["distribute-v"]="M3,2 H21 V4 H3 Z M3,20 H21 V22 H3 Z M8,7 H16 V10 H8 Z M6,14 H18 V17 H6 Z",
        ["spacing-h"]="M1,5 H5 V19 H1 Z M19,5 H23 V19 H19 Z M7,11 H17 V13 H7 Z M8,8 L5,12 L8,16 V13 H16 V16 L19,12 L16,8 V11 H8 Z",
        ["spacing-v"]="M5,1 H19 V5 H5 Z M5,19 H19 V23 H5 Z M11,7 H13 V17 H11 Z M8,8 L12,5 L16,8 H13 V16 H16 L12,19 L8,16 H11 V8 Z",
        ["z-raise"]="M3,13 H11 V21 H3 Z M5,15 V19 H9 V15 Z M16,3 L22,9 H18 V20 H14 V9 H10 Z",
        ["z-lower"]="M3,3 H11 V11 H3 Z M5,5 V9 H9 V5 Z M14,4 H18 V15 H22 L16,21 L10,15 H14 Z",
        ["z-front"]="M2,2 H22 V4 H2 Z M3,13 H9 V21 H3 Z M5,15 V19 H7 V15 Z M16,6 L22,12 H18 V22 H14 V12 H10 Z",
        ["z-back"]="M2,20 H22 V22 H2 Z M3,3 H9 V11 H3 Z M5,5 V9 H7 V5 Z M14,2 H18 V12 H22 L16,18 L10,12 H14 Z",
        ["align-right"]="M20,2 H22 V22 H20 Z M2,5 H17 V10 H2 Z M7,14 H17 V19 H7 Z",
        ["node-angle"]="M2,18 L10,6 L12,8 L4,20 Z M14,6 L22,18 L20,20 L12,8 Z M9,3 H15 V9 H9 Z",
        ["node-smooth"]="M1,20 C4,3 18,21 22,4 L24,5 C19,24 5,7 3,21 Z M9,9 H15 V15 H9 Z M2,11 H7 V13 H2 Z M17,11 H22 V13 H17 Z",
        ["node-symmetric"]="M1,19 C6,19 5,5 12,5 C19,5 18,19 23,19 V21 C16,21 17,7 12,7 C7,7 8,21 1,21 Z M9,3 H15 V9 H9 Z M2,5 H7 V7 H2 Z M17,5 H22 V7 H17 Z",
        ["open-path"]="M3,3 H21 V8 H19 V5 H5 V19 H19 V16 H21 V21 H3 Z M17,10 H23 V14 H17 Z",
        ["bezier"]="M2,20 C2,2 22,22 22,4 H20 C20,19 4,5 4,20 Z M1,1 H6 V6 H1 Z M18,18 H23 V23 H18 Z",
        ["align-center"]="M11,1 H13 V23 H11 Z M3,5 H21 V10 H3 Z M6,14 H18 V19 H6 Z",
        ["visible"]="M1,12 Q12,-2 23,12 Q12,26 1,12 Z M4,12 Q12,2 20,12 Q12,22 4,12 Z M12,8 A4,4 0 1 1 11.99,8 Z",
        ["hidden"]="M1,3 L3,1 L23,21 L21,23 Z M1,12 Q5,6 9,5 L11,7 Q7,7 4,12 Q10,20 17,16 L19,18 Q9,24 1,12 Z M14,5 Q20,7 23,12 L20,15 L18,13 L20,12 Q18,9 16,9 Z",
        ["partly-visible"]="F0 M1,12 Q12,-2 23,12 Q12,26 1,12 Z M4,12 Q12,2 20,12 Q12,22 4,12 Z M8,11 H16 V13 H8 Z",
        ["invert-visibility"]="F0 M12,1 A11,11 0 1 1 12,23 A11,11 0 1 1 12,1 Z M12,3 A9,9 0 0 1 12,21 Z",
        ["expand-tree"]="M4,4 L6,2 L12,8 L18,2 L20,4 L12,12 Z M4,14 L6,12 L12,18 L18,12 L20,14 L12,22 Z",
        ["collapse-tree"]="M4,10 L12,2 L20,10 L18,12 L12,6 L6,12 Z M4,20 L12,12 L20,20 L18,22 L12,16 L6,22 Z",
        ["folder-plus"]="F0 M1,4 H9 L12,7 H23 V21 H1 Z M3,6 V19 H21 V9 H11 L8,6 Z M11,11 H13 V13 H15 V15 H13 V17 H11 V15 H9 V13 H11 Z",
        ["trash"]="F0 M8,2 H16 V5 H22 V7 H20 L18,22 H6 L4,7 H2 V5 H8 Z M10,4 V5 H14 V4 Z M6,7 L8,20 H16 L18,7 Z M10,9 H11.5 V18 H10 Z M13,9 H14.5 V18 H13 Z",
        ["mask"]="F0 M2,4 H22 V20 H2 Z M4,6 V18 H20 V6 Z M12,8 A4,4 0 1 1 12,16 A4,4 0 1 1 12,8 Z",
        ["locked"]="M5,10 H7 V6 A5,5 0 0 1 17,6 V10 H19 V22 H5 Z M9,10 H15 V6 A3,3 0 0 0 9,6 Z M11,14 V18 H13 V14 Z",
        ["unlocked"]="M5,10 H7 V6 A5,5 0 0 1 17,6 H15 A3,3 0 0 0 9,6 V10 H19 V22 H5 Z M11,14 V18 H13 V14 Z",
        ["up"]="M3,14 L12,5 L21,14 L19,16 L12,9 L5,16 Z",
        ["down"]="M3,10 L5,8 L12,15 L19,8 L21,10 L12,19 Z",
        ["left"]="M14,3 L16,5 L9,12 L16,19 L14,21 L5,12 Z",
        ["right"]="M10,3 L19,12 L10,21 L8,19 L15,12 L8,5 Z",
        ["close"]="M4,2 L12,10 L20,2 L22,4 L14,12 L22,20 L20,22 L12,14 L4,22 L2,20 L10,12 L2,4 Z",
        ["close-document"]="M3,2 H14 L21,9 V22 H3 Z M5,4 V20 H19 V10 H13 V4 Z M8,11 L12,15 L16,11 L18,13 L14,17 L18,21 H14 L12,19 L10,21 H6 L10,17 L6,13 Z",
        ["warning"]="M12,1 L24,22 H0 Z M12,5 L4,20 H20 Z M11,9 H13 V15 H11 Z M11,17 H13 V19 H11 Z",
        ["refresh"]="M20,3 V10 H13 L16,7 A7,7 0 1 0 18,14 H21 A10,10 0 1 1 18,5 Z",
        ["plus"]="M10,3 H14 V10 H21 V14 H14 V21 H10 V14 H3 V10 H10 Z",
        ["minus"]="M3,10 H21 V14 H3 Z",
        ["paste"]="M8,2 H16 V5 H21 V23 H3 V5 H8 Z M10,4 V7 H14 V4 Z M5,7 V21 H19 V7 H16 V9 H8 V7 Z",
        ["copy"]="M2,2 H17 V5 H5 V17 H2 Z M7,7 H22 V22 H7 Z M9,9 V20 H20 V9 Z",
        ["link"]="M8,3 H13 A6,6 0 0 1 13,15 H10 V12 H13 A3,3 0 0 0 13,6 H8 A3,3 0 0 0 5,9 H2 A6,6 0 0 1 8,3 Z M16,9 H14 V12 H16 A3,3 0 0 1 16,18 H11 A3,3 0 0 1 8,15 H5 A6,6 0 0 0 11,21 H16 A6,6 0 0 0 16,9 Z",
        ["dock-left"]="M2,3 H22 V21 H2 Z M10,5 V19 H20 V5 Z",
        ["dock-right"]="M2,3 H22 V21 H2 Z M4,5 V19 H14 V5 Z",
        ["dock-bottom"]="M2,3 H22 V21 H2 Z M4,5 V14 H20 V5 Z",
        ["panels"]="M2,3 H22 V21 H2 Z M4,5 V19 H8 V5 Z M10,5 V19 H14 V5 Z M16,5 V19 H20 V5 Z",
        ["more"]="M4,10 H8 V14 H4 Z M10,10 H14 V14 H10 Z M16,10 H20 V14 H16 Z",
        ["save"]="M3,2 H18 L22,6 V22 H2 V2 Z M6,4 V10 H17 V4 Z M6,14 V20 H18 V14 Z M13,5 H15 V9 H13 Z",
        ["theme"]="M12,2 A10,10 0 1 1 11.99,2 Z M12,4 V20 A8,8 0 0 0 12,4 Z",
        ["active"]="M12,2 A10,10 0 1 1 11.99,2 Z",
        ["bold"]="M5,3 H13 Q22,3 18,11 Q24,21 13,21 H5 Z M8,6 V10 H13 Q18,10 15,6 Z M8,13 V18 H14 Q19,18 16,13 Z",
        ["italic"]="M9,3 H21 V5 H16 L10,19 H15 V21 H3 V19 H8 L14,5 H9 Z",
        ["underline"]="M5,3 H8 V13 Q12,19 16,13 V3 H19 V13 Q12,24 5,13 Z M3,21 H21 V23 H3 Z",
        ["overline"]="M3,1 H21 V3 H3 Z M5,6 H8 V15 Q12,21 16,15 V6 H19 V15 Q12,26 5,15 Z",
        ["strike"]="M4,11 H20 V13 H4 Z M18,5 Q10,0 6,7 L9,9 Q10,4 17,8 Z M6,18 Q16,24 18,15 L15,14 Q15,20 7,15 Z"
    };
    public static Button Button(string icon,string tip,System.Windows.Input.ICommand? command=null,object? parameter=null)
    {
        var button=new Button { Content=new OpenDarkIcon { Key=icon },Command=command,CommandParameter=parameter };
        button.Classes.Add("od-icon"); ToolTip.SetTip(button,tip);
        Avalonia.Automation.AutomationProperties.SetName(button,tip);
        return button;
    }
}
