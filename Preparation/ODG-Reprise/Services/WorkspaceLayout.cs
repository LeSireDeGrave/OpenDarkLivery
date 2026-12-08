// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace OpenDarkLivery.Candidate.Services;

public enum DockSide { Left, Right, Bottom }
public enum WorkspaceBreakpoint { Compact, Medium, Large }
public sealed record DockPanelState(string Id, DockSide Dock, int Order, bool Visible);
public enum ToolbarDock { Top, Left, Right, Bottom }
public sealed record PaletteScreen(int X, int Y, int Width, int Height, double Scaling);
public sealed record OperationPalettePlacement(int X, int Y, double Width, double Height, PaletteScreen? Screen = null);
public sealed record ToolbarState(string Id, ToolbarDock Dock, int Order, bool Visible, bool InsidePanels = false)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsVertical => Dock is ToolbarDock.Left or ToolbarDock.Right;
}
public sealed class WorkspaceLayout
{
    public int Version { get; set; } = 1;
    public bool ShowImageImportDialog { get; set; } = true;
    public bool WorkPanelFloating { get; set; }
    public Dictionary<string, OperationPalettePlacement> OperationPalettes { get; set; } = new();
    public Dictionary<string,bool> VectorizationSections { get; set; } = new();
    public List<DockPanelState> Panels { get; set; } = new();
    public Dictionary<DockSide,string> Active { get; set; } = new();
    public List<ToolbarState> Toolbars { get; set; } = new() { new("main",ToolbarDock.Top,0,true),new("context",ToolbarDock.Top,1,true) };
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ToolbarState? StudioContext { get; set; }
    public double LeftWidth { get; set; } = 280;
    public double RightWidth { get; set; } = 300;
    public double BottomHeight { get; set; } = 220;
    public bool StainedGlassSuggestionsExpanded { get; set; } = true;
    public bool WorkshopViewsSideBySide { get; set; }
    public bool WorkshopSplitManual { get; set; }
    public bool WorkshopViewsReversed { get; set; }
    public bool ShowroomQualityAutomatic { get; set; } = true;
    public double ShowroomRenderPercent { get; set; } = 100;
    public bool ShowroomNativeTextures { get; set; }
    public bool ShowroomForceSoftware { get; set; }
    public Navigation3dPreferences Navigation3d { get; set; } = Navigation3dPreferences.Default;
    public double WorkshopSideBySideShare { get; set; } = .52;
    public double WorkshopStackedShare { get; set; } = .56;
    public bool StudioLayersVisible { get; set; } = true;
    public bool StudioPropertiesVisible { get; set; } = true;
    public bool StudioInspectorsStacked { get; set; }
    public double StudioLayersWidth { get; set; } = 242;
    public double StudioPropertiesWidth { get; set; } = 298;
    public double StudioInspectorStackShare { get; set; } = .54;
    public double? StudioInspectorStackWidth { get; set; }
    // Reference proportions use logical units, never physical screen pixels.
    // Session moves and splitter sizes remain ordinary, mutable layout state.
    public static WorkspaceLayout Startup(double availableWidth)
    {
        var layout = Default();
        // Match the reference: tools directly beside the canvas, inside the side panels.
        layout.Toolbars = new() { new("main", ToolbarDock.Left, 0, true, true), new("context", ToolbarDock.Right, 1, true, true) };
        var width = double.IsFinite(availableWidth) && availableWidth > 0 ? availableWidth : 1920;
        layout.LeftWidth = Math.Clamp(width * .084, 180, 420);
        layout.RightWidth = Math.Clamp(width * .137, 220, 460);
        return layout;
    }
    public static WorkspaceLayout Default() => new()
    {
        Panels = new()
        {
            new("objects",DockSide.Left,0,true), new("shapes",DockSide.Left,1,false),
            new("vitrail",DockSide.Left,3,false),
            new("creations",DockSide.Left,4,true),
            new("array",DockSide.Left,5,false),
            new("properties",DockSide.Right,0,true), new("colors",DockSide.Right,2,false),
            new("image",DockSide.Left,6,true),
            new("library",DockSide.Left,7,true), new("agent",DockSide.Right,3,false),
            new("work",DockSide.Right,4,false), new("workshop-tools",DockSide.Left,0,false),
            new("workshop-resources",DockSide.Right,5,false)
        },
        Active = new() { [DockSide.Left]="objects", [DockSide.Right]="properties" }
    };
    public WorkspaceLayout Normalize()
    {
        var result = Default();
        if (Version != 1) return result;
        result.ShowImageImportDialog=ShowImageImportDialog;
        result.WorkPanelFloating=WorkPanelFloating;
        foreach (var id in new[] { "SymmetryBar", "ContourToolBar", "BooleanPreviewBar", "ImagePalette", "VectorizePalette", "ImageProperties", "ImageProperties014B", "AgentPalette", "WorkPanel" })
            if (OperationPalettes?.TryGetValue(id, out var placement) == true && placement is not null &&
                double.IsFinite(placement.Width) && double.IsFinite(placement.Height))
                result.OperationPalettes[id] = placement with { Width = Math.Clamp(placement.Width, id=="WorkPanel"?240:320, 1600), Height = Math.Clamp(placement.Height, 160, 1200),
                    Screen = placement.Screen is { Width: > 0, Height: > 0, Scaling: > 0 } s && double.IsFinite(s.Scaling) ? s : null };
        foreach(var id in new[]{"Mode","Preparation","Geometry"})
            if(VectorizationSections?.TryGetValue(id,out var expanded)==true)result.VectorizationSections[id]=expanded;
        result.StainedGlassSuggestionsExpanded=StainedGlassSuggestionsExpanded;
        result.WorkshopViewsSideBySide = WorkshopViewsSideBySide;
        result.WorkshopSplitManual = WorkshopSplitManual;
        result.WorkshopViewsReversed = WorkshopViewsReversed;
        result.ShowroomQualityAutomatic = ShowroomQualityAutomatic;
        result.ShowroomRenderPercent = double.IsFinite(ShowroomRenderPercent) && ShowroomRenderPercent >= 1
            ? ShowroomRenderPercent : 100;
        result.ShowroomNativeTextures = ShowroomNativeTextures;
        result.ShowroomForceSoftware = ShowroomForceSoftware;
        result.Navigation3d = Navigation3d?.Normalize() ?? Navigation3dPreferences.Default;
        result.WorkshopSideBySideShare = Clamp(WorkshopSideBySideShare, .08, .92, .52);
        result.WorkshopStackedShare = Clamp(WorkshopStackedShare, .08, .92, .56);
        result.StudioLayersVisible = StudioLayersVisible;
        result.StudioPropertiesVisible = StudioPropertiesVisible;
        result.StudioInspectorsStacked = StudioInspectorsStacked;
        result.StudioLayersWidth = Clamp(StudioLayersWidth, 155, 1100, 242);
        result.StudioPropertiesWidth = Clamp(StudioPropertiesWidth, 190, 1100, 298);
        result.StudioInspectorStackShare = Clamp(StudioInspectorStackShare, .18, .82, .54);
        result.StudioInspectorStackWidth = StudioInspectorStackWidth is { } stackWidth
            ? Clamp(stackWidth, 190, 1100, 298) : null;
        if (StudioContext is { Id: "context" } context && Enum.IsDefined(context.Dock))
            result.StudioContext = context with { Order = 0 };
        result.LeftWidth = Clamp(LeftWidth,180,420,280); result.RightWidth=Clamp(RightWidth,220,460,300);
        result.BottomHeight=Clamp(BottomHeight,120,360,220);
        foreach(var toolbar in result.Toolbars.ToArray())
        {
            var saved=Toolbars?.FirstOrDefault(t=>t!=null && t.Id==toolbar.Id && Enum.IsDefined(t.Dock));
            if(saved!=null)result.Toolbars[result.Toolbars.IndexOf(toolbar)]=saved with { Order=Math.Clamp(saved.Order,0,100) };
        }
        foreach (var panel in result.Panels.ToArray())
        {
            var saved=Panels?.FirstOrDefault(p=>p!=null && p.Id==panel.Id && Enum.IsDefined(p.Dock));
            if(saved!=null) result.Panels[result.Panels.IndexOf(panel)]=panel.Id=="image"&&saved.Dock!=DockSide.Left
                ?saved with{Dock=DockSide.Left,Order=panel.Order}
                :panel.Id=="work" ? saved with { Dock=saved.Dock==DockSide.Bottom?DockSide.Right:saved.Dock, Order=Math.Clamp(saved.Order,0,100) }
                :saved with { Order=Math.Clamp(saved.Order,0,100) };
        }
        foreach(var side in Enum.GetValues<DockSide>())
            if(Active?.TryGetValue(side,out var id)==true && result.Panels.Any(p=>p.Id==id && p.Dock==side)) result.Active[side]=id;
        return result;
    }
    private static double Clamp(double value,double min,double max,double fallback)=>double.IsFinite(value)?Math.Clamp(value,min,max):fallback;
    public void Move(string id,DockSide side,int index=int.MaxValue)
    {
        if(!Enum.IsDefined(side)) throw new ArgumentOutOfRangeException(nameof(side));
        var panel=Panels.Single(p=>p.Id==id);
        var ordered=Panels.Where(p=>p.Dock==side && p.Id!=id).OrderBy(p=>p.Order).ToList();
        ordered.Insert(Math.Clamp(index,0,ordered.Count),panel with { Dock=side,Visible=true });
        foreach(var (item,order) in ordered.Select((p,i)=>(p,i))) Panels[Panels.FindIndex(p=>p.Id==item.Id)]=item with { Order=order };
        Active[side]=id;
    }
    public void Show(string id,bool visible)
    {
        var index=Panels.FindIndex(p=>p.Id==id); if(index<0) throw new ArgumentException(nameof(id));
        Panels[index]=Panels[index] with { Visible=visible };
        if(visible) Active[Panels[index].Dock]=id;
    }
}
public readonly record struct WorkspaceAllocation(WorkspaceBreakpoint Breakpoint,double Left,double Right,double Bottom,double CanvasWidth,double CanvasHeight)
{
    public static WorkspaceAllocation Calculate(double width,double height,WorkspaceLayout layout,DockSide? compactSide=null)
    {
        width=Math.Max(0,double.IsFinite(width)?width:0); height=Math.Max(0,double.IsFinite(height)?height:0);
        var breakpoint=width<900?WorkspaceBreakpoint.Compact:width<1400?WorkspaceBreakpoint.Medium:WorkspaceBreakpoint.Large;
        bool Visible(DockSide side)=>layout.Panels.Any(p=>p.Dock==side && p.Visible) && (breakpoint!=WorkspaceBreakpoint.Compact || compactSide==side);
        var budget=width*.38;
        var left=Visible(DockSide.Left)?Math.Min(layout.LeftWidth,breakpoint==WorkspaceBreakpoint.Compact?budget:width*.25):0;
        var right=Visible(DockSide.Right)?Math.Min(layout.RightWidth,breakpoint==WorkspaceBreakpoint.Compact?budget:width*.28):0;
        if(left>0 && right>0 && budget<400) { if(compactSide==DockSide.Left)right=0;else left=0; }
        if(left+right>budget){var scale=budget/(left+right);left*=scale;right*=scale;}
        var bottom=Visible(DockSide.Bottom)?Math.Min(layout.BottomHeight,height*.32):0;
        return new(breakpoint,left,right,bottom,Math.Max(0,width-left-right),Math.Max(0,height-bottom));
    }
}
public sealed class WorkspaceLayoutStore(string path)
{
    public WorkspaceLayout Load()
    {
        try { return (JsonSerializer.Deserialize<WorkspaceLayout>(File.ReadAllText(path))??WorkspaceLayout.Default()).Normalize(); }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException) { return WorkspaceLayout.Default(); }
    }
    public bool Save(WorkspaceLayout layout)
    {
        var temporary=path+".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            File.WriteAllText(temporary,JsonSerializer.Serialize(layout.Normalize(),new JsonSerializerOptions { WriteIndented=true }));
            File.Move(temporary,path,true); return true;
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException) { return false; }
    }
}
