// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Collections.Generic;
namespace OpenDarkLivery.Candidate.Core;

public sealed record PatternRecipe(int Kind,double Size,double Angle,double Height,double Weight,double X,double Y,string Background,InkKey? Key)
{
    public static readonly string[] Names=["Chevrons","Damier","Points","Bandes","Diagonales","Filets multiples","Dégradé de bandes","Hexagones","Losanges","Triangles","Carrés","Cercles","Écailles","Croisillons","Maillage","Trame","Perforations","Numérique","Nid d’abeille","Demi-teinte","Pas progressif","Taille progressive","Facettes"];
    public void Validate(){
        if(Kind<0||Kind>=Names.Length||Size<=0||Height<=0||Weight<=0||Weight>100||!double.IsFinite(Size+Height+Weight+Angle+X+Y)||!VectorColor.TryParse(Background,out _))
            throw new ArgumentException("Motif invalide.");
    }
    // A common vector cell, in hundredths of the pitch, for the editor and SVG.
    public string PathData(){
        var s=new System.Text.StringBuilder();
        void Add(FormattableString f)=>s.Append(FormattableString.Invariant(f));
        void Rect(double x,double y,double w,double h)=>Add($"M{x} {y}h{w}v{h}h{-w}Z ");
        void Dot(double x,double y,double r)=>Add($"M{x-r} {y}a{r} {r} 0 1 0 {2*r} 0a{r} {r} 0 1 0 {-2*r} 0Z ");
        double t=Weight*.5;
        switch(Kind){
            case 0:Add($"M0 0L50 35L100 0V{t}L50 {35+t}L0 {t}Z");break;
            case 1:Rect(0,0,50,50);Rect(50,50,50,50);break;
            case 2:Dot(50,50,t*.9);break;
            case 3:Rect(0,0,100,t);break;
            case 4:Add($"M0 0H{t}L100 {100-t}V100H{100-t}L0 {t}Z M0 {100-t}V100H{t}Z M{100-t} 0H100V{t}Z");break;
            case 5:Rect(0,10,100,t);Rect(0,70,100,t/3);break;
            case 6:for(int i=0;i<6;i++)Rect(0,i*16,100,(6-i)*t/22);break;
            case 7:s.Append("M5 50L27 10H73L95 50L73 90H27Z");break;
            case 8:s.Append("M50 0L95 50L50 100L5 50Z");break;
            case 9:s.Append("M50 5L95 90H5Z");break;
            case 10:Rect(50-t,50-t,2*t,2*t);break;
            case 11:Dot(50,50,45);Dot(50,50,45-t*.8);break;
            case 12:s.Append("M0 0H100Q50 140 0 0Z");break;
            case 13:s.Append("M0 0H10L50 40L90 0H100V10L60 50L100 90V100H90L50 60L10 100H0V90L40 50L0 10Z");break;
            case 14:Rect(0,0,100,t/3);Rect(0,t/3,t/3,100-t/3);break;
            case 15:Dot(25,25,t*.45);Dot(75,75,t*.45);break;
            case 16:Rect(0,0,100,100);Dot(50,50,t*.9);break;
            case 17:for(int i=0;i<64;i++)if((i*37+i/8*13)%17<7)Rect(i%8*12.5,i/8*12.5,12.5,12.5);break;
            case 18:s.Append("M0 0H100V100H0Z M2 25L50 2L98 25V75L50 98L2 75Z M0 20L40 0H0Z M60 0L100 20V0Z M0 80L40 100H0Z M60 100L100 80V100Z");break;
            case 19:for(int i=0;i<25;i++)Dot(i%5*20+10,i/5*20+10,1+(i%5)*2);break;
            case 20:for(int i=0;i<5;i++)Rect(i*i*4,0,3,100);break;
            case 21:for(int i=0;i<5;i++)Rect(20*i,40-i*3,4+i*3,8+i*6);break;
            default:s.Append("M0 0L60 10L10 80Z M65 15L99 80L25 99Z");break;
        }
        return s.ToString();
    }
}

