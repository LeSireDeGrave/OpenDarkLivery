// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using OpenDarkLivery.Candidate.Core;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Services;

// Original geometric artwork. Country identifiers follow ISO 3166-1 alpha-2.
internal static class CrewFlags
{
    internal static readonly Dictionary<string,string> Countries=new()
    {
        ["FR"]="France",["BE"]="Belgique",["CH"]="Suisse",["IT"]="Italie",["GB"]="Royaume-Uni",
        ["DE"]="Allemagne",["NL"]="Pays-Bas",["AT"]="Autriche",["IE"]="Irlande",["PL"]="Pologne",
        ["SE"]="Suède",["FI"]="Finlande",["DK"]="Danemark",["NO"]="Norvège",["JP"]="Japon",
        ["LU"]="Luxembourg",["RO"]="Roumanie",["HU"]="Hongrie",["CZ"]="Tchéquie",["UA"]="Ukraine",
        ["ID"]="Indonésie",["MC"]="Monaco",["NG"]="Nigeria",["GR"]="Grèce"
    };
    internal static string Code(string name)=>Countries.FirstOrDefault(x=>
        x.Key.Equals(name,StringComparison.OrdinalIgnoreCase)||x.Value.Equals(name,StringComparison.OrdinalIgnoreCase)).Key??"";
    internal static DriverCard? Member(LiveryVariant? v,int rank)
    {
        if(v==null||rank<1)return null;
        return v.Crew?.Members.ElementAtOrDefault(rank-1)??(rank==1?new DriverCard(Guid.Empty,v.Driver,Country:v.Country):null);
    }
    private static readonly Dictionary<string,ImagePixels> Cache=new();
    internal static ImagePixels? Pixels(DriverCard? driver)
    {
        if(driver==null||driver.Flag=="none")return null;
        if(driver.Custom!=null)return LiveryTextures.ReadPng(driver.Custom,1024);
        string code=driver.Flag.Length==0?Code(driver.Country):driver.Flag;
        if(!Countries.ContainsKey(code))return null;
        lock(Cache)
        {
            if(!Cache.TryGetValue(code,out var image))Cache[code]=image=Draw(code);
            return image;
        }
    }
    private static ImagePixels Draw(string code)
    {
        const string white="FFFFFF",red="E30613",blue="003580",gold="FFCE00",green="009246";
        using var bitmap=new SKBitmap(360,240,SKColorType.Rgba8888,SKAlphaType.Unpremul);
        using var canvas=new SKCanvas(bitmap);
        using var pen=new SKPaint{IsAntialias=true};
        void Rect(string color,float x=0,float y=0,float w=360,float h=240)
        {
            pen.Color=SKColor.Parse("#"+color);
            canvas.DrawRect(x,y,w,h,pen);
        }
        void Bands(bool vertical,params string[] colors)
        {
            for(int i=0;i<colors.Length;i++)
                if(vertical)Rect(colors[i],i*360/colors.Length,0,360/colors.Length,240);
                else Rect(colors[i],0,i*240/colors.Length,360,240/colors.Length);
        }
        void Cross(string color,int x,int width)
        {
            Rect(color,x-width/2,0,width);Rect(color,0,120-width/2,360,width);
        }
        canvas.Clear();
        switch(code)
        {
            case "FR":Bands(true,"002654",white,"ED2939");break;
            case "BE":Bands(true,"000000","FDDA24","EF3340");break;
            case "IT":Bands(true,green,white,"CE2B37");break;
            case "DE":Bands(false,"000000","DD0000",gold);break;
            case "NL":Bands(false,"AE1C28",white,"21468B");break;
            case "AT":Bands(false,red,white,red);break;
            case "IE":Bands(true,"169B62",white,"FF883E");break;
            case "PL":Bands(false,white,"DC143C");break;
            case "LU":Bands(false,red,white,"00A3E0");break;
            case "RO":Bands(true,blue,gold,red);break;
            case "HU":Bands(false,red,white,"477050");break;
            case "UA":Bands(false,"0057B7","FFDD00");break;
            case "ID":case "MC":Bands(false,red,white);break;
            case "NG":Bands(true,"008751",white,"008751");break;
            case "CH":Rect(red,60,0,240);Rect(white,155,45,50,150);Rect(white,105,95,150,50);break;
            case "JP":Rect(white);pen.Color=SKColor.Parse("#BC002D");canvas.DrawCircle(180,120,72,pen);break;
            case "SE":Rect("006AA7");Cross("FECC02",135,48);break;
            case "FI":Rect(white);Cross(blue,130,64);break;
            case "DK":Rect("C8102E");Cross(white,120,36);break;
            case "NO":Rect(red);Cross(white,130,60);Cross(blue,130,30);break;
            case "CZ":
                Bands(false,white,red);
                using(var path=new SKPath()){
                    path.MoveTo(0,0);path.LineTo(180,120);path.LineTo(0,240);path.Close();
                    pen.Color=SKColor.Parse("#11457E");canvas.DrawPath(path,pen);
                }
                break;
            case "GR":
                Rect("0D5EAF");
                for(int i=1;i<9;i+=2)Rect(white,0,i*240f/9,360,240f/9);
                Rect("0D5EAF",0,0,133,133);Rect(white,53,0,27,133);Rect(white,0,53,133,27);break;
            case "GB":
                Rect("012169");
                foreach(var width in new[]{46,18})
                {
                    pen.Color=SKColor.Parse(width==46?"#FFFFFF":"#C8102E");pen.StrokeWidth=width;
                    canvas.DrawLine(0,0,360,240,pen);canvas.DrawLine(0,240,360,0,pen);
                }
                Cross(white,180,76);Cross("C8102E",180,44);break;
        }
        return ImagePixels.FromRgba(360,240,bitmap.GetPixelSpan());
    }
}
