// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Threading;

namespace OpenDarkLivery.Candidate.Services;

// Diagnostic-only, execution-context scoped. No receiver/measurement in normal
// operation; observers must be bounded and must not change execution policy.
internal static class VectorCoreExecutionObservation
{
    internal interface IReceiver
    {
        void Phase(string name,bool begin);
        void MemoryGuard(long privateBytes);
        void Segmentation(int regions,int classes,long estimatedBytes);
        void Topology(int edges,int vertices,int cycles,long estimatedBytes);
        void Parameters(VectorCoreAdapterOptions options);
    }
    private static readonly AsyncLocal<IReceiver?> Receiver=new();
    internal static IDisposable Observe(IReceiver receiver)
    {
        var previous=Receiver.Value;Receiver.Value=receiver;
        return new Scope(()=>Receiver.Value=previous);
    }
    internal static void Phase(string name,bool begin)=>Receiver.Value?.Phase(name,begin);
    internal static void MemoryGuard(long bytes)=>Receiver.Value?.MemoryGuard(bytes);
    internal static void Segmentation(int regions,int classes,long bytes)=>Receiver.Value?.Segmentation(regions,classes,bytes);
    internal static void Topology(int edges,int vertices,int cycles,long bytes)=>Receiver.Value?.Topology(edges,vertices,cycles,bytes);
    internal static void Parameters(VectorCoreAdapterOptions options)=>Receiver.Value?.Parameters(options);
    private sealed class Scope(Action end):IDisposable
    {
        public void Dispose()=>Interlocked.Exchange(ref _end,null)?.Invoke();
        private Action? _end=end;
    }
}
