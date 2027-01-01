// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace OpenDarkLivery.Candidate.Core;

internal enum VectorizationMode { Monochrome, Color }
internal sealed record VectorizationOptions
{
    internal VectorizationMode Mode { get; init; }
    internal int Threshold { get; init; } = 128;
    internal bool Invert { get; init; }
    internal int Colors { get; init; } = 6;
    internal double Smoothing { get; init; } = 0;
    internal double ToleranceMm { get; init; } = .1;
    internal int MinimumAreaPixels { get; init; }
    internal int DenoisePasses { get; init; }
    internal int MergeAreaPixels { get; init; }
    internal int WorkPercent { get; init; } = 100;
    internal void Validate()
    {
        if (!Enum.IsDefined(Mode) || Threshold is < 0 or > 255 || Colors is < 2 or > 32 ||
            !double.IsFinite(Smoothing) || Smoothing is < 0 or > 100 ||
            !double.IsFinite(ToleranceMm) || ToleranceMm is < 0 or > 10 || MinimumAreaPixels is < 0 or > 1000000 ||
            DenoisePasses is <0 or >3 || MergeAreaPixels is <0 or >1000000 || WorkPercent is <10 or >100)
            throw new ArgumentException("Réglages de vectorisation invalides.");
    }
}
internal enum VectorizationLimit { Pixels, Regions, Edges, Nodes }
internal sealed class VectorizationException(string message, VectorizationMetrics? metrics=null, VectorizationLimit? limit=null) : Exception(message)
{
    internal VectorizationMetrics? Metrics { get; } = metrics?.Finish();
    internal VectorizationLimit? Limit { get; } = limit;
}
internal sealed record VectorizationResult(IShape? Shape, int Regions, int Contours, int Nodes,
    int RemovedRegions, bool SimplificationLimited, double MaximumErrorMm)
{
    internal VectorizationMetrics? Metrics { get; init; }
    internal VectorizationGeometry? Geometry { get; init; }
    internal bool HideSourceOnApply { get; init; }
    internal string? ExperimentalProfile { get; init; }
    internal IShape Materialize(CancellationToken token)
    {
        var shape=Shape??Geometry!.Materialize(token);
        if(ExperimentalProfile is{} profile)ExperimentalVectorizationMetadata.MarkTree(shape,profile);
        return shape;
    }
    internal bool HasOutput=>Shape!=null||Geometry!=null;
}

