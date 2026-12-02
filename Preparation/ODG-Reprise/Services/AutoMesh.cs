// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal enum AutoMeshStyle { GT, Prototype, Monoplace, Rallye, Tourisme }
internal enum AutoMeshFidelity { Parametric, ReferenceRefined, VerifiedUv, MultiView }
internal sealed record AutoMeshProfile(int Version, AutoMeshStyle Style, float Length, float FrontWidth, float RearWidth,
    float Wheelbase, float RoofHeight, float TireRadius, int Samples, AutoMeshFidelity Fidelity = AutoMeshFidelity.Parametric,
    float FrontRoof = .22f, float RearRoof = -.61f);
internal sealed record AutoMeshPart(string Name, int Material, Vector3[] Points, Vector3[] Normals, Vector2[]? Uvs, uint[] Indices);
internal sealed record AutoMeshBuild(byte[] Glb, AutoMeshProfile Profile, AutoMeshIslandReport[] Islands, int Triangles, string GuideHash,
    string MaskHash, int ProfileSelections, AutoMeshMultiViewReport? MultiView = null, byte[]? Envelope = null);

internal static class AutoMesh
{
    internal const string PorscheGuideHash = "209EE4F63BBCD3E585DE43FDB36A971753517ADF920E37DF83D36205120489FE";
    internal const string PsdMask = "Mask(Disable for export)";
    internal static AutoMeshProfile Porsche { get; } = new(1, AutoMeshStyle.GT, 4.593f, 2.042f, 2.050f, 2.513f, 1.22f, .348f, 52);

    internal static bool Supports(LiveryProject project) => WorkshopCatalog.Resolve(project.Game, project.VehicleClass, project.Vehicle).IsPorscheRsr
        && project.Width == 4096 && project.Height == 4096 && string.Equals(project.GuideHash, PorscheGuideHash, StringComparison.OrdinalIgnoreCase);

    internal static ImagePixels ReadMask(Document document, LiveryProject project)
    {
        var layer = document.Layers.SingleOrDefault(layer => project.IsTechnical(layer.Id)
            && layer.Name == PsdMask) ?? throw new InvalidDataException("Le calque technique « Mask(Disable for export) » du PSD Porsche est requis.");
        if (layer.Shapes.Count != 1 || layer.Shapes[0] is not ImageShape { AvailablePixels: { } image }
            || LiveryTextures.TechnicalImage(document, layer.Id, image.ContentKey) is not { } mask)
            throw new InvalidDataException("Le masque technique Porsche n’est plus aligné sur l’atlas.");
        return mask;
    }

