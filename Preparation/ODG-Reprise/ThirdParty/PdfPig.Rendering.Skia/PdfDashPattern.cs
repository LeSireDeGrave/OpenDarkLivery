// SPDX-License-Identifier: Apache-2.0
// ODG extension: retain PDF real-valued dash phases across PdfPig graphics-state copies.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Graphics;
using UglyToad.PdfPig.Graphics.Core;
using UglyToad.PdfPig.Graphics.Operations;
using UglyToad.PdfPig.Parser;
using UglyToad.PdfPig.Tokenization.Scanner;
using UglyToad.PdfPig.Tokens;

namespace UglyToad.PdfPig.Rendering.Skia;

/// <summary>PdfPig 0.1.16 stores Phase as int. Preserve the real value without changing its ABI.</summary>
public static class PdfDashPattern
{
    private sealed record PhaseValue(double Value);
    // Each operation owns its immutable array. Graphics-state q/Q copies keep that array;
    // weak keys release the phase with the last operation/state, without a global document cache.
    private static readonly ConditionalWeakTable<IReadOnlyList<double>, PhaseValue> Phases = new();
    public static double GetPhase(LineDashPattern pattern) => pattern.Array is not null && Phases.TryGetValue(pattern.Array,out var phase) ? phase.Value : pattern.Phase;
    public static LineDashPattern Create(IReadOnlyList<double> values,double phase)
    {
        if (!double.IsFinite(phase) || phase < 0 || phase > float.MaxValue ||
            values.Any(v=>!double.IsFinite(v) || v<0 || v>float.MaxValue) || (values.Count>0 && values.Sum()<=0))
            throw new InvalidOperationException("Invalid PDF dash pattern or phase.");
        if(values.Count==0)return LineDashPattern.Solid;
        var pattern=new LineDashPattern(0,values.ToArray());
        Phases.Add(pattern.Array,new(phase));
        return pattern;
    }
    public static IPageContentParser CreateParser(int maxDepth) => new PageContentParser(new Factory(),new StackDepthGuard(maxDepth),false);
    public static void ApplyExtendedState(IOperationContext context,DictionaryToken? dictionary,IPdfTokenScanner scanner)
    {
        if(dictionary is not null && dictionary.TryGet(NameToken.Create("D"),scanner,out ArrayToken? dash))
        {
            if(dash.Data.Count!=2 || dash.Data[0] is not ArrayToken array || dash.Data[1] is not NumericToken phase)
                throw new InvalidOperationException("Invalid PDF extended dash state.");
            context.SetLineDashPattern(Create(array.Data.Select(t=>t is NumericToken n?n.Data:throw new InvalidOperationException("Invalid PDF dash entry.")).ToArray(),phase.Data));
        }
    }
    private sealed class Factory : IGraphicsStateOperationFactory
    {
        public IGraphicsStateOperation? Create(OperatorToken op,IReadOnlyList<IToken> operands)
        {
            if(op.Data!="d")return ReflectionGraphicsStateOperationFactory.Instance.Create(op,operands);
            if(operands.Count!=2 || operands[0] is not ArrayToken array || operands[1] is not NumericToken phase)
                throw new InvalidOperationException("Invalid PDF dash operation.");
            return new Operation(PdfDashPattern.Create(array.Data.Select(t=>t is NumericToken n?n.Data:throw new InvalidOperationException("Invalid PDF dash entry.")).ToArray(),phase.Data));
        }
    }
    private sealed class Operation(LineDashPattern pattern) : IGraphicsStateOperation
    {
        public string Operator => "d";
        public void Run(IOperationContext context) => context.SetLineDashPattern(pattern);
        public void Write(Stream stream)
        {
            var text="["+string.Join(" ",pattern.Array.Select(v=>v.ToString("R",CultureInfo.InvariantCulture)))+"] "+GetPhase(pattern).ToString("R",CultureInfo.InvariantCulture)+" d\n";
            stream.Write(Encoding.ASCII.GetBytes(text));
        }
    }
}