/// <summary>Source-grid segmentation and one planar boundary graph shared by all colors.
/// No UI, decoder, document mutation or second Boolean engine. Geometry is native Path/Bézier.</summary>
internal static class RasterVectorization
{
    internal readonly record struct GridPoint(double X,double Y)
    {
        public static GridPoint operator +(GridPoint a,GridPoint b)=>new(a.X+b.X,a.Y+b.Y);
        public static GridPoint operator -(GridPoint a,GridPoint b)=>new(a.X-b.X,a.Y-b.Y);
        public static GridPoint operator *(GridPoint a,double s)=>new(a.X*s,a.Y*s);
        public static implicit operator Point(GridPoint p)=>new(p.X,p.Y);
        public static implicit operator GridPoint(Point p)=>new(p.X,p.Y);
        internal double DistanceTo(GridPoint p)=>Math.Sqrt((X-p.X)*(X-p.X)+(Y-p.Y)*(Y-p.Y));
    }
    internal const int MaxPixels = 16_000_000;
    internal const int MaxEdges = 100_000;
    internal const int MaxRegions = 4096;
    internal const int MaxNodes = 120_000;
    internal static long WorkspacePeak(int width, int height)
    {
        var count = checked((long)width * height);
        if (width <= 0 || height <= 0 || count > MaxPixels)
            throw new VectorizationException("Vectorisation limitée à 16 millions de pixels analysés, sans réduction de résolution. Choisissez une image plus petite.",limit:VectorizationLimit.Pixels);
        // Prepared Skia appearance, labels, component IDs, reusable flood queue,
        // histogram, shared graph, contour copies and native documentary nodes.
        return checked(32 * count + 1280 * Math.Min(4 * count, MaxEdges) + RasterMemoryBudget.WorkspaceBytes);
    }
    internal static long WorkspacePeak(int width,int height,VectorizationOptions options)
    {
        options.Validate();
        _=WorkspacePeak(width,height); // Preserve the V1/001A 16 MP source admission.
        var (w,h)=VectorizationRasterPreparation.Size(width,height,options.WorkPercent);var count=(long)w*h;
        // Fixed allocation accounting, not a larger safety limit: two filtering
        // buffers (8N), or one area-sampled buffer (4N); grouping uses 24N
        // component structs + 4N linked pixels + at most 4N sorted IDs.
        var grouping=options.Mode==VectorizationMode.Color&&options.MergeAreaPixels>0;
        var extra=options.DenoisePasses>0?8*count:options.WorkPercent<100||grouping?4*count:0;
        if(options.Mode==VectorizationMode.Color&&options.MergeAreaPixels>0)extra+=32*count;
        return checked(WorkspacePeak(w,h)+extra);
    }
    internal readonly record struct Edge(int A, int B)
    {
        internal static Edge Of(int a, int b) => a < b ? new(a,b) : new(b,a);
    }
    internal sealed record Loop(int Region, int[] Vertices, double Area);
    private sealed class Bin
    {
        internal long Count, R, G, B, A, Squares;
        internal VectorColor Color => new((byte)(R/Count),(byte)(G/Count),(byte)(B/Count),(byte)(A/Count));
        internal void Add(VectorColor c) { Count++; R+=c.R; G+=c.G; B+=c.B; A+=c.A;Squares+=c.R*c.R+c.G*c.G+c.B*c.B+c.A*c.A; }
    }
    internal const int MaximumDominantColors = 1 << 16; // Four bits per RGBA channel in Key.
    private static int Key(VectorColor c) => (c.R>>4)<<12 | (c.G>>4)<<8 | (c.B>>4)<<4 | c.A>>4;
    private static VectorColor Pixel(ReadOnlySpan<byte> rgba, int pixel, bool premultiplied)
    {
        var p = pixel*4; var a = rgba[p+3];
        byte Channel(int v) => (byte)Math.Min(255,(v*255 + a/2)/Math.Max(1,(int)a));
        return premultiplied && a is >0 and <255
            ? new(Channel(rgba[p]),Channel(rgba[p+1]),Channel(rgba[p+2]),a)
            : new(rgba[p],rgba[p+1],rgba[p+2],a);
    }
    private static (VectorColor[] Colors, Dictionary<int,int> Map) Quantize(ReadOnlySpan<byte> rgba, int count, int colors,
        bool premultiplied, CancellationToken token,VectorizationMetrics metrics,bool nearest, long[]? populations = null)
    {
        var bins = new SortedDictionary<int,Bin>();var minimumAlpha=255;var maximumAlpha=0;
        for (var i=0;i<count;i++)
        {
            if ((i&4095)==0) token.ThrowIfCancellationRequested();
            var c=Pixel(rgba,i,premultiplied); if(c.A==0)continue;
            minimumAlpha=Math.Min(minimumAlpha,c.A);maximumAlpha=Math.Max(maximumAlpha,c.A);
            var key=Key(c); if(!bins.TryGetValue(key,out var bin))bins.Add(key,bin=new()); bin.Add(c);
        }
        metrics.QuantizationBins=bins.Count;
        if(bins.Count==0)return (Array.Empty<VectorColor>(),new());
        if (populations != null && colors >= bins.Count)
        {
            // Every occupied bucket can contribute directly. No splitting or
            // nearest-palette search is needed when none have to be combined.
            var representatives = bins.Values.OrderByDescending(bin => bin.Count).ToArray();
            for (var index = 0; index < representatives.Length; index++) populations[index] = representatives[index].Count;
            return (representatives.Select(bin => bin.Color).ToArray(), new());
        }
        var varyingAlpha=minimumAlpha!=maximumAlpha;metrics.AlphaAwareQuantization=varyingAlpha;
        // Extraction uses the populations of the partition. Vectorization still
        // remaps histogram buckets when its rendering options require it.
        nearest = populations == null && (nearest || varyingAlpha);
        var boxes=new List<int[]> { bins.Keys.ToArray() };
        int Value(int key,int channel) { var c=bins[key].Color; return channel switch {0=>c.R,1=>c.G,2=>c.B,_=>c.A}; }
        (double Score,int Channel) SplitPriority(int[] box)
        {
            var weight=box.Sum(k=>bins[k].Count);
            if(!varyingAlpha)
            {
                // Preserve the qualified A/B palette and refusal diagnostics for
                // constant-alpha images. Only the demonstrated alpha-range case
                // needs the population-aware split below.
                var range=Enumerable.Range(0,4).Select(c=>(Spread:box.Max(k=>Value(k,c))-box.Min(k=>Value(k,c)),Channel:c))
                    .OrderByDescending(s=>s.Spread).ThenBy(s=>s.Channel).First();
                return((double)range.Spread*weight,range.Channel);
            }
            // Population-weighted variance of the histogram representatives.
            // Range alone lets a few antialiased alpha pixels dominate a whole
            // flat-color logo. Keep alpha as a real channel, weighted like RGB.
            var best=(Score:0d,Channel:0);
            for(var channel=0;channel<4;channel++)
            {
                double sum=0,squares=0;
                foreach(var key in box){var v=Value(key,channel);var n=bins[key].Count;sum+=v*n;squares+=(double)v*v*n;}
                var score=Math.Max(0,squares-sum*sum/weight);
                if(score>best.Score)best=(score,channel);
            }
            return best;
        }
        var splits = new PriorityQueue<(int Index, int Channel), (double Priority, int Index)>();
        void Enqueue(int index)
        {
            var box = boxes[index];
            if (box.Length < 2) return;
            var (score, channel) = SplitPriority(box);
            if (score > 0) splits.Enqueue((index, channel), (-score, index));
        }
        Enqueue(0);
        while(boxes.Count<colors && splits.TryDequeue(out var candidate, out _))
        {
            token.ThrowIfCancellationRequested();
            var sorted=boxes[candidate.Index].OrderBy(k=>Value(k,candidate.Channel)).ThenBy(k=>k).ToArray();
            var half=sorted.Sum(k=>bins[k].Count)/2;long cumulative=0;var split=1;
            for(var i=0;i<sorted.Length-1;i++){cumulative+=bins[sorted[i]].Count;split=i+1;if(cumulative>=half)break;}
            boxes[candidate.Index]=sorted[..split];boxes.Add(sorted[split..]);
            Enqueue(candidate.Index);
            Enqueue(boxes.Count - 1);
        }
        var palette=new List<VectorColor>();var map=new Dictionary<int,int>();
        var colorIndices = new Dictionary<VectorColor, int>();
        foreach(var box in boxes)
        {
            var weight=box.Sum(k=>bins[k].Count);
            var c=new VectorColor((byte)(box.Sum(k=>bins[k].R)/weight),(byte)(box.Sum(k=>bins[k].G)/weight),
                (byte)(box.Sum(k=>bins[k].B)/weight),(byte)(box.Sum(k=>bins[k].A)/weight));
            if (!colorIndices.TryGetValue(c, out var index))
            {
                index = palette.Count;
                colorIndices.Add(c, index);
                palette.Add(c);
            }
            foreach(var key in box)map[key]=index;
        }
        // Exact accumulated pixel error for each bin/representative, including its
        // within-bin variance. Integer sums avoid rounded-mean assignment biases.
        static long Squared(Bin bin,VectorColor c)=>bin.Squares-2*(bin.R*c.R+bin.G*c.G+bin.B*c.B+bin.A*c.A)+
            bin.Count*(c.R*c.R+c.G*c.G+c.B*c.B+c.A*c.A);
        double before=0,after=0;long pixels=0;
        foreach(var (key,bin) in bins)
        {
            token.ThrowIfCancellationRequested();var selected=map[key];var error=Squared(bin,palette[selected]);before+=error;pixels+=bin.Count;
            if(nearest)
                for(var i=0;i<palette.Count;i++)
                {var distance=Squared(bin,palette[i]);if(distance<error){selected=i;error=distance;}}
            if(selected!=map[key])metrics.ReassignedColorBins++;map[key]=selected;after+=error;
            if (populations != null) populations[selected] += bin.Count;
        }
        metrics.QuantizationMeanSquaredBefore=pixels>0?before/pixels:0;metrics.QuantizationMeanSquaredAfter=pixels>0?after/pixels:0;
        return (palette.ToArray(),map);
    }

