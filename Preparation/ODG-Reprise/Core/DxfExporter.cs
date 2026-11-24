// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ACadSharp;
using ACadSharp.IO;
using ACadSharp.Types.Units;
using CadLayer = ACadSharp.Tables.Layer;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>A detached export snapshot. Omissions require explicit authorization before any write.</summary>
public sealed class DxfExportPlan
{
    private readonly CadDocument _cad;
    public DxfExportReport Report { get; }
    internal DxfExportPlan(CadDocument cad,DxfExportReport report) { _cad=cad;Report=report; }
    public DxfExportReport Write(string path,bool acceptLimitations=false)
    {
        if(Report.RequiresConfirmation&&!acceptLimitations)
            throw new InvalidOperationException("Confirmez les limitations DXF avant l'écriture.");
        path=Path.GetFullPath(path);
        // Publish only a completed file; an encoder/IO failure must not truncate an existing export.
        var temporary=Path.Combine(Path.GetDirectoryName(path)!,"."+Guid.NewGuid().ToString("N")+".dxf.tmp");
        try
        {
            using(var writer=new DxfWriter(temporary,_cad,false)) writer.Write();
            File.Move(temporary,path,true);
        }
        finally { if(File.Exists(temporary))File.Delete(temporary); }
        return Report with { OutputPath=path };
    }
}

public sealed class DxfExporter : IExporter
{
    public const ACadVersion Version = ACadVersion.AC1021;
    private static readonly LineWeightType[] Weights = Enum.GetValues<LineWeightType>().Where(w=>(int)w>=0).ToArray();
    public string FormatName => "DXF";
    public string[] SupportedExtensions => new[]{".dxf"};
    public bool CanExport(string filePath) => string.Equals(Path.GetExtension(filePath),".dxf",StringComparison.OrdinalIgnoreCase);
    public void Export(IDocument document,string filePath) => Prepare(document).Write(filePath);

