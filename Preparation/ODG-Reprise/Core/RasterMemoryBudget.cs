// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using System.Collections.Generic;
using System.Linq;
using System.ComponentModel;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Allocation estimates, independent of the machine and of pixel allocation.</summary>
internal static class RasterMemoryBudget
{
    // System.Text.Json's current byte[] Base64 writer accepts at most 125,000,000 bytes.
    // This is a persistence capability, not an admission budget or a desired resolution.
    internal const int MaxAssetBytes = 125_000_000;
    internal const long WorkspaceBytes = 8L * 1024 * 1024;
    // Telemetry failure is not evidence of exhaustion. Permit only a bounded
    // small operation when no trustworthy system headroom can be obtained.
    internal const long UnknownMemoryBudget = 128L * 1024 * 1024;
    internal const long MaxProjectBytes = (int.MaxValue - 64L) / 2; // UTF-16 string + runtime object header.
    private static readonly AsyncLocal<Func<long>?> BudgetOverride = new();
    private static readonly AsyncLocal<Reservation?> OwnReservation = new();
    private static readonly object ReservationGate = new();
    private static readonly HashSet<Reservation> ActiveReservations = new();
    private static long _reservations;
    internal static long ReservedBytes => Volatile.Read(ref _reservations);
    internal readonly record struct Snapshot(long Capacity, long ProcessBytes, long LastGcLoad, long HighLoadThreshold,
        long? SystemAvailable = null, bool Uncertain = false);
    internal readonly record struct Cost(long Source, long Decoded, long InternalRgba, long DecoderReserve,
        long Preview, long Mask, long Transient, long Safety, long Peak);

    internal static long PixelBytes(int width, int height)
    {
        if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        return checked(checked((long)width * height) * 4);
    }

    // CopyRgba + UTF-8 writer growth/pool buckets + UTF-16 JSON + validation/geometry.
    // 8R bounds the measured 9MP serialization path; it is not eight documentary assets.
    internal static long SerializationPeak(long uniqueRasterBytes) => checked(8 * uniqueRasterBytes + WorkspaceBytes);
    internal static long Base64Bytes(long rgbaBytes) => checked(checked((rgbaBytes + 2) / 3) * 4);
    internal static long ImportPeak(int width, int height, long sourceBytes)
        => EstimateImport(width, height, sourceBytes).Peak;
    internal static Cost EstimateImport(int width, int height, long sourceBytes)
    {
        if (sourceBytes < 0) throw new ArgumentOutOfRangeException(nameof(sourceBytes));
        var rgba = PixelBytes(width, height);
        // Source byte[] and SKData, decoded RGBA, oriented RGBA, codec scratch reserve.
        // Codec stays alive during documentary validation. First render (3R) fits this peak.
        return new(sourceBytes,rgba,rgba,rgba,checked(2*rgba),0,checked(sourceBytes+8*rgba),WorkspaceBytes,
            checked(2 * sourceBytes + 3 * rgba + SerializationPeak(rgba)));
    }
    // ReadAllText, JsonDocument, serializer UTF-8 pool, decoded table and immutable copies.
    // Includes pool growth/retention: measured process delta reaches 10F for the 9MP case.
    internal static long LoadPeak(long fileBytes) => checked(16 * fileBytes + WorkspaceBytes);

    internal static long UniqueBytes(IEnumerable<IShape> shapes) => shapes.SelectMany(GroupHierarchy.Leaves)
        .OfType<ImageShape>().Where(s=>s.Link is null).Select(s => s.Pixels).Distinct(ReferenceEqualityComparer.Instance)
        .Cast<ImagePixels>().Aggregate(0L, (sum, p) => checked(sum + PixelBytes(p.Width, p.Height)));

    internal static long CurrentBudget()
    {
        long otherReservations;
        lock(ReservationGate)
            otherReservations = Math.Max(0, ActiveReservations.Where(r=>ReferenceEquals(r.Provider,BudgetOverride.Value))
                .Sum(r=>r.Bytes) - OwnBytes());
        if (BudgetOverride.Value is { } provider) return Math.Max(0, provider() - otherReservations);
        var info = GC.GetGCMemoryInfo();
        var total = info.TotalAvailableMemoryBytes;
        long used;
        try
        {
            using var process = Process.GetCurrentProcess();
            process.Refresh();
            used = Math.Max(process.PrivateMemorySize64, Math.Max(process.WorkingSet64, GC.GetTotalMemory(false)));
        }
        catch (Exception e) when (e is InvalidOperationException or NotSupportedException or Win32Exception) { used = -1; }
        var system = OperatingSystem.IsLinux() ? LinuxMemoryInfo.Read() : (LinuxMemoryInfo.Snapshot?)null;
        var windows = OperatingSystem.IsWindows() ? WindowsMemoryInfo.Read() : null;
        var capacity = windows?.Capacity ?? system?.Capacity ?? 0;
        if (capacity > 0) total = total > 0 ? Math.Min(total, capacity) : capacity;
        return Math.Max(0, FromSnapshot(new(total, used, info.MemoryLoadBytes, info.HighMemoryLoadThresholdBytes,
            windows?.Available ?? system?.Available, system?.Uncertain ?? false)) - otherReservations);
    }
    internal static long FromSnapshot(Snapshot info)
    {
        var total = info.Capacity;
        var unknown = total <= 0 || info.ProcessBytes < 0 || info.Uncertain || info.SystemAvailable is < 0;
        // TotalAvailableMemoryBytes is capacity (possibly a GC/container limit), not free RAM.
        // Limit the process to half that capacity, then leave half its remaining allowance
        // for the next operation/UI/history. A current process sample is taken on every call.
        var processHeadroom = total > 0 ? Math.Max(0, total / 2 - Math.Max(0, info.ProcessBytes)) : 2 * UnknownMemoryBudget;
        var threshold = info.HighLoadThreshold > 0 ? Math.Min(total, info.HighLoadThreshold) : total;
        long systemHeadroom;
        if (info.SystemAvailable is >= 0) systemHeadroom = info.SystemAvailable.Value;
        else if (unknown || info.LastGcLoad < 0 || info.LastGcLoad > total)
        { systemHeadroom = 2 * UnknownMemoryBudget; unknown = true; }
        else systemHeadroom = info.LastGcLoad > 0 ? Math.Max(0, threshold - info.LastGcLoad) : processHeadroom;
        var budget = Math.Min(processHeadroom, systemHeadroom) / 2;
        return unknown ? Math.Min(UnknownMemoryBudget, budget) : budget;
    }

