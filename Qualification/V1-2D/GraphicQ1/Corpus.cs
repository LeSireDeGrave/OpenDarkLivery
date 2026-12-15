// SPDX-License-Identifier: GPL-3.0-or-later
// Native 2D qualification only. No project reference, no writes to the installation.
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Runtime.Loader;
using System.Collections.Generic;
using System.Security.Cryptography;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.ViewModels;
using OpenDarkLivery.Candidate.Views;
using Point=OpenDarkLivery.Candidate.Core.Point;
using Path=System.IO.Path;
namespace OpenDarkLivery.Candidate.Tests;
internal static partial class Q1 {
 static T Ink<T>(T s,string color) where T:IShape{
  s.VisualStyle.FillEnabled=true;s.VisualStyle.FillColor=VectorColor.Parse(color);s.VisualStyle.Stroke.IsEnabled=false;return s;
 }
 static partial void Design(Document d,Layer layer){
  var page=d.PageBounds;double u=page.Width/1000;
  Point P(double x,double y)=>new(page.MinX+u*x,page.MinY+y*page.Height/1000);
  IShape Rect(double x,double y,double width,double height,string c)=>Ink(new RectangleShape(P(x,y),u*width,u*height),c);
  IShape Disc(double x,double y,double size,string c)=>Ink(new EllipseShape(ShapeType.Ellipse,P(x,y),u*size,u*size),c);
  IShape Poly(string c,params double[] xy)=>Ink(new PathShape(Enumerable.Range(0,xy.Length/2).Select(i=>P(xy[2*i],xy[2*i+1])),true),c);
  IShape Text(double x,double y,double size,string label,string c,double angle=0)=>Ink(new TextShape(P(x,y),label,"Arial",size*u*72/25.4,true,true,TextHorizontalAlignment.Center,rotationDegrees:angle),c);
  void Add(params IShape[] shapes){foreach(var s in shapes)layer.AddShape(s);}
  void Copy(IShape s,double x,double y,double angle=0){var pt=P(x,y);Add(new LinkedCloneShape(s.Id,id=>id==s.Id?s:null,new(pt.X,pt.Y,angle)));}
  var geo=new GeometryService(); const string white="#F8FAEE", navy="#08142B",mint="#36FAD5",red="#FF413D",gold="#FFBC21";
  IShape Badge(double x,double y,double r,string color){
   var ring=geo.BooleanOperation(Disc(x,y,r,color),Disc(x,y,r*.66,color),BooleanOperation.Difference);
   var mark=Poly(color,x-r*.7,y+r*.24,x+r*.15,y-r*.29,x+r*.7,y-r*.24,x-r*.15,y+r*.29);
   return new GroupShape([Ink(ring,color),mark]);
  }
  IShape Fade(IShape s,string a,string b,string c,bool radial=false){
   s.VisualStyle.FillGradient=new GradientFill(radial?FillKind.RadialGradient:FillKind.LinearGradient,
    radial?P(500,500):P(0,0),radial?P(1100,500):P(960,300),radial?P(500,1100):P(-300,960),
    [new(0,VectorColor.Parse(a)),new(.52,VectorColor.Parse(b)),new(1,VectorColor.Parse(c))]);return s;
  }
  void Plate(double x,double y,string num,double angle,string accent){
   var sign=angle==0?1:-1;
   Add(new GroupShape([Rect(x,y,88,77,white),Rect(x,y-sign*34,88,10,accent),Text(x,y+5*sign,73,num,navy,angle)]));
  }
  if(key=="Endurance"){
   Add(Fade(Rect(500,500,1000,1000,navy), "#215579","#102749","#040B1F",true));
   for(int side=0;side<2;side++){
    double flip=side==0?1:-1;double Y(double y)=>side==0?y:1202-y;
    foreach(var (offset,c) in new[]{(0,mint),(48,"#0C9AA6"),(68,white),(75,navy)})
     Add(Poly(c,0,Y(186+offset),370,Y(334+offset),720,Y(337+offset),1000,Y(104+offset),1000,Y(235+offset),720,Y(422+offset),370,Y(409+offset),0,Y(284+offset)));
    for(int i=0;i<17;i++){var line=Rect(64+18*i,Y(318+i*5),7,62,"#226180");line.Rotate(28*flip);Add(line);}
    Add(Text(514,Y(253),44,"VORTEX",white,side*180),Text(645,Y(356),15,"O C E A N   /   2 4 H",navy,side*180));
    Plate(740,Y(276),"47",side*180,mint);
   }
   for(int i=0;i<3;i++)Add(Rect(500,562+35*i,1000,i==1?54:6,i==1?mint:white));
   Add(Badge(274,596,128,white),Text(720,597,35,"VORTEX",navy),Text(867,597,52,"47",navy),Text(311,99,37,"V O R T E X",white));
  } else if(key=="Rallye"){
   Add(Rect(500,495,1000,990,"#202458"));
   for(int side=0;side<2;side++){
    double Y(double y)=>side==0?y:840-y;
    foreach(var (dy,c) in new[]{(0,"#0469C8"),(75,"#24D7CF"),(112,white),(131,gold),(180,red)})
     Add(Poly(c,0,Y(-140+dy),315,Y(5+dy),714,Y(-128+dy),1000,Y(-4+dy),1000,Y(92+dy),708,Y(-49+dy),315,Y(82+dy),0,Y(-58+dy)));
    for(int j=0;j<9;j++){var bar=Rect(620+29*j,Y(206-8*j),14,70,gold);bar.Rotate(side==0?26:-26);Add(bar);}
    Plate(349,Y(114),"06",side*180,red);
    Add(Text(515,Y(114),56,"ALTO",navy,side*180),Text(515,Y(154),18,"M O T O R S",navy,side*180));
   }
   Add(Disc(146,423,239,red),Disc(146,423,205,gold),Badge(146,423,147,navy),Disc(532,420,179,white),Text(532,420,109,"06",navy,90));
   for(int i=0;i<14;i++)Add(Rect(50+i*74,935,38,103,i%2==0?red:gold));
   Add(Text(837,423,67,"ALTO",white,90));
  } else {
   Add(Fade(Rect(500,500,1000,1000,navy),"#150930","#442184","#121525"));
   for(int j=0;j<2;j++){
    double Y(double y)=>j==0?y:1488-y;
    foreach(var (o,c) in new[]{(0,"#9655F5"),(42,"#EB4399"),(72,"#C5FF34"),(86,navy)})
      Add(Poly(c,0,Y(302+o),406,Y(510+o),705,Y(510+o),1000,Y(355+o),1000,Y(480+o),705,Y(636+o),410,Y(618+o),0,Y(439+o)));
    Add(Text(567,Y(620),46,"APEX LAB",white,j*180));Plate(774,Y(621),"92",j*180,"#C5FF34");
   }
   string[] sponsors=["KITE","AURUM","NOVA","PULSE","TORQ","DELTA","NORD","ZENIT","VOLT","KORA","ONDA","FIBRE"];
   for(int i=0;i<sponsors.Length;i++){
    var x=84+166*(i%6);var y=65+55*(i/6);
    var master=new GroupShape([Badge(x-38,y,21,i%2==0?"#C5FF34":"#FB7BCC"),Text(x+10,y,17,sponsors[i],white)]);
    Add(master);Copy(master,x,y+165);Copy(master,x,y+260,180);
    Copy(master,306+112*(i%6),683+35*(i/6));Copy(master,306+112*(i%6),805-35*(i/6),180);
   }
   Add(Text(605,183,66,"A P E X   L A B",white),Badge(145,805,113,"#C5FF34"));
  }
  var rgba=new byte[128*128*4];
  for(int y=0;y<128;y++)for(int x=0;x<128;x++){
   int i=(128*y+x)*4;rgba[i]=255;rgba[i+1]=255;rgba[i+2]=255;
   rgba[i+3]=(byte)(Math.Abs(x-64)+Math.Abs(y-64)<61?(x/16%2==0?175:255):0);
  }
  var png=LiveryTextures.EncodePng(128,128,rgba);
  var image=LiveryTextures.ReadPng(png);Check(image.CopyRgba().AsSpan().SequenceEqual(rgba)||DiffVisible(rgba,image.CopyRgba())==0,"alpha");
  Add(new ImageShape(image,P(498,477)){Name="Q1 Alpha"});
 }
 static int DiffVisible(byte[] a,byte[] b){int n=0;for(int i=0;i<a.Length;i+=4)if(a[i+3]!=b[i+3]||a[i+3]!=0&&!a.AsSpan(i,3).SequenceEqual(b.AsSpan(i,3)))n++;return n;}
}