    internal static AutoMeshBuild Generate(ImagePixels guide, ImagePixels mask, AutoMeshProfile settings, WorkshopUvProfile? selections,
        AutoMeshMultiViewInput? multiView = null, string? referencesFolder = null)
    {
        if (guide.ContentKey != PorscheGuideHash || (guide.Width, guide.Height) != (mask.Width, mask.Height))
            throw new InvalidDataException("Le profil AutoMesh Porsche attend le filaire et le masque du PSD GTE 4096 × 4096.");
        if (settings.Version != 1 || settings.Style != AutoMeshStyle.GT || !Enum.IsDefined(settings.Fidelity)
            || settings.Fidelity == AutoMeshFidelity.VerifiedUv || !Positive(settings.Length) || !Positive(settings.FrontWidth)
            || !Positive(settings.RearWidth) || !Positive(settings.Wheelbase) || !Positive(settings.RoofHeight) || !Positive(settings.TireRadius)
            || settings.Wheelbase >= settings.Length || 2 * settings.TireRadius >= settings.RoofHeight || settings.Samples < 4
            || !float.IsFinite(settings.FrontRoof) || !float.IsFinite(settings.RearRoof)
            || settings.FrontRoof <= settings.RearRoof || settings.FrontRoof >= .64f || settings.RearRoof <= -.99f)
            throw new InvalidDataException("Profil AutoMesh incohérent pour la Porsche GT.");
        var n = settings.Samples;
        RasterMemoryBudget.Ensure(checked((n + 1L) * (n + 1L) * 70 * 80));
        var atlas = new AutoMeshAtlas(mask, guide, selections);
        var parts = new List<AutoMeshPart>();
        var nose = settings.Length / 2;
        var axle = settings.Wheelbase / 2;
        var wheel = settings.TireRadius;
        var bodyHeight = settings.RoofHeight / 1.22f;
        const int paint = 0, carbon = 1, glass = 2, rubber = 3, alloy = 4, brake = 5, lamp = 6, rearLamp = 7;
        const float pi = MathF.PI;
        const float frontBlend = .76f;

        Panel("Capot", paint, 1, Up, (s,t) => Top(Lerp(BumperEdge(2*t-1, 1), frontBlend, s), 2*t-1),
            new(.152f, .414f, .440f, .752f));
        Panel("Baie et pavillon", paint, 1, Up, Roof, new(.575f, .730f, .492f, .688f));
        Panel("Pont arrière", paint, 1, Up, (s,t) => Top(Lerp(-.99f, BumperEdge(2*t-1,-1), s), 2*t-1),
            new(.775f, .981f, .489f, .690f));
        Panel("Traverse sous pare-brise", paint, 1, Up, (s,t) =>
        {
            var z = Lerp(frontBlend, .50f, s);
            return Top(z, 2*t-1);
        }, new(.405f, .548f, .466f, .710f));
        Panel("Face avant", paint, 1, Front, (s,t) => Bumper(s, t, 1), new(.020f, .589f, .012f, .148f, Flip:true));
        Panel("Face arrière", paint, 1, -Front, (s,t) => Bumper(1-s, t, -1), new(.470f, .994f, .008f, .107f, AlongY: true));
        Panel("Aileron", paint, 1, Up, (s,t) =>
        {
            var x = (2*s-1) * settings.RearWidth * .467f;
            return new(x, (1.08f + .026f*x*x + .030f*MathF.Sin(t*pi))*bodyHeight, Lerp(-2.01f,-2.36f,t));
        }, new(.632f, .983f, .006f, .064f));
        Panel("Sous-face aileron", carbon, 2, -Up, (s,t) => new((2*s-1)*settings.RearWidth*.467f,
            (1.06f + .026f*MathF.Pow(2*s-1,2) + .022f*MathF.Sin(t*pi))*bodyHeight,Lerp(-2.01f,-2.36f,t)));

        Panel("Pare-brise", glass, 1, new(0, .6f, .8f), (s,t) => Glass(s,t,true));
        Panel("Lunette arrière", glass, 1, new(0,.6f,-.8f), (s,t) => Glass(s,t,false));
        foreach (var side in new[] { -1, 1 })
        {
            var suffix = side < 0 ? " gauche" : " droite";
            var normal = new Vector3(side, 0, 0);
            Panel("Aile avant"+suffix, paint, 1, normal, (s,t) => Side(Lerp(BumperEdge(1,1), .70f, s),t,side),
                side < 0 ? new(.180f,.429f,.302f,.465f) : new(.180f,.429f,.720f,.894f,Flip:true));
            Panel("Porte et aile arrière"+suffix, paint, 1, normal, (s,t) => Side(Lerp(.70f,BumperEdge(1,-1),s),t,side),
                side < 0 ? new(.987f,.434f,.246f,.477f) : new(.987f,.434f,.706f,.932f,Flip:true));
            Panel("Épaulement"+suffix, paint, 1, Up, (s,t) =>
            {
                var z = Lerp(.50f, -.99f, s);
                var x = side*Lerp(CabinSill(z), 1,t);
                var p = Top(z,x);
                return p with { Y = p.Y + .012f*MathF.Sin(t*pi) };
            }, side < 0 ? new(.545f,.950f,.203f,.279f) : new(.545f,.950f,.933f,.995f,Flip:true));
            Panel("Vitre latérale"+suffix, glass, 1, normal, (s,t) => SideGlass(s,t,side));
            Panel("Montant de vitre"+suffix, carbon, 2, normal, (s,t) =>
                SideGlass(Lerp(.460f,.475f,s),t,side)+normal*.003f);
            Box("Bas de caisse"+suffix, carbon, new(side*.896f,.233f,0), new(.12f,.09f,2.13f));
            Box("Dérive d’aileron"+suffix, carbon, new(side*.965f,1.086f*bodyHeight,-2.18f), new(.024f,.145f,.39f));
            Panel("Support d’aileron"+suffix, carbon, 3, normal, (s,t) =>
            {
                var x = side * (.43f + .018f*MathF.Sin(pi*t));
                var z = Lerp(-1.83f,-2.13f,t) + Lerp(-.054f,.054f,s);
                return new(x,Lerp(.69f,1.125f,t)*bodyHeight,z);
            });
            Panel("Contour d’optique"+suffix, carbon, 2, Up, (s,t) => Lens(s,t,side,1,.005f));
            Panel("Optique avant"+suffix, lamp, 2, Up, (s,t) => Lens(s,t,side,.88f,.014f));
            Panel("Feu arrière"+suffix, rearLamp, 2, -Front, (s,t) =>
                Bumper(Lerp(side<0?.05f:.73f,side<0?.27f:.95f,s),Lerp(.77f,.84f,t),-1)-Front*.005f);
            Panel("Écope avant"+suffix, carbon, 2, Front, (s,t) => Intake(s,t,side*.69f,.175f,.184f));
            Box("Écope latérale"+suffix, carbon, new(side*.974f,.455f,-.85f), new(.027f,.18f,.31f));
            Ellipsoid("Rétroviseur"+suffix, carbon, new(side*.787f,.839f*bodyHeight,.54f), new(.102f,.039f,.072f));
            Ellipsoid("Pied de rétroviseur"+suffix, carbon, new(side*.710f,.790f*bodyHeight,.54f), new(.081f,.018f,.020f));
            foreach (var z in new[] { axle, -axle }) Wheel(side, z);
        }
        Panel("Lame avant", carbon, 2, Up, (s,t) => new((2*s-1)*.92f, .169f,
            Lerp(BumperEdge(2*s-1,1)+.09f,BumperEdge(2*s-1,1)-.24f,t)));
        Panel("Tranche de la lame", carbon, 2, Front, (s,t) => new((2*s-1)*.92f,Lerp(.14f,.169f,t),
            BumperEdge(2*s-1,1)+.09f));
        Box("Diffuseur", carbon, new(0,.187f,-nose+.20f), new(1.78f,.11f,.57f));
        Panel("Prise d’air centrale", carbon, 1, Front, (s,t) => Intake(s,t,0,.327f,.208f));
        for (var i = 0; i < 4; i++)
        {
            var tab = .22f + .067f*i;
            Panel("Ailette de prise d’air", brake, 6, Front, (s,t) =>
                Bumper(Lerp(.345f,.655f,s),tab + t*.014f,1)+Front*.009f);
        }
        for (var i = -3; i <= 3; i++) Box("Ailette de diffuseur", carbon, new(i*.19f,.160f,-nose+.11f), new(.018f,.15f,.45f));
        Box("Plancher", carbon, new(0,.194f,0), new(1.62f,.035f,settings.Length-.28f));
        var reconstruction = multiView == null ? null : AutoMeshMultiView.Refine(parts, multiView, referencesFolder ?? "",
            guide.ContentKey, settings.Length / settings.Samples);
        IReadOnlyList<AutoMeshPart> output = reconstruction?.Parts ?? (IReadOnlyList<AutoMeshPart>)parts;
        var effective = settings with { Fidelity = reconstruction != null ? AutoMeshFidelity.MultiView
            : settings.Fidelity == AutoMeshFidelity.MultiView ? AutoMeshFidelity.Parametric : settings.Fidelity };
        return new(StudioModel.WriteAutoMesh(output), effective, atlas.Report.ToArray(), output.Sum(part => part.Indices.Length / 3),
            guide.ContentKey, mask.ContentKey, atlas.UsedSelections, reconstruction?.Report,
            reconstruction?.Envelope is { } envelope ? StudioModel.WriteAutoMesh([envelope]) : null);

        float HalfWidth(float z)
        {
            var front = (z+nose)/(2*nose);
            var width = Lerp(settings.RearWidth,settings.FrontWidth,front)*.5f;
            var arch = Math.Max(MathF.Exp(-MathF.Pow((z-axle)/.65f,2)),MathF.Exp(-MathF.Pow((z+axle)/.72f,2)));
            return width*(.883f+.117f*arch) * (1-.08f*MathF.Pow(Math.Abs(z)/nose,9));
        }
        float Shoulder(float z) => (.69f + .155f*MathF.Exp(-MathF.Pow((z+axle)/.64f,2))
            + .105f*MathF.Exp(-MathF.Pow((z-axle)/.61f,2)) - .105f*MathF.Pow(Math.Max(0,z)/nose,9))*bodyHeight;
        float CabinSill(float z) => Math.Clamp((.62f + .035f*MathF.Cos(z*2))/HalfWidth(z),.45f,.85f);
        Vector3 Top(float z, float x)
        {
            var shoulder = Shoulder(z);
            var scoop = z >= frontBlend ? .119f * MathF.Sin(pi * Math.Clamp((z-frontBlend)/(nose-frontBlend),0,1))
                : z < -.99f ? .043f : .042f;
            var headlightCrown = .075f*MathF.Exp(-MathF.Pow((Math.Abs(x)-.73f)/.22f,2)-MathF.Pow((z-1.84f)/.43f,2));
            return new(x*HalfWidth(z), shoulder-scoop*(1-MathF.Pow(Math.Abs(x),1.85f))+headlightCrown, z);
        }
        Vector3 Side(float z, float t, int side)
        {
            var dz = Math.Min(Math.Abs(z-axle),Math.Abs(z+axle));
            var opening = wheel*1.10f;
            var lowerArc = wheel + MathF.Sqrt(Math.Max(0,opening*opening-dz*dz));
            var bottom = Lerp(lowerArc,.212f,Math.Clamp((dz-opening+.035f)/.075f,0,1));
            var top = Shoulder(z);
            bottom = Math.Min(top-.025f, bottom);
            var width = HalfWidth(z);
            return new(side*width*(.943f+.057f*MathF.Sin(t*pi/2)),Lerp(bottom,Top(z,side).Y,t),z);
        }
        float BumperEdge(float axis,int direction) => direction*(nose-(direction>0?.31f:.205f)*MathF.Pow(Math.Abs(axis),2.65f));
        Vector3 Bumper(float s, float t, int front)
        {
            var x = 2*s-1;
            var edge = BumperEdge(x,front);
            var crown = MathF.Sin(pi*t);
            return new(x*HalfWidth(edge)*Lerp(.943f,1,t),Lerp(.205f,Top(edge,x).Y,t),
                edge+front*(.035f*crown-.018f*(1-t)));
        }
        Vector3 Roof(float s,float t)
        {
            var x=2*t-1;
            return new(x*Lerp(.575f,.528f,s), (1.22f-.062f*x*x-.020f*MathF.Pow(2*s-1,2))*bodyHeight,
                Lerp(settings.FrontRoof,settings.RearRoof,s));
        }
        Vector3 Glass(float s, float t, bool front)
        {
            var baseZ = front ? frontBlend : -.99f;
            var baseX = (2*s-1)*.675f;
            var p = Top(baseZ, baseX/HalfWidth(baseZ));
            var roof = Roof(front?0:1,s);
            var landing = Vector3.Lerp(p,roof,t);
            return landing with { Z = landing.Z + (front?1:-1)*.033f*MathF.Sin(pi*t)*(1-MathF.Pow(2*s-1,2)) };
        }
        Vector3 SideGlass(float s,float t,int side)
        {
            var z=Lerp(frontBlend,-.99f,s);
            var sideT=side<0?0:1;
            var upper = z>settings.FrontRoof ? Glass(sideT,(frontBlend-z)/(frontBlend-settings.FrontRoof),true)
                : z<settings.RearRoof ? Glass(sideT,(z+.99f)/(settings.RearRoof+.99f),false)
                : Roof((settings.FrontRoof-z)/(settings.FrontRoof-settings.RearRoof),sideT);
            var lower = Top(z,side*.675f/HalfWidth(z));
            var p=Vector3.Lerp(lower,upper,t);
            return p with { X = p.X+side*.014f*MathF.Sin(pi*t) };
        }
        Vector3 Intake(float s,float t,float center,float halfWidth,float height)
        {
            var angle=s*2*pi;
            var x=center+halfWidth*t*MathF.CopySign(MathF.Pow(Math.Abs(MathF.Cos(angle)),.48f),MathF.Cos(angle));
            var y=.33f+height*t*MathF.CopySign(MathF.Pow(Math.Abs(MathF.Sin(angle)),.60f),MathF.Sin(angle));
            return Bumper((x+1)*.5f,y,1)+Front*.005f;
        }
        Vector3 Lens(float s,float t,int side,float scale,float offset)
        {
            var angle=2*pi*s;
            var x=side*(.705f+.140f*scale*t*MathF.Cos(angle));
            var z=1.84f+.232f*scale*t*MathF.Sin(angle);
            var p=Top(z,x/HalfWidth(z));
            return p with {Y=p.Y+offset+.019f*(1-t*t)};
        }

        void Wheel(int side, float z)
        {
            var rim = wheel*.76f;
            var wide = z < 0 ? .345f : .315f;
            var x = side*(HalfWidth(z)-wide*.5f-.031f);
            Vector3 Revolve(float angle, float radius, float offset) =>
                new(x + side*offset, wheel + radius*MathF.Sin(angle), z + radius*MathF.Cos(angle));
            AddPanel("Bande de roulement", rubber, 1, p => new(0,p.Y-wheel,p.Z-z), (s,t) =>
                Revolve(2*pi*s, wheel*(.968f+.032f*MathF.Sin(pi*t)), wide*(t-.5f)));
            Panel("Flanc de pneu", rubber, 2, new Vector3(side,0,0), (s,t) =>
                Revolve(2*pi*s,Lerp(rim,wheel*.968f,t),wide*.5f+.026f*MathF.Sin(t*pi)));
            Panel("Flanc intérieur", rubber, 2, new Vector3(-side,0,0), (s,t) =>
                Revolve(2*pi*s,Lerp(rim,wheel*.968f,t),-wide*.5f-.020f*MathF.Sin(t*pi)));
            Panel("Jante", alloy, 2, new Vector3(side,0,0), (s,t) =>
                Revolve(2*pi*s,Lerp(rim*.91f,rim,t),wide*.5f-.017f*t));
            Panel("Disque de frein", brake, 2, new Vector3(side,0,0), (s,t) =>
                Revolve(2*pi*s,Lerp(.003f,rim*.79f,t),wide*.5f-.083f));
            Panel("Moyeu", alloy, 3, new Vector3(side,0,0), (s,t) =>
                Revolve(2*pi*s,Lerp(.001f,rim*.26f,t),wide*.5f+.006f));
            for (var i = 0; i < 10; i++)
            {
                var spoke = 2*pi*i/10;
                Panel("Rayon de jante", alloy, 8, new Vector3(side,0,0), (s,t) =>
                    Revolve(spoke+.075f*t+.087f*(2*s-1),Lerp(rim*.23f,rim*.96f,t),wide*.5f-.008f*t));
            }
        }
        void Box(string name, int material, Vector3 center, Vector3 size)
        {
            Panel(name,material,12, Up,(s,t)=> center+new Vector3((s-.5f)*size.X,size.Y/2,(t-.5f)*size.Z));
            Panel(name,material,12,-Up,(s,t)=> center+new Vector3((s-.5f)*size.X,-size.Y/2,(t-.5f)*size.Z));
            foreach (var side in new[] {-1,1})
            {
                Panel(name,material,12, new Vector3(side,0,0),(s,t)=> center+new Vector3(side*size.X/2,(s-.5f)*size.Y,(t-.5f)*size.Z));
                Panel(name,material,12, new Vector3(0,0,side),(s,t)=> center+new Vector3((s-.5f)*size.X,(t-.5f)*size.Y,side*size.Z/2));
            }
        }
        void Ellipsoid(string name,int material,Vector3 center,Vector3 radius)
        {
            AddPanel(name,material,3,p=>p-center,(s,t)=>
            {
                var polar=pi*t;
                var angle=2*pi*s;
                return center+radius*new Vector3(MathF.Sin(polar)*MathF.Cos(angle),
                    MathF.Cos(polar),MathF.Sin(polar)*MathF.Sin(angle));
            });
        }
        void Panel(string name,int material,int divisor,Vector3 outward,Func<float,float,Vector3> point,AutoMeshBand? band=null)
            => AddPanel(name,material,divisor,_=>outward,point,band);
        void AddPanel(string name,int material,int divisor,Func<Vector3,Vector3> outward,Func<float,float,Vector3> point,AutoMeshBand? band=null)
        {
            parts.Add(Surface(name,material,Math.Max(2,n/divisor),Math.Max(2,n/(divisor*2)),point,outward,band == null ? null : atlas.Trace(name,band)));
        }
    }