    internal static void Ensure(long peak, int? width = null, int? height = null)
    {
        var budget = CurrentBudget();
        if (peak <= budget) return;
        var dimensions = width.HasValue ? $" ({width} × {height} pixels)" : "";
        throw new RasterImportException($"Cette opération image{dimensions} nécessite environ {Memory(peak)} de mémoire. " +
            $"L’application dispose actuellement d'un budget sûr d'environ {Memory(budget)}. " +
            "L'opération a été annulée pour éviter une saturation mémoire.", kind: RasterImportFailure.Limit);
    }
    internal static IDisposable Reserve(long peak, int? width = null, int? height = null)
    {
        lock (ReservationGate)
        {
            Ensure(peak,width,height);
            var own = OwnBytes();
            if (own >= peak) return new Scope(() => { });
            var additional = peak - own;
            _reservations = checked(_reservations + additional);
            var reservation = new Reservation(additional,OwnReservation.Value,BudgetOverride.Value);
            ActiveReservations.Add(reservation);
            OwnReservation.Value = reservation;
            return reservation;
        }
    }
    private static long OwnBytes()
    {
        long bytes = 0;
        for(var scope=OwnReservation.Value;scope!=null;scope=scope.Previous)
            if(Volatile.Read(ref scope.Active)!=0 && ReferenceEquals(scope.Provider,BudgetOverride.Value))bytes=checked(bytes+scope.Bytes);
        return bytes;
    }
    // Token identity survives async execution-context copies. Disposed tokens never count
    // as an exemption for another worker, and disposal cannot subtract a context-local scalar.
    private sealed class Reservation(long bytes, Reservation? previous, Func<long>? provider) : IDisposable
    {
        internal readonly Func<long>? Provider=provider;
        internal readonly long Bytes=bytes;
        internal readonly Reservation? Previous=previous;
        internal int Active=1;
        public void Dispose()
        {
            lock(ReservationGate)
            {
                if(Interlocked.Exchange(ref Active,0)==0)return;
                _reservations-=Bytes;
                ActiveReservations.Remove(this);
                if(ReferenceEquals(OwnReservation.Value,this))OwnReservation.Value=Previous;
            }
        }
    }
    internal static void EnsureAsset(int width, int height)
    {
        long bytes;
        try { bytes = PixelBytes(width, height); }
        catch (Exception ex) when (ex is OverflowException or ArgumentOutOfRangeException)
        { throw new RasterImportException("Les dimensions de l'image sont invalides ou impossibles à représenter. Aucune image n'a été ajoutée.", ex, RasterImportFailure.Limit); }
        if (bytes > MaxAssetBytes)
            throw new RasterImportException($"Cette image ({width} × {height} pixels, {Memory(bytes)} décodés) dépasse la capacité technique " +
                "de stockage d'une ressource image dans le format ODG actuel (125 millions d'octets). Aucune image n'a été ajoutée.", kind: RasterImportFailure.Limit);
    }
    private static string Memory(long bytes) => bytes >= 1024L * 1024 * 1024
        ? (bytes / (1024d * 1024 * 1024)).ToString("0.0", CultureInfo.CurrentCulture) + " Gio"
        : (bytes / (1024d * 1024)).ToString("0.0", CultureInfo.CurrentCulture) + " Mio";

    // Context-local injection keeps deterministic UI tests isolated from other workers.
    internal static IDisposable UseBudget(Func<long> provider)
    {
        var previous = BudgetOverride.Value; BudgetOverride.Value = provider;
        return new Scope(() => BudgetOverride.Value = previous);
    }
    private sealed class Scope(Action restore) : IDisposable
    {
        private Action? _restore = restore;
        public void Dispose() => Interlocked.Exchange(ref _restore,null)?.Invoke();
    }
}
