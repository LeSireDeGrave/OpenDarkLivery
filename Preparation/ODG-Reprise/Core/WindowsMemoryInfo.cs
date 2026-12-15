// SPDX-License-Identifier: GPL-3.0-or-later
using System.Runtime.InteropServices;

namespace OpenDarkLivery.Candidate.Core;

internal static class WindowsMemoryInfo
{
    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Size;
        public uint Load;
        public ulong TotalPhysical;
        public ulong AvailablePhysical;
        public ulong TotalPageFile;
        public ulong AvailablePageFile;
        public ulong TotalVirtual;
        public ulong AvailableVirtual;
        public ulong AvailableExtendedVirtual;
    }

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

    internal static (long Capacity, long Available)? Read()
    {
        var status = new MemoryStatus { Size = (uint)Marshal.SizeOf<MemoryStatus>() };
        if (!GlobalMemoryStatusEx(ref status) || status.TotalPhysical is 0 or > long.MaxValue
            || status.AvailablePhysical > status.TotalPhysical) return null;
        // AvailablePageFile is the remaining commit available to this process,
        // not the amount of free disk space on the page-file volume.
        return ((long)status.TotalPhysical, (long)System.Math.Min(status.AvailablePhysical,
            System.Math.Min(status.AvailablePageFile, status.AvailableVirtual)));
    }
}
