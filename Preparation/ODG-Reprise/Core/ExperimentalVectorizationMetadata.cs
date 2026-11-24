// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Runtime.CompilerServices;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Persistent origin of an editable, uncertified result. Never a fabrication receipt.</summary>
internal static class ExperimentalVectorizationMetadata
{
    private sealed class Entry(string profile){internal string Profile=profile;}
    private static readonly ConditionalWeakTable<IShape,Entry> Entries=new();
    internal static string? Get(IShape shape)=>Entries.TryGetValue(shape,out var entry)?entry.Profile:null;
    internal static bool AutomaticMachineUseAllowed(IShape shape)=>Get(shape)==null;
    internal static void MarkTree(IShape shape,string profile,string? displayName=null)
    {
        if(string.IsNullOrWhiteSpace(profile)||profile.Length>160)throw new ArgumentException("Invalid experimental profile.",nameof(profile));
        Entries.Remove(shape);Entries.Add(shape,new(profile));
        if(displayName!=null)shape.Name=displayName;
        if(shape is IGroupShape group)foreach(var child in group.Children)MarkTree(child,profile,displayName);
        else if(shape is CompoundPathShape compound)foreach(var contour in compound.Contours)MarkTree(contour,profile,displayName);
    }
    internal static void Copy(IShape source,IShape target)
    {
        if(Get(source) is{} profile)MarkTree(target,profile);
    }
}
