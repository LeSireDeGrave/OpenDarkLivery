# SPDX-License-Identifier: GPL-3.0-or-later
"""Local Open3D worker for AutoMesh. Geometry uses the COLMAP world frame."""

import argparse
import sys
from pathlib import Path


def peak_resident_bytes() -> int:
    if sys.platform != "win32":
        import resource

        peak = resource.getrusage(resource.RUSAGE_SELF).ru_maxrss
        return peak if sys.platform == "darwin" else peak * 1024

    import ctypes
    from ctypes import wintypes

    class ProcessMemory(ctypes.Structure):
        _fields_ = [
            ("cb", wintypes.DWORD),
            ("PageFaultCount", wintypes.DWORD),
            *[(name, ctypes.c_size_t) for name in (
                "PeakWorkingSetSize", "WorkingSetSize", "QuotaPeakPagedPoolUsage", "QuotaPagedPoolUsage",
                "QuotaPeakNonPagedPoolUsage", "QuotaNonPagedPoolUsage", "PagefileUsage", "PeakPagefileUsage"
            )],
        ]

    current = ctypes.windll.kernel32.GetCurrentProcess
    current.restype = wintypes.HANDLE
    snapshot = ctypes.windll.psapi.GetProcessMemoryInfo
    snapshot.argtypes = [wintypes.HANDLE, ctypes.POINTER(ProcessMemory), wintypes.DWORD]
    snapshot.restype = wintypes.BOOL
    counters = ProcessMemory()
    counters.cb = ctypes.sizeof(counters)
    return counters.PeakWorkingSetSize if snapshot(current(), ctypes.byref(counters), counters.cb) else 0


def pivot(source: Path, destination: Path, metres_per_unit: float) -> None:
    import numpy as np
    import open3d as o3d

    cloud = o3d.io.read_point_cloud(str(source))
    cloud = cloud.remove_non_finite_points()
    if not cloud.has_normals() or len(cloud.points) < 3:
        raise ValueError("An oriented multiview point cloud is required.")
    normals = np.asarray(cloud.normals)
    if not np.all(np.isfinite(normals)):
        cloud = cloud.select_by_index(np.flatnonzero(np.isfinite(normals).all(axis=1)).tolist())
    cloud = cloud.voxel_down_sample(0.004 / metres_per_unit)
    cloud.normalize_normals()
    distances = np.asarray(cloud.compute_nearest_neighbor_distance())
    spacing = float(np.median(distances[distances > 0]))
    if not np.isfinite(spacing) or spacing <= 0:
        raise ValueError("The sampling interval of the oriented cloud is undefined.")
    mesh = o3d.geometry.TriangleMesh.create_from_point_cloud_ball_pivoting(
        cloud, o3d.utility.DoubleVector([spacing * 1.65, spacing * 2.55, spacing * 3.8])
    )
    mesh.remove_duplicated_triangles()
    mesh.remove_degenerate_triangles()
    mesh.remove_non_manifold_edges()
    mesh.remove_unreferenced_vertices()
    if not mesh.has_triangles() or not o3d.io.write_triangle_mesh(str(destination), mesh):
        raise RuntimeError("Ball Pivoting did not produce a readable surface.")
    print(f"{len(cloud.points)} points, {len(mesh.triangles)} triangles, spacing {spacing * metres_per_unit:.5f} m")
    print(f"ODL_PEAK_RSS={peak_resident_bytes()}")


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("method", choices=("pivot",))
    cli.add_argument("source", type=Path)
    cli.add_argument("destination", type=Path)
    cli.add_argument("metres_per_unit", type=float)
    args = cli.parse_args()
    pivot(args.source, args.destination, args.metres_per_unit)