    internal static string[] DominantColors(ImagePixels image, int count, CancellationToken token)
        => DominantShares(image,count,token).Select(x=>x.Hex).ToArray();

    internal static (string Hex,long Count)[] DominantShares(ImagePixels image,int count,CancellationToken token)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        var pixelCount = checked(image.Width * image.Height);
        var effectiveCount = Math.Min(count, Math.Min(pixelCount, MaximumDominantColors));
        var populations = new long[effectiveCount];
        var (colors, _) = Quantize(image.Rgba, pixelCount, effectiveCount,
            false, token, new VectorizationMetrics(), false, populations);
        return colors.Select((color, index) => (Color: color, Population: populations[index]))
            .Where(item => item.Population > 0).OrderByDescending(item => item.Population)
            .GroupBy(item=>item.Color.ToHex()).Select(g=>(g.Key,g.Sum(x=>x.Population))).ToArray();
    }

    internal static VectorizationResult Calculate(int width, int height, ReadOnlySpan<byte> rgba,
        DocumentAffine placement, DocumentAffine worldPlacement, VectorizationOptions options,
        CancellationToken token=default, bool premultiplied=false, VectorizationMetrics? metrics=null)
    {
        options.Validate();token.ThrowIfCancellationRequested();
        using var memory=RasterMemoryBudget.Reserve(WorkspacePeak(width,height,options),width,height);
        var analysis=Analyze(width,height,rgba,placement,worldPlacement,options,token,premultiplied,metrics);
        return Complete(analysis,options,token,analysis.Metrics);
    }
    internal sealed record Analysis(int Width,int Height,DocumentAffine Placement,DocumentAffine WorldPlacement,
        List<VectorColor> Colors,List<GridPoint> Seeds,int Removed,List<GridPoint> Points,Dictionary<long,int> Vertices,
        Dictionary<int,HashSet<int>> Graph,HashSet<Edge> Edges,List<Loop> Loops,HashSet<int> Exact,VectorizationMetrics Metrics);
    internal static Analysis Analyze(int width,int height,ReadOnlySpan<byte> rgba,DocumentAffine placement,
        DocumentAffine worldPlacement,VectorizationOptions options,CancellationToken token,bool premultiplied=false,VectorizationMetrics? metrics=null)
    {
        options.Validate(); token.ThrowIfCancellationRequested();
        metrics ??= new();metrics.SourceWidth=width;metrics.SourceHeight=height;metrics.WorkPercent=options.WorkPercent;
        if(rgba.Length!=checked(width*height*4) || !placement.TryInverse(out _) || !worldPlacement.TryInverse(out _))
            throw new VectorizationException("Pixels ou transformation de l'image invalides.");
        metrics.Next("working raster/filter");
        byte[]? prepared=null;
        if(options.WorkPercent<100||options.DenoisePasses>0||premultiplied&&options.Mode==VectorizationMode.Color&&options.MergeAreaPixels>0)
        {
            prepared=VectorizationRasterPreparation.Prepare(width,height,rgba,premultiplied,options,metrics,token);
            (width,height)=VectorizationRasterPreparation.Size(width,height,options.WorkPercent);rgba=prepared;premultiplied=false;
        }
        var count=checked(width*height);metrics.Width=width;metrics.Height=height;metrics.Next("quantization");
        var palette=options.Mode==VectorizationMode.Color ? Quantize(rgba,count,options.Colors,premultiplied,token,metrics,
            options.WorkPercent<100||options.DenoisePasses>0||options.MergeAreaPixels>0)
            : (Colors:new[]{VectorColor.Black},Map:new Dictionary<int,int>());
        metrics.PaletteColors=palette.Colors.Length; metrics.Next("threshold/labels");
        var labels=new int[count];
        for(var i=0;i<count;i++)
        {
            if((i&4095)==0)token.ThrowIfCancellationRequested();
            var c=Pixel(rgba,i,premultiplied);
            var foreground=options.Invert ? .2126*c.R+.7152*c.G+.0722*c.B>=options.Threshold
                : .2126*c.R+.7152*c.G+.0722*c.B<options.Threshold;
            labels[i]=c.A==0 ? -1 : options.Mode==VectorizationMode.Color ? palette.Map[Key(c)] : foreground?0:-1;
            if(c.A>0){metrics.VisiblePixels++;var lum=(int)(.2126*c.R+.7152*c.G+.0722*c.B);metrics.MinimumLuminance=Math.Min(metrics.MinimumLuminance,lum);metrics.MaximumLuminance=Math.Max(metrics.MaximumLuminance,lum);}
            if(labels[i]>=0)metrics.ForegroundPixels++;
        }
        var regions=new int[count];var queue=new int[count];var colors=new List<VectorColor>();var seeds=new List<GridPoint>();var removed=0;
        if(options.Mode==VectorizationMode.Color&&options.MergeAreaPixels>0)
        {
            metrics.Next("region grouping");
            VectorizationRegionGrouping.Apply(width,height,labels,regions,queue,rgba,palette.Colors,options.MergeAreaPixels,metrics,token);
        }
        uint usedColors=0;foreach(var label in labels)if(label>=0)usedColors|=1U<<label;
        metrics.EffectiveColors=System.Numerics.BitOperations.PopCount(usedColors);
        metrics.Next("components/filter");
        for(var start=0;start<count;start++)
        {
            if((start&4095)==0)token.ThrowIfCancellationRequested();
            if(labels[start]<0)continue;
            var color=labels[start];var head=0;var tail=1;queue[0]=start;labels[start]=-color-2;long alpha=0;
            while(head<tail)
            {
                if((head&4095)==0)token.ThrowIfCancellationRequested();
                var p=queue[head++];alpha+=rgba[p*4+3];var x=p%width;var y=p/width;
                void Visit(int n){if(labels[n]==color){labels[n]=-color-2;queue[tail++]=n;}}
                if(x>0)Visit(p-1);if(x+1<width)Visit(p+1);if(y>0)Visit(p-width);if(y+1<height)Visit(p+width);
            }
            metrics.Components++;
            if(options.Mode!=VectorizationMode.Color||options.MergeAreaPixels==0)metrics.DetectedComponents=metrics.Components;
            if(tail<options.MinimumAreaPixels){removed++;metrics.RemovedRegions=removed;metrics.RemovedPixels+=tail;continue;}
            if(colors.Count>=MaxRegions)throw new VectorizationException($"Au moins {colors.Count+1} régions retenues (limite {MaxRegions}), après filtrage de {removed} petites régions. Augmentez l’aire minimale"+
                (options.Mode==VectorizationMode.Color?" ou réduisez le nombre de couleurs.":" ou ajustez le seuil / l’inversion."),metrics,VectorizationLimit.Regions);
            colors.Add(options.Mode==VectorizationMode.Color ? palette.Colors[color] : VectorColor.Black with {A=(byte)(alpha/tail)});
            metrics.RetainedRegions=colors.Count;
            if(tail<=8)metrics.SmallRegions++;
            seeds.Add(new(start%width+.5,start/width+.5));
            for(var i=0;i<tail;i++)regions[queue[i]]=colors.Count;
        }
        if(colors.Count==0){metrics.Next("complete");return new(width,height,placement,worldPlacement,colors,seeds,removed,new(),new(),new(),new(),new(),new(),metrics);}
        metrics.Next("boundary runs/count");
        // A run ends at every change of the ordered pair of adjacent regions.
        // Thus turns and junctions survive identically on both sides; only collinear
        // degree-two pixel vertices disappear. Count before allocating the graph.
        void Boundaries(Action<int,int,int,int,int,int>? emit)
        {
            int Region(int x,int y)=>x<0||x>=width||y<0||y>=height?0:regions[y*width+x];
            void Run(int first,int second,int x1,int y1,int x2,int y2)
            {
                if(emit!=null){emit(first,second,x1,y1,x2,y2);return;}
                metrics.RawEdges+=Math.Abs(x2-x1)+Math.Abs(y2-y1);metrics.GraphEdges++;
            }
            for(var y=0;y<=height;y++)
            {
                token.ThrowIfCancellationRequested();
                for(var x=0;x<width;)
                {
                    var top=Region(x,y-1);var bottom=Region(x,y);if(top==bottom){x++;continue;}
                    var start=x++;while(x<width&&Region(x,y-1)==top&&Region(x,y)==bottom)x++;
                    Run(bottom,top,start,y,x,y);
                }
            }
            for(var x=0;x<=width;x++)
            {
                token.ThrowIfCancellationRequested();
                for(var y=0;y<height;)
                {
                    var left=Region(x-1,y);var right=Region(x,y);if(left==right){y++;continue;}
                    var start=y++;while(y<height&&Region(x-1,y)==left&&Region(x,y)==right)y++;
                    Run(left,right,x,start,x,y);
                }
            }
        }
        Boundaries(null);
        if(metrics.GraphEdges>MaxEdges)throw new VectorizationException($"{metrics.RawEdges} arêtes pixel, {metrics.GraphEdges} arêtes après fusion collinéaire exacte (limite {MaxEdges}). "+
            "Refus avant simplification et lissage. "+(options.Mode==VectorizationMode.Color?"Réduisez les couleurs ou augmentez l’aire minimale des régions.":
                "Ajustez le seuil / l’inversion ; l’aire minimale aide seulement les petites régions pleines, pas les trous."),metrics,VectorizationLimit.Edges);
        metrics.Next("boundary graph");
        var points=new List<GridPoint>();var vertices=new Dictionary<long,int>();
        int Vertex(int x,int y)
        {
            var key=(long)y*(width+1)+x;
            if(vertices.TryGetValue(key,out var id))return id;
            id=points.Count;vertices.Add(key,id);points.Add(new(x,y));return id;
        }
        var outgoing=Enumerable.Range(0,colors.Count).Select(_=>new Dictionary<int,List<int>>()).ToArray();
        var graph=new Dictionary<int,HashSet<int>>();var edges=new HashSet<Edge>();
        void Add(int region,int x1,int y1,int x2,int y2)
        {
            var a=Vertex(x1,y1);var b=Vertex(x2,y2);
            if(!outgoing[region-1].TryGetValue(a,out var ends))outgoing[region-1][a]=ends=new();ends.Add(b);
            if(!edges.Add(Edge.Of(a,b)))return;
            if(!graph.TryGetValue(a,out var neighbors))graph[a]=neighbors=new();neighbors.Add(b);
            if(!graph.TryGetValue(b,out neighbors))graph[b]=neighbors=new();neighbors.Add(a);
        }
        Boundaries((first,second,x1,y1,x2,y2)=>
        {
            if(first!=0)Add(first,x1,y1,x2,y2);
            if(second!=0)Add(second,x2,y2,x1,y1);
        });
        int Direction(int a,int b){var d=points[b]-points[a];return d.X>0?0:d.Y>0?1:d.X<0?2:3;}
        metrics.Next("contours");
        var loops=new List<Loop>();
        for(var region=0;region<outgoing.Length;region++)
        {
            var next=outgoing[region];var visited=new HashSet<(int,int)>();
            foreach(var (first,ends) in next.OrderBy(p=>p.Key))foreach(var end in ends.Order())
            {
                if(visited.Contains((first,end)))continue;
                var ring=new List<int>();var a=first;var b=end;
                do
                {
                    token.ThrowIfCancellationRequested();
                    if(!visited.Add((a,b)))throw new VectorizationException("Contour de pixels ambigu. Aucun résultat n'a été ajouté.");
                    ring.Add(a);var direction=Direction(a,b);var candidates=next[b];
                    // Right-turn first preserves 4-connected components at diagonal saddle points.
                    var c=candidates.OrderBy(n=>((Direction(b,n)-direction+4)%4) switch {1=>0,0=>1,3=>2,_=>3}).First();
                    a=b;b=c;
                }while(a!=first||b!=end);
                var area=Area(ring.Select(i=>points[i]).ToArray());
                if(ring.Count<3||Math.Abs(area)<1e-12)throw new VectorizationException("Contour dégénéré. Aucun résultat ajouté.");
                loops.Add(new(region,ring.ToArray(),area));
                metrics.Contours=loops.Count;
            }
        }
        var exact=graph.Keys.ToHashSet();
        // First remove only collinear degree-two vertices, identically for both neighboring regions.
        foreach(var (id,neighbors) in graph)
        {
            if(neighbors.Count!=2)continue;var n=neighbors.ToArray();
            if(Math.Abs(Cross(points[n[0]]-points[id],points[n[1]]-points[id]))<1e-12)exact.Remove(id);
        }
        return new(width,height,placement,worldPlacement,colors,seeds,removed,points,vertices,graph,edges,loops,exact,metrics);
    }
    internal static VectorizationResult Complete(Analysis analysis,VectorizationOptions options,CancellationToken token,VectorizationMetrics metrics,bool materialize=true)
    {
        var (width,height,placement,worldPlacement,colors,seeds,removed,points,vertices,graph,edges,loops,exact,_)=analysis;
        token.ThrowIfCancellationRequested();
        if(colors.Count==0)return new(null,0,0,0,removed,false,0){Metrics=metrics};
        GridPoint World(int id)=>worldPlacement.Apply(new(points[id].X/width,points[id].Y/height));
        var kept=exact.ToHashSet();bool limited=false;double maximumError=0;
        metrics.ExactVertices=exact.Count;metrics.Next("simplification");
        if(options.ToleranceMm>0)
        {
            // Keep characteristic tiny contours in every mode. Anchor the actual
            // boundary used by the topology witnesses rather than letting RDP
            // move it across a near-edge seed/probe and veto the whole image.
            var locked=loops.Where(l=>l.Vertices.Length<=8).SelectMany(l=>l.Vertices).ToHashSet();
            foreach(var loop in loops.Where(l=>l.Area<0))
            {locked.Add(loop.Vertices[0]);locked.Add(loop.Vertices[1]);}
            foreach(var seed in seeds)
            {
                var x=(int)seed.X;var y=(int)seed.Y;
                for(var dy=0;dy<=1;dy++)for(var dx=0;dx<=1;dx++)
                    if(vertices.TryGetValue((long)(y+dy)*(width+1)+x+dx,out var id))
                    {locked.Add(id);locked.UnionWith(graph[id]);}
            }
            var chains=new List<int[]>();
            var seen=new HashSet<Edge>();
            foreach(var initial in edges.OrderBy(e=>e.A).ThenBy(e=>e.B))
            {
                token.ThrowIfCancellationRequested();if(seen.Contains(initial))continue;
                var chain=new List<int>();
                var a=graph[initial.A].Count!=2?initial.A:initial.B;var b=a==initial.A?initial.B:initial.A;
                // A degree-two seed can lie between junctions: first find the end in that direction.
                var cursor=a;var previous=b;var walk=new HashSet<int>();
                while(graph[cursor].Count==2 && walk.Add(cursor))
                {var n=graph[cursor].First(i=>i!=previous);previous=cursor;cursor=n;}
                if(graph[cursor].Count!=2){a=cursor;b=previous;}
                chain.Add(a);var first=a;
                while(true)
                {
                    if(!seen.Add(Edge.Of(a,b)))break;
                    chain.Add(b);if(b==first||graph[b].Count!=2)break;
                    var c=graph[b].First(i=>i!=a);a=b;b=c;
                }
                if(chain.Count<3)continue;
                chains.Add(chain.ToArray());
                var simplified=new HashSet<int>();
                void Simplify(int start,int end)
                {
                    var pending=new Stack<(int,int)>();pending.Push((start,end));simplified.Add(chain[start]);simplified.Add(chain[end]);
                    while(pending.TryPop(out var range))
                    {
                        token.ThrowIfCancellationRequested();var error=0d;var split=-1;
                        for(var i=range.Item1+1;i<range.Item2;i++)
                        {
                            if(locked.Contains(chain[i])){error=double.PositiveInfinity;split=i;break;}
                            var d=Distance(World(chain[i]),World(chain[range.Item1]),World(chain[range.Item2]));if(d>error){error=d;split=i;}
                        }
                        if(error>options.ToleranceMm && split>=0)
                        {simplified.Add(chain[split]);pending.Push((range.Item1,split));pending.Push((split,range.Item2));}
                        else maximumError=Math.Max(maximumError,error);
                    }
                }
                if(chain[0]==chain[^1])
                {
                    var far=Enumerable.Range(1,chain.Count-2).OrderByDescending(i=>points[chain[0]].DistanceTo(points[chain[i]])).First();
                    Simplify(0,far);Simplify(far,chain.Count-1);
                }
                else
                {
                    // Keep the first edge at every junction: its cyclic ordering is a topology contract.
                    simplified.Add(chain[0]);simplified.Add(chain[^1]);Simplify(1,chain.Count-2);
                }
                foreach(var id in chain)if(!simplified.Contains(id))kept.Remove(id);else kept.Add(id);
            }
            // A veto restores whole shared chains, never just one polygon side
            // or part of an RDP chord (which could break its mm error bound).
            // Two repair passes, then the original exact fallback. All passes
            // share the same intersection work budget; safety limits stay fixed.
            var restored=new HashSet<int>();long checks=0;
            for(var pass=0;;pass++)
            {
                metrics.TopologyValidationPasses++;
                metrics.Next("topology witnesses/"+pass);
                var safe=Safe(loops,kept,points,seeds,token,metrics,ref checks,out var affected);
                metrics.Next("topology repair/"+pass);
                if(safe)break;
                limited=true;
                if(pass>=2||affected==null){kept=exact;maximumError=0;break;}
                var repaired=false;
                for(var i=0;i<chains.Count;i++)
                {
                    token.ThrowIfCancellationRequested();
                    if(restored.Contains(i)||!chains[i].Any(affected.Contains))continue;
                    restored.Add(i);repaired=true;
                    foreach(var id in chains[i])if(exact.Contains(id))kept.Add(id);
                }
                metrics.TopologyRestoredChains=restored.Count;
                if(!repaired){kept=exact;maximumError=0;break;}
            }
        }
        var paths=new List<VectorizationGeometry.Region>();var nodeCount=0;var smooth=options.Smoothing/100*.25;
        metrics.SimplifiedVertices=kept.Count;metrics.Next("native paths/bezier");
        var roundingIndex=smooth>0?new BoundaryIndex(ReducedEdges(loops,kept).ToArray(),points,token):null;
        if(roundingIndex?.Available==false){smooth=0;limited=true;}
        foreach(var component in loops.GroupBy(l=>l.Region).OrderBy(g=>g.Key))
        {
            var contours=new List<VectorizationGeometry.Contour>();
            foreach(var loop in component)
            {
                var ids=loop.Vertices.Where(kept.Contains).ToArray();
                if(ids.Length<3)throw new VectorizationException("La simplification supprimerait une région ou un trou.");
                var nodes=new List<Point>();var segments=new List<VectorizationGeometry.Segment>();var starts=new List<int>();var ends=new List<int>();
                GridPoint Place(GridPoint p)=>placement.Apply(new(p.X/width,p.Y/height));
                for(var i=0;i<ids.Length;i++)
                {
                    token.ThrowIfCancellationRequested();
                    var p=points[ids[i]];var before=points[ids[(i+ids.Length-1)%ids.Length]];var after=points[ids[(i+1)%ids.Length]];
                    var rounding=graph[ids[i]].Count==2 && Math.Abs(Cross(p-before,after-p))>1e-12 ? smooth : 0;
                    // Corner triangles occupy at most a quarter source pixel in either direction.
                    // Other boundaries near a proposed round corner veto it, rather than changing topology.
                    var distance=Math.Min(rounding*Math.Min(p.DistanceTo(before),p.DistanceTo(after)),smooth);
                    if(distance>0 && !CornerClear(p,ids[i],roundingIndex!,points,distance)) {distance=0;limited=true;}
                    var input=distance>0?p+(before-p)*(distance/p.DistanceTo(before)):p;
                    var output=distance>0?p+(after-p)*(distance/p.DistanceTo(after)):p;
                    starts.Add(nodes.Count);nodes.Add(Place(input));ends.Add(nodes.Count-1);
                    if(distance>0)
                    {
                        var start=nodes.Count-1;nodes.Add(Place(output));ends[^1]=nodes.Count-1;
                        segments.Add(new(start,ends[^1],Place(input+(p-input)*(2d/3)),Place(output+(p-output)*(2d/3)),true));
                        metrics.CubicSegments++;
                    }
                }
                for(var i=0;i<ids.Length;i++)segments.Add(new(ends[i],starts[(i+1)%ids.Length]));
                // Native Path segments must follow the canonical node order.
                segments=segments.OrderBy(s=>s.Start).ToList();
                nodeCount+=nodes.Count;metrics.Nodes=nodeCount;
                if(nodeCount>MaxNodes)throw new VectorizationException($"Au moins {nodeCount} nœuds vectoriels (limite {MaxNodes}). Réduisez le lissage, augmentez la tolérance ou filtrez les petites régions.",metrics,VectorizationLimit.Nodes);
                contours.Add(new(nodes.ToArray(),segments.ToArray()));
            }
            paths.Add(new(contours.ToArray(),colors[component.Key]));
        }
        token.ThrowIfCancellationRequested();
        var geometry=new VectorizationGeometry(paths.ToArray());
        metrics.Next("document objects");
        var shape=materialize?geometry.Materialize(token):null;
        metrics.Next("complete");
        return new(shape,paths.Count,loops.Count,nodeCount,removed,limited,maximumError){Metrics=metrics,Geometry=geometry};
    }

    private static double Cross(GridPoint a,GridPoint b)=>a.X*b.Y-a.Y*b.X;
    private static double Area(IReadOnlyList<GridPoint> ring)
    {double result=0;for(var i=0;i<ring.Count;i++)result+=Cross(ring[i],ring[(i+1)%ring.Count]);return result/2;}
    private static double Distance(GridPoint p,GridPoint a,GridPoint b)
    {var d=b-a;var length=d.X*d.X+d.Y*d.Y;if(length==0)return p.DistanceTo(a);var t=Math.Clamp(((p.X-a.X)*d.X+(p.Y-a.Y)*d.Y)/length,0,1);return p.DistanceTo(a+d*t);}
    private static IEnumerable<Edge> ReducedEdges(IEnumerable<Loop> loops,HashSet<int> kept)
    {
        var edges=new HashSet<Edge>();foreach(var loop in loops){var ids=loop.Vertices.Where(kept.Contains).ToArray();for(var i=0;i<ids.Length;i++)edges.Add(Edge.Of(ids[i],ids[(i+1)%ids.Length]));}return edges;
    }
    private static bool Safe(List<Loop> loops,HashSet<int> kept,List<GridPoint> points,List<GridPoint> seeds,CancellationToken token,VectorizationMetrics metrics,
        ref long checks,out HashSet<int>? affected)
    {
        var invalid=new HashSet<int>();affected=invalid;
        void Reject(string reason,IEnumerable<int> vertices){metrics.SimplificationRejection??=reason;invalid.UnionWith(vertices);}
        var reduced=new List<(Loop Original,VectorizationContainment Contains)>();
        foreach(var loop in loops)
        {
            token.ThrowIfCancellationRequested();
            var ring=loop.Vertices.Where(kept.Contains).Select(i=>points[i]).ToArray();
            if(ring.Length<3 || Area(ring)*loop.Area<=0)Reject("contour/orientation",loop.Vertices);
            reduced.Add((loop,new VectorizationContainment(ring.Select(p=>(Point)p).ToArray(),token)));
        }
        if(invalid.Count>0)return false;
        // Preserve every region seed and every original hole's interior probe.
        foreach(var group in reduced.GroupBy(l=>l.Original.Region))
        {
            token.ThrowIfCancellationRequested();
            var contours=group.Select(l=>l.Contains).ToArray();
            var parity=contours.Length==1?contours[0]:VectorizationContainment.Combine(contours,token);
            if(!parity.Contains(seeds[group.Key],token))Reject("region seed",group.SelectMany(l=>l.Original.Vertices));
            foreach(var hole in group.Where(l=>l.Original.Area<0))
            {
                var a=points[hole.Original.Vertices[0]];var b=points[hole.Original.Vertices[1]];var d=b-a;
                var probe=(a+b)*.5+new GridPoint(d.Y,-d.X)*(.1/Math.Max(1,a.DistanceTo(b)));
                if(!hole.Contains.Contains(probe,token))Reject("hole parity",hole.Original.Vertices);
                else if(parity.Contains(probe,token))Reject("hole parity",group.SelectMany(l=>l.Original.Vertices));
            }
        }
        if(invalid.Count>0)return false;
        metrics.Next("topology intersections");
        var edges=ReducedEdges(loops,kept).ToArray();var index=new BoundaryIndex(edges,points,token);
        if(!index.Available){metrics.SimplificationRejection??="boundary index capacity";affected=null;return false;}
        for(var i=0;i<edges.Length;i++)
        {
            token.ThrowIfCancellationRequested();var e=edges[i];var a=points[e.A];var b=points[e.B];
            foreach(var j in index.Query(Math.Min(a.X,b.X),Math.Min(a.Y,b.Y),Math.Max(a.X,b.X),Math.Max(a.Y,b.Y)))
            {
                if(j<=i)continue;var f=edges[j];var c=points[f.A];var d=points[f.B];
                if(Math.Min(c.X,d.X)>Math.Max(a.X,b.X)||Math.Max(c.X,d.X)<Math.Min(a.X,b.X)||
                    Math.Min(c.Y,d.Y)>Math.Max(a.Y,b.Y)||Math.Max(c.Y,d.Y)<Math.Min(a.Y,b.Y))continue;
                if(++checks>5_000_000){metrics.SimplificationRejection??="intersection work budget";affected=null;return false;}
                if(e.A==f.A||e.A==f.B||e.B==f.A||e.B==f.B)
                {
                    var shared=e.A==f.A||e.A==f.B?e.A:e.B;var p=points[shared];var u=points[e.A==shared?e.B:e.A]-p;var v=points[f.A==shared?f.B:f.A]-p;
                    if(Math.Abs(Cross(u,v))<1e-12 && u.X*v.X+u.Y*v.Y>0)Reject("junction overlap",new[]{e.A,e.B,f.A,f.B});
                    continue;
                }
                if(Cross(b-a,c-a)*Cross(b-a,d-a)<=0 && Cross(d-c,a-c)*Cross(d-c,b-c)<=0)Reject("boundary intersection",new[]{e.A,e.B,f.A,f.B});
            }
        }
        return invalid.Count==0;
    }
    private sealed class BoundaryIndex
    {
        private readonly Dictionary<(int,int),List<int>> _cells=new();
        private readonly double _cell;
        internal Edge[] Edges { get; }
        internal bool Available { get; }=true;
        internal BoundaryIndex(Edge[] edges,List<GridPoint> points,CancellationToken token)
        {
            Edges=edges;_cell=Math.Max(1,Math.Sqrt((points.Max(p=>p.X)-points.Min(p=>p.X)+1)*(points.Max(p=>p.Y)-points.Min(p=>p.Y)+1)/Math.Max(1,edges.Length)));
            var entries=0;
            for(var i=0;i<edges.Length;i++)
            {
                token.ThrowIfCancellationRequested();var a=points[edges[i].A];var b=points[edges[i].B];
                for(var x=(int)(Math.Min(a.X,b.X)/_cell);x<=(int)(Math.Max(a.X,b.X)/_cell);x++)
                for(var y=(int)(Math.Min(a.Y,b.Y)/_cell);y<=(int)(Math.Max(a.Y,b.Y)/_cell);y++)
                {
                    if(++entries>1_000_000){Available=false;_cells.Clear();return;}
                    if(!_cells.TryGetValue((x,y),out var list))_cells[(x,y)]=list=new();list.Add(i);
                }
            }
        }
        internal HashSet<int> Query(double minX,double minY,double maxX,double maxY)
        {
            var result=new HashSet<int>();
            for(var x=(int)Math.Floor(minX/_cell);x<=(int)Math.Floor(maxX/_cell);x++)
            for(var y=(int)Math.Floor(minY/_cell);y<=(int)Math.Floor(maxY/_cell);y++)
                if(_cells.TryGetValue((x,y),out var list))result.UnionWith(list);
            return result;
        }
    }
    private static bool CornerClear(GridPoint p,int vertex,BoundaryIndex index,List<GridPoint> points,double radius)
    {
        foreach(var i in index.Query(p.X-radius,p.Y-radius,p.X+radius,p.Y+radius))
        {var edge=index.Edges[i];if(edge.A!=vertex&&edge.B!=vertex&&Distance(p,points[edge.A],points[edge.B])<=radius*1.01)return false;}
        return true;
    }
}
