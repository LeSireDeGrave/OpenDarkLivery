// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using OpenDarkLivery.Candidate.Services;
using System.Text.Json.Serialization;

namespace OpenDarkLivery.Candidate.Core;

internal enum GraphicKind
{
    Light, Hue, Levels, Curve, Balance, Exposure, Vibrance, Mono, Threshold, Negative, Replace, Map,
    Blur, Sharpen, Denoise, Noise, Posterize, Edges,
    Inside, Center, Outside, Shadow, InnerShadow, Glow, InnerGlow, Bevel, Color, Gradient, Pattern, Texture,
    Warp, Crop, Perspective, Distort
}

internal sealed record GraphicOperation(GraphicKind Kind, int Amount=20, int Secondary=0, int Radius=4,
    int Angle=45, int Opacity=100, string First="#223344", string Second="#FFDB84", bool Enabled=true,
    int[]? Grid=null,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] RasterBlend Blend=RasterBlend.Normal,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] int[]? Controls=null,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] bool ObjectFrame=false)
{
    internal static readonly string[] Labels=[
        "Luminosité / contraste","Teinte / saturation","Niveaux","Courbe des tons","Balance rouge / bleu",
        "Exposition","Vibrance","Noir et blanc","Seuil","Inversion","Remplacement sélectif","Dégradé tonal",
        "Flou gaussien","Netteté","Réduction du bruit","Grain","Postérisation","Détection de contours",
        "Contour intérieur","Contour centré","Contour extérieur","Ombre portée","Ombre intérieure","Lueur externe",
        "Lueur interne","Biseautage","Incrustation de couleur","Incrustation de dégradé","Motif rayé","Texture",
        "Grille de déformation","Recadrage","Perspective","Distorsion quatre coins"];
    internal string Title=>Labels[(int)Kind];
    internal bool Valid=>Enum.IsDefined(Kind)&&Amount is >=-100 and <=100 && Secondary is >=-100 and <=100
        && Radius is >=1 and <=32 && Angle is >=-180 and <=180 && Opacity is >=0 and <=100
        && VectorColor.TryParse(First,out _) && VectorColor.TryParse(Second,out _)
        && Enum.IsDefined(Blend)
        && (Controls==null || Kind switch {
            GraphicKind.Curve=>Controls.Length==36&&Controls.All(x=>x is >=0 and <=255),
            GraphicKind.Balance=>Controls.Length==9&&Controls.All(x=>x is >=-100 and <=100),
            GraphicKind.Crop=>Controls.Length==4&&Controls.All(x=>x is >=0 and <=10000)
                &&Controls[0]<Controls[2]&&Controls[1]<Controls[3],_=>false})
        && (Grid==null || Grid.Length==18 && Grid.All(v=>v is >=-128 and <=128));

    internal int[] EditControls()=>Controls?.ToArray()??Kind switch {
        GraphicKind.Curve=>Enumerable.Range(0,36).Select(i=>{
            double x=Math.Min(255,(i%9)*32);
            return (int)Math.Clamp(Math.Round(x+(i<9?Amount*.04*x*(255-x)/255:0)),0,255);
        }).ToArray(),
        GraphicKind.Balance=>[Amount,0,Secondary,Amount,0,Secondary,Amount,0,Secondary],
        GraphicKind.Crop=>[Math.Abs(Amount)*49,Math.Abs(Secondary)*49,10000-Math.Abs(Amount)*49,10000-Math.Abs(Secondary)*49],
        _=>[]};
}

internal sealed record GraphicStack(GraphicOperation[] Items,bool Adjustment=false,int Content=100)
{
    internal bool Valid=>Content is >=0 and <=100 && Items is {Length:<=32} && Items.All(o=>o!=null&&o.Valid);
}
