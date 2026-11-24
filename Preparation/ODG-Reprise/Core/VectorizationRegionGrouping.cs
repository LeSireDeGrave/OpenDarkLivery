// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Threading;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Bounded, deterministic grouping before native region admission.
/// Only small regions with a weak shared boundary and similar palette color
/// are absorbed by a region of at least their size. Transparent pixels never merge.</summary>
internal static class VectorizationRegionGrouping
{
    private struct Component { internal int Parent,Size,Color,First,Last;internal uint PaletteMask; }
    private struct Boundary { internal int Length;internal long Difference; }
    internal const int MaximumColorDistance=64;
    internal static void Apply(int width,int height,int[] labels,int[] ids,int[] queue,
        ReadOnlySpan<byte> pixels,VectorColor[] palette,int area,VectorizationMetrics metrics,CancellationToken token)
    {
        var count=labels.Length;Array.Fill(ids,-1);var components=new Component[count];var next=new int[count];var total=0;
        for(var start=0;start<count;start++)
        {
            if((start&4095)==0)token.ThrowIfCancellationRequested();
            if(labels[start]<0||ids[start]>=0)continue;
            var color=labels[start];var head=0;var tail=1;queue[0]=start;ids[start]=total;
            while(head<tail)
            {
                if((head&4095)==0)token.ThrowIfCancellationRequested();var p=queue[head++];var x=p%width;var y=p/width;
                void Visit(int q){if(ids[q]<0&&labels[q]==color){ids[q]=total;queue[tail++]=q;}}
                if(x>0)Visit(p-1);if(x+1<width)Visit(p+1);if(y>0)Visit(p-width);if(y+1<height)Visit(p+width);
            }
            for(var i=0;i<tail;i++)next[queue[i]]=i+1<tail?queue[i+1]:-1;
            components[total]=new(){Parent=total,Size=tail,Color=color,First=start,Last=queue[tail-1],PaletteMask=1U<<color};total++;
        }
        metrics.DetectedComponents=total;var order=new int[total];for(var i=0;i<total;i++)order[i]=i;
        long comparisons=0;
        try
        {
            Array.Sort(order,(a,b)=>
            {
                if((++comparisons&4095)==0){Volatile.Write(ref metrics.GroupingSortComparisons,comparisons);token.ThrowIfCancellationRequested();}
                var c=components[a].Size.CompareTo(components[b].Size);return c!=0?c:a.CompareTo(b);
            });
        }
        catch(InvalidOperationException ex) when(ex.InnerException is OperationCanceledException&&token.IsCancellationRequested)
        {throw new OperationCanceledException(token);}
        Volatile.Write(ref metrics.GroupingSortComparisons,comparisons);
        int Root(int id)
        {var root=id;while(components[root].Parent!=root)root=components[root].Parent;while(id!=root){var n=components[id].Parent;components[id].Parent=root;id=n;}return root;}
        static int Distance(VectorColor a,VectorColor b)
        {var r=(int)a.R-b.R;var g=(int)a.G-b.G;var blue=(int)a.B-b.B;return r*r+g*g+blue*blue;}
        var neighbors=new Dictionary<int,Boundary>();long work=0;
        for(var pass=0;pass<3;pass++)
        {
            var changed=false;
            foreach(var id in order)
            {
                token.ThrowIfCancellationRequested();if(Root(id)!=id||components[id].Size>=area)continue;
                neighbors.Clear();var crowded=false;
                for(var p=components[id].First;p>=0;p=next[p])
                {
                    if((++work&1023)==0)token.ThrowIfCancellationRequested();
                    if(work>32L*count){metrics.GroupingWorkLimited=true;break;}
                    var x=p%width;var y=p/width;
                    // ReadOnlySpan cannot be captured by a local callback.
                    for(var direction=0;direction<4;direction++)
                    {
                        if(direction==0&&x==0||direction==1&&x+1==width||direction==2&&y==0||direction==3&&y+1==height)continue;
                        var q=direction switch{0=>p-1,1=>p+1,2=>p-width,_=>p+width};if(ids[q]<0)continue;
                        if(pixels[p*4+3]!=pixels[q*4+3])continue;
                        var other=Root(ids[q]);if(other==id)continue;
                        var a=palette[components[id].Color];var b=palette[components[other].Color];
                        if(a.A!=b.A||Distance(a,b)>MaximumColorDistance*MaximumColorDistance)continue;
                        var compatible=true;
                        for(var member=0;member<palette.Length;member++)
                            if((components[id].PaletteMask&(1U<<member))!=0&&Distance(palette[member],b)>MaximumColorDistance*MaximumColorDistance){compatible=false;break;}
                        if(!compatible)continue;
                        if(components[other].Size<components[id].Size||components[other].Size==components[id].Size&&other>id)continue;
                        var dr=(int)pixels[p*4]-pixels[q*4];var dg=(int)pixels[p*4+1]-pixels[q*4+1];var db=(int)pixels[p*4+2]-pixels[q*4+2];
                        neighbors.TryGetValue(other,out var boundary);boundary.Length++;boundary.Difference+=dr*dr+dg*dg+db*db;neighbors[other]=boundary;
                        if(neighbors.Count>RasterVectorization.MaxRegions){crowded=true;break;}
                    }
                    if(crowded)break;
                }
                if(metrics.GroupingWorkLimited)break;
                if(crowded)continue;
                var winner=-1;var best=double.PositiveInfinity;var longest=0;
                foreach(var (candidate,boundary) in neighbors)
                {
                    var mean=(double)boundary.Difference/boundary.Length;if(mean>MaximumColorDistance*MaximumColorDistance)continue;
                    var score=Distance(palette[components[id].Color],palette[components[candidate].Color])+mean;
                    if(score<best||score==best&&(boundary.Length>longest||boundary.Length==longest&&candidate<winner))
                    {winner=candidate;best=score;longest=boundary.Length;}
                }
                if(winner<0)continue;
                components[id].Parent=winner;components[winner].Size+=components[id].Size;
                components[winner].PaletteMask|=components[id].PaletteMask;
                next[components[winner].Last]=components[id].First;components[winner].Last=components[id].Last;
                metrics.GroupingUnions++;changed=true;
            }
            if(!changed||metrics.GroupingWorkLimited)break;
        }
        for(var p=0;p<count;p++)
        {
            if((p&4095)==0)token.ThrowIfCancellationRequested();if(ids[p]<0)continue;
            var color=components[Root(ids[p])].Color;
            metrics.GroupingMaximumColorDistance=Math.Max(metrics.GroupingMaximumColorDistance,Math.Sqrt(Distance(palette[labels[p]],palette[color])));
            labels[p]=color;
        }
        Array.Clear(ids); // Reuse this allocation for final documentary region IDs.
    }
}