public sealed record CellEdit(long Id,double X,double Y,bool Hidden);
public sealed record Distribution
{
    public string Mode {get;init;}="Grille";
    public double Angle {get;init;}
    public double Step {get;init;}=20;
    public double Rise {get;init;}=20;
    public double Stagger {get;init;}
    public double Shift {get;init;}
    public double Turn {get;init;}
    public double Rotation {get;init;}
    public double Scale {get;init;}=1;
    public double EndScale {get;init;}=1;
    public double EndOpacity {get;init;}=1;
    public double Acceleration {get;init;}
    public double DriftX {get;init;}
    public double DriftY {get;init;}
    public double Anchor {get;init;}
    public double Jitter {get;init;}
    public double Spin {get;init;}
    public double SizeNoise {get;init;}
    public double Fade {get;init;}
    public bool Alternate {get;init;}
    public int Seed {get;init;}=1;
    public int Orientation {get;init;}
    public bool Reverse {get;init;}
    public double Start {get;init;}
    public double End {get;init;}
    public double Side {get;init;}
    public Guid? Guide {get;init;}
    public double[]? Route {get;init;}
    public bool Closed {get;init;}
    public CellEdit[] Edits {get;init;}=[];
    public string[] Palette {get;init;}=[];
    public bool RandomColors {get;init;}
    public void Validate(){
        if(Mode is not ("Ligne" or "Grille" or "Cercle" or "Chemin")||Scale<=0||EndScale<=0||EndOpacity is <0 or >1||SizeNoise is <0 or >=1||
            !double.IsFinite(Angle+Step+Rise+Stagger+Shift+Turn+Rotation+Scale+EndScale+EndOpacity+Acceleration+Jitter+Spin+SizeNoise+Fade+Start+End+Side)
            ||!double.IsFinite(DriftX+DriftY+Anchor)||Edits==null||Edits.Any(e=>e==null||!double.IsFinite(e.X+e.Y))||Palette==null||Palette.Any(x=>!VectorColor.TryParse(x,out _))
            ||Mode=="Chemin"&&(Route==null||Route.Length<4||Route.Length%2!=0||Route.Any(x=>!double.IsFinite(x))))throw new ArgumentException("Distribution invalide");
    }
    public static double[] Trace(IShape shape){
        ITypedPathShape path;
        if(shape is BezierShape && shape.Points.Count==4){
            var curve=new PathShape([shape.Points[0],shape.Points[3]]);
            curve.SetSegmentCubicBezier(curve.Segments[0].Id,shape.Points[1],shape.Points[2]);
            path=curve;
        }else if(shape is ILineShape or PolylineShape)path=new PathShape(shape.Points);
        else path=shape as ITypedPathShape??ShapeToPathConverter.Convert(shape);
        var points=ContourGeometry.Flatten(path,.015).Select(AffineGeometry.EffectiveTransform(shape).Apply).ToList();
        if(path.IsClosed&&points.Count>1&&!points.Last().Equals(points.First()))points.Add(points[0]);
        return points.SelectMany(p=>new[]{p.X,p.Y}).ToArray();
    }
    public long Key(long i,int cols)=>Mode=="Grille"?((i/cols)<<32)|(uint)(i%cols):i;
    public CellEdit? Edit(long i,int cols)=>Edits.FirstOrDefault(e=>e.Id==Key(i,cols));
    double Noise(long i,int axis){
        unchecked{
            uint x=(uint)i*747796405u+(uint)Seed*2891336453u+(uint)axis*277803737u;
            x=(x^(x>>16))*2246822519u;x=(x^(x>>13))*3266489917u;
            return (x^(x>>16))/(double)uint.MaxValue*2-1;
        }
    }
    public int Color(long i)=>Palette.Length==0?-1:RandomColors?Math.Min(Palette.Length-1,(int)((Noise(i,5)+1)*.5*Palette.Length)):(int)(i%Palette.Length);
    public double Opacity(long i,DynamicArrayParameters p)=>Edit(i,p.Columns)?.Hidden==true?0:Math.Clamp(1+(EndOpacity-1)*i/Math.Max(1,p.Occurrences-1)+Fade*Noise(i,4),0,1);
    public static double[] Lengths(double[] r){
        var l=new double[r.Length/2];
        for(int j=1;j<l.Length;j++)l[j]=l[j-1]+double.Hypot(r[2*j]-r[2*j-2],r[2*j+1]-r[2*j-1]);
        return l;
    }
    public Func<long,DocumentAffine> Provider(DynamicArrayParameters p,ShapeBounds b){
        var r=Route??[];var lengths=Lengths(r);
        var centre=new Point(b.CenterX,b.CenterY);
        return i=>{
            double f=i/(double)Math.Max(1,p.Occurrences-1),angle=Rotation+Turn*i+Spin*Noise(i,2)+(Alternate&&i%2!=0?180:0);
            double x=0,y=0;
            if(Mode=="Chemin"){
                var distance=Start+Math.Max(0,lengths[^1]-Start-End)*(Closed&&Start+End==0?i/(double)p.Occurrences:f);
                distance=Math.Clamp(Reverse?lengths[^1]-distance:distance,0,lengths[^1]);
                int j=Array.BinarySearch(lengths,distance);j=Math.Clamp(j<0?~j:j,1,lengths.Length-1);
                var t=(distance-lengths[j-1])/Math.Max(1e-10,lengths[j]-lengths[j-1]);
                int k=j*2;double dx=r[k]-r[k-2],dy=r[k+1]-r[k-1],a=Math.Atan2(dy,dx)+(Reverse?Math.PI:0);
                x=r[k-2]+dx*t-centre.X-Side*Math.Sin(a);y=r[k-1]+dy*t-centre.Y+Side*Math.Cos(a);
                if(Orientation!=0)angle+=a*180/Math.PI;
            }else if(Mode=="Cercle"){
                double deg=p.StartAngle+DynamicArrayShape.InstanceAngle(p,i);
                x=p.CentreX!.Value+p.Radius*Math.Cos(deg*Math.PI/180)-centre.X;
                y=p.CentreY!.Value+p.Radius*Math.Sin(deg*Math.PI/180)-centre.Y;
                if(Orientation!=0)angle+=deg+(Orientation==2?90:0);
            }else{
                long col=i%p.Columns,row=i/p.Columns;
                double offset=Mode=="Ligne"?Anchor*(p.Columns-1)*(Step+Acceleration*(p.Columns-2)/2):0;
                var v=DocumentAffine.Rotation(Angle).Apply(new Point(col*Step+row%2*Stagger+Acceleration*col*(col-1)/2-offset,row*Rise+col%2*Shift));
                x=v.X;y=v.Y;
            }
            var e=Edit(i,p.Columns);
            double scale=(Scale+(EndScale-Scale)*f)*(1+SizeNoise*Noise(i,3));
            return DocumentAffine.Translation(x+DriftX*i+Jitter*Noise(i,0)+(e?.X??0),y+DriftY*i+Jitter*Noise(i,1)+(e?.Y??0))*
                DocumentAffine.Around(centre,DocumentAffine.Rotation(angle)*DocumentAffine.Scale(scale,scale));
        };
    }
}