    public DxfExportPlan Prepare(IDocument document,DxfExportOptions? options=null)
    {
        ArgumentNullException.ThrowIfNull(document);options??=new();
        if(!Enum.IsDefined(options.Scope))throw new ArgumentOutOfRangeException(nameof(options));
        var scale=options.MillimetersPerUnit;
        using var hierarchy=new DocumentHierarchyReadScope();
        using var geometry=new PathGeometryCache.ReadScope();
        var selected=new HashSet<IShape>(options.Selection,ReferenceEqualityComparer.Instance);
        if(options.Scope==DxfExportScope.Selection)
        {
            if(selected.Count==0)throw new ArgumentException("La sélection est vide.");
            foreach(var shape in selected)
                if(DocumentHierarchyLocator.Find(document,shape)==null)throw new ArgumentException("Objet sélectionné étranger au document.");
        }
        if(options.Scope==DxfExportScope.Layer&&!document.Layers.Any(l=>l.Id==options.LayerId))
            throw new ArgumentException("Calque absent du document.");
        var cad=new CadDocument(Version);
        cad.Header.InsUnits=options.Unit switch { DxfExportUnit.Millimeters=>UnitsType.Millimeters,DxfExportUnit.Centimeters=>UnitsType.Centimeters,_=>UnitsType.Inches };
        var omissions=new List<DxfExportOmission>();var warnings=new HashSet<string>();var count=0;
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var layer in document.Layers)
        {
            if(options.Scope==DxfExportScope.Layer&&layer.Id!=options.LayerId)continue;
            CadLayer? target=null;
            if(options.Scope!=DxfExportScope.Selection)target=Layer();
            foreach(var shape in layer.Shapes)Visit(shape,DocumentAffine.Identity,true,options.Scope!=DxfExportScope.Selection);

            CadLayer Layer()
            {
                if(target!=null)return target;
                var name=layer.Name;
                if(string.IsNullOrWhiteSpace(name)||name.Any(c=>c<32||"<>/\\\":;?*|=,`".Contains(c)))
                    throw new NotSupportedException($"Nom de calque non représentable en DXF : {name}");
                if(!names.Add(name))throw new NotSupportedException($"Noms de calques DXF en doublon : {name}");
                if(!VectorColor.TryParse(layer.Color,out var color))throw new NotSupportedException($"Couleur de calque invalide : {name}");
                target=name=="0"?cad.Layers["0"]:new CadLayer(name);
                target.Color=new ACadSharp.Color(color.R,color.G,color.B);target.IsOn=layer.IsVisible;
                if(layer.IsLocked)target.Flags|=ACadSharp.Tables.LayerFlags.Locked;
                if(name!="0")cad.Layers.Add(target);
                if(color.A!=255)warnings.Add("L'alpha des couleurs de calque n'est pas exporté.");
                return target;
            }
            void Visit(IShape shape,DocumentAffine parent,bool visible,bool included)
            {
                included|=selected.Contains(shape)&&options.Scope==DxfExportScope.Selection;
                if (shape is DynamicArrayShape array) { Visit(array.Materialize(), parent, visible, included); return; }
                var matrix=parent*shape.DocumentTransform;visible&=shape.IsVisible;
                if(shape is IGroupShape group)
                {
                    foreach(var child in group.Children)Visit(child,matrix,visible,included);
                    return;
                }
                if(!included)return;
                IReadOnlyList<ACadSharp.Entities.Entity> entities;
                try { entities=new DxfExportGeometry(matrix,scale).Convert(shape); }
                catch(NotSupportedException ex) { omissions.Add(new(shape.Id,shape.Name,shape.Type,ex.Message));return; }
                var cadLayer=Layer();var style=shape.VisualStyle;var color=style.Stroke.IsEnabled?style.Stroke.Color:style.FillColor;
                var rgb=new ACadSharp.Color(color.R,color.G,color.B);
                if(style.FillEnabled)warnings.Add("Export des contours uniquement : remplissages, dégradés et vitraux non exportés.");
                if(shape is CompoundPathShape || shape is VectorMasterShape { Geometry: CompoundPathShape })
                    warnings.Add("Contours multiples exportés séparément : association des trous et identité d'objet composé non conservées.");
                if(shape is VectorMasterShape { IsComposed: true })
                    warnings.Add("Forme vectorielle multirégion : contours canoniques exportés, couleurs des régions non conservées.");
                if(style.Opacity!=1||color.A!=255)warnings.Add("Opacité et alpha non exportés ; les contours DXF sont opaques.");
                if(style.Shadow.Enabled)warnings.Add("Ombres non exportées.");
                if(!style.Stroke.IsEnabled)warnings.Add("Les contours sans trait ODG sont exportés avec la couleur du remplissage.");
                if(style.Stroke.DashStyle!=StrokeDashStyle.Solid||style.Stroke.StartMarker!=StrokeMarker.None||style.Stroke.EndMarker!=StrokeMarker.None)
                    warnings.Add("Tirets et marqueurs non exportés : axes continus uniquement.");
                if(Math.Abs(matrix.A*matrix.A+matrix.B*matrix.B-1)>1e-10||Math.Abs(matrix.C*matrix.C+matrix.D*matrix.D-1)>1e-10||Math.Abs(matrix.A*matrix.C+matrix.B*matrix.D)>1e-10)
                    warnings.Add("Les axes géométriques sont transformés ; les épaisseurs de trait restent nominales (sans scale/shear).");
                var weight=(int)Math.Round(style.Stroke.Width*100);
                var nearest=Weights.MinBy(w=>Math.Abs((int)w-weight));
                if(Math.Abs((int)nearest/100d-style.Stroke.Width)>1e-9)warnings.Add("Certaines épaisseurs sont arrondies aux épaisseurs DXF disponibles.");
                foreach(var entity in entities)
                {
                    entity.Layer=cadLayer;entity.Color=rgb.Equals(cadLayer.Color)?ACadSharp.Color.ByLayer:rgb;
                    entity.IsInvisible=!visible;entity.LineWeight=nearest;cad.Entities.Add(entity);
                }
                count++;
            }
        }
        return new(cad,new(count,cad.Entities.Count,omissions.AsReadOnly(),Array.AsReadOnly(warnings.OrderBy(s=>s).ToArray()),options.Unit,Version.ToString(),null));
    }
}