    private static bool Positive(float value) => float.IsFinite(value) && value > 0;
    private static float Lerp(float a,float b,float t) => a+(b-a)*t;
    private static readonly Vector3 Up = Vector3.UnitY;
    private static readonly Vector3 Front = Vector3.UnitZ;

    private static AutoMeshPart Surface(string name,int material,int columns,int rows,Func<float,float,Vector3> sample,
        Func<Vector3,Vector3> expected,Func<float,float,Vector2>? uv)
    {
        var stride = columns+1;
        var points = new Vector3[checked(stride*(rows+1))];
        var normals = new Vector3[points.Length];
        var tex = uv == null ? null : new Vector2[points.Length];
        var indices = new uint[checked(columns*rows*6)];
        for (var y=0;y<=rows;y++)
        for (var x=0;x<=columns;x++)
        {
            var s=x/(float)columns; var t=y/(float)rows;
            var point = sample(s,t);
            if (!float.IsFinite(point.LengthSquared()))
                throw new InvalidDataException($"Les paramètres produisent une position invalide sur « {name} ».");
            points[y*stride+x] = point;
            if (uv != null) tex![y*stride+x] = uv(s,t);
        }
        var at=0;
        for (var y=0;y<rows;y++)
        for (var x=0;x<columns;x++)
        {
            var a=y*stride+x; var b=a+1; var c=a+stride; var d=c+1;
            Triangle(a,b,c);
            Triangle(b,d,c);
        }
        for (var i=0;i<normals.Length;i++)
            normals[i] = normals[i].LengthSquared()>0 ? Vector3.Normalize(normals[i]) : Up;
        return new(name,material,points,normals,tex,indices[..at]);

        void Triangle(int a,int b,int c)
        {
            var cross=Vector3.Cross(points[b]-points[a],points[c]-points[a]);
            if (cross.LengthSquared() < 1e-14f) return;
            if (Vector3.Dot(cross,expected((points[a]+points[b]+points[c])/3))<0) { (b,c)=(c,b); cross=-cross; }
            normals[a]+=cross; normals[b]+=cross; normals[c]+=cross;
            indices[at++]=(uint)a; indices[at++]=(uint)b; indices[at++]=(uint)c;
        }
    }
}
