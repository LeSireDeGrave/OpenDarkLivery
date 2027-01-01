// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.ViewModels;

public sealed partial class ShapePropertiesViewModel
{
    private int _activeStop;
    private IReadOnlyList<IShapeStateSnapshot>? _gradientInteraction;
    private int _interactionActiveStop;
    public void BeginGradientInteraction()
    {
        if (_gradientInteraction != null) return;
        _interactionActiveStop = ActiveStop;
        _gradientInteraction = ShapeStateCapture.CaptureMany(FillShapes.Where(s => _canEditPaint(s) && !_isEffectivelyLocked(s)));
    }
    public void EndGradientInteraction(bool cancel = false)
    {
        if (_gradientInteraction is not { } before) return;
        _gradientInteraction = null;
        if (cancel)
        {
            foreach (var snapshot in before) snapshot.Restore();
            _activeStop = _interactionActiveStop;
            foreach (var snapshot in before) _shapeChanged?.Invoke(snapshot.Shape);
        }
        else
        {
            var after = ShapeStateCapture.CaptureMany(before.Select(s => s.Shape));
            if (!ShapeStateCapture.Equivalent(before, after)) _recordHistory?.Invoke("Dégradé", before, after);
        }
        NotifyGradientProperties();
    }
    private bool ApplyGradientSelection(Action<IShape> edit)
    {
        if (_gradientInteraction is not { } interaction) return ApplySelection(edit,"Dégradé",_canEditPaint);
        var before = ShapeStateCapture.CaptureMany(interaction.Select(s => s.Shape));
        foreach (var snapshot in interaction) edit(snapshot.Shape);
        try { _validateEdit?.Invoke(interaction.Select(s => s.Shape).ToArray()); }
        catch (InvalidOperationException error) { foreach (var state in before) state.Restore(); ErrorMessage=error.Message; NotifyGradientProperties(); return false; }
        var changed = !ShapeStateCapture.Equivalent(before, ShapeStateCapture.CaptureMany(interaction.Select(s => s.Shape)));
        if (changed) foreach (var snapshot in interaction) _shapeChanged?.Invoke(snapshot.Shape);
        NotifyGradientProperties();
        return changed;
    }
    public static IReadOnlyList<string> FillModes { get; }=new[]{"Aucun","Uni","Linéaire","Radial","Vitrail","Multiple"};
    private IShape[] FillShapes=>_selectionService.GetSelectedShapes().Where(CanFill).ToArray();
    public string FillMode
    {
        get { var kinds=FillShapes.Select(s=>s.VisualStyle.FillKind).Distinct().ToArray();if(kinds.Length==1 && kinds[0] is FillKind.LinearGradient or FillKind.RadialGradient && SharedGradient==null)return "Multiple";if(kinds.Length==1 && kinds[0]==FillKind.Solid && FillShapes.Select(s=>s.VisualStyle.FillColor).Distinct().Count()>1)return "Multiple";return kinds.Length==1?FillModes[(int)kinds[0]]:kinds.Length==0?"Aucun":"Multiple"; }
        set
        {
            var index=Array.IndexOf(FillModes.ToArray(),value);if(index is <0 or >3)return;
            var first=FillShapes.FirstOrDefault()?.VisualStyle;
            var commonStops=first?.FillGradient?.Stops ?? GradientFill.DefaultStops(first?.FillColor??VectorColor.Black);
            ApplyGradientSelection(shape=>
            {
                if(!CanFill(shape))return;var style=shape.VisualStyle;style.StainedGlass=null;style.FillEnabled=index!=0;
                if(index<2)style.FillGradient=null;
                else
                {
                    var paint=GradientFill.Create(shape,(FillKind)index);
                    style.FillGradient=paint.WithStops(commonStops);
                }
            });
        }
    }
    public GradientFill? SharedGradient
    {
        get
        {
            var shapes=FillShapes;if(shapes.Length==0)return null;
            var first=shapes[0].VisualStyle.FillGradient;if(first==null || !shapes[0].VisualStyle.FillEnabled)return null;
            // Compare normalized geometry as well as stop values. A default fill
            // applied to differently sized objects remains a common value.
            Point Normalize(IShape shape,Point point) {var b=shape.GetWorldBounds();return new((point.X-b.MinX)/Math.Max(b.Width,.001),(point.Y-b.MinY)/Math.Max(b.Height,.001));}
            bool SamePoint(IShape shape,Point a,Point b)=>Normalize(shapes[0],a).DistanceTo(Normalize(shape,b))<1e-8;
            return shapes.All(s=>s.VisualStyle.FillEnabled && s.VisualStyle.FillGradient is { } p && p.Kind==first.Kind && p.Stops.SequenceEqual(first.Stops)
                && SamePoint(s,first.Origin,p.Origin) && SamePoint(s,first.End,p.End) && SamePoint(s,first.Cross,p.Cross))?first:null;
        }
    }
    public bool HasGradient=>SharedGradient!=null;
    public bool ShowsBaseFillColor=>!HasGradient&&!FillShapes.Any(s=>s.VisualStyle.StainedGlass!=null);
    public string GradientStatus=>HasGradient?"":FillShapes.Any(s=>s.VisualStyle.FillGradient!=null)?"Multiple":"";
    public IReadOnlyList<ColorStop> GradientStops=>SharedGradient?.Stops??Array.Empty<ColorStop>();
    public int ActiveStop { get=>Math.Clamp(_activeStop,0,Math.Max(0,GradientStops.Count-1));set { _activeStop=Math.Max(0,value);NotifyGradientProperties(); } }
    private ColorStop? SelectedStop=>GradientStops.Count>0?GradientStops[ActiveStop]:null;
    public string StopColor
    {
        get=>SelectedStop?.Color.ToHex()??"Multiple";
        set { if(VectorColor.TryParse(value,out var color) && EditStop(s=>s with { Key=null, Color=color }))ColorApplied?.Invoke(color.ToHex()); }
    }
    public string StopPosition
    {
        get=>SelectedStop is { } stop?(stop.Position*100).ToString("0.###",_culture):"Multiple";
        set { if(TryStopNumber(value,out var n) && n is >=0 and <=100)EditStop(s=>s with { Position=n/100 }); }
    }
    public string StopAlpha
    {
        get=>SelectedStop is { } stop?(stop.Color.A/255d*100).ToString("0.##",_culture):"Multiple";
        set {if(TryStopNumber(value,out var n) && n is >=0 and <=100)EditStop(s=>s with { Key=null, Color=s.Color with { A=(byte)Math.Round(n/100*255) } });}
    }
    private bool TryStopNumber(string text,out double value)=>double.TryParse(text.Replace(',', '.'),NumberStyles.Float,CultureInfo.InvariantCulture,out value)&&double.IsFinite(value);
    private bool EditStop(Func<ColorStop,ColorStop> edit)
    {
        if(SharedGradient is not { } shared)return false;var index=ActiveStop;var changedStop=edit(shared.Stops[index]);
        var newStops=shared.Stops.ToArray();newStops[index]=changedStop;
        var sorted=newStops.Select((s,i)=>(s,i)).OrderBy(p=>p.s.Position).ToArray();_activeStop=Array.FindIndex(sorted,p=>p.i==index);
        return ApplyGradientSelection(s=> { if(CanFill(s) && s.VisualStyle.FillGradient is { } paint)s.VisualStyle.FillGradient=paint.WithStops(newStops); });
    }
    public void AddGradientStop(double? atPosition = null)
    {
        if(SharedGradient is not { Stops.Count:<256 } paint)return;
        var gaps=paint.Stops.Zip(paint.Stops.Skip(1),(a,b)=>(a,b)).ToArray();var gap=gaps.MaxBy(g=>g.b.Position-g.a.Position);
        var position=atPosition ?? (gap.a.Position+gap.b.Position)/2;
        if (!double.IsFinite(position)) return;
        position=Math.Clamp(position,0,1);var added=new ColorStop(position,paint.SampleAt(position));
        var indexed=paint.Stops.Append(added).Select((s,i)=>(s,i)).OrderBy(p=>p.s.Position).ToArray();
        var stops=indexed.Select(p=>p.s).ToArray();_activeStop=Array.FindIndex(indexed,p=>p.i==paint.Stops.Count);
        ApplyGradientSelection(s=> {if(CanFill(s) && s.VisualStyle.FillGradient is { } p)s.VisualStyle.FillGradient=p.WithStops(stops);});
    }
    public void RemoveGradientStop()
    {
        if(SharedGradient is not { Stops.Count:>2 } paint)return;var index=ActiveStop;
        ApplyGradientSelection(s=> {if(CanFill(s) && s.VisualStyle.FillGradient is { } p)s.VisualStyle.FillGradient=p.WithStops(paint.Stops.Where((_,i)=>i!=index));});
    }
    private void NotifyGradientProperties()
    {
        foreach(var name in new[]{nameof(FillMode),nameof(SharedGradient),nameof(HasGradient),nameof(ShowsBaseFillColor),nameof(GradientStatus),nameof(GradientStops),nameof(ActiveStop),nameof(StopColor),nameof(StopPosition),nameof(StopAlpha)})RaisePropertyChanged(name);
    }
}
