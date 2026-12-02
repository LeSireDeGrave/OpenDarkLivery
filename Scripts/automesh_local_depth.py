# SPDX-License-Identifier: GPL-3.0-or-later
"""Local ONNX depth estimation for the AutoMesh worker protocol."""

import argparse
import json
import os
from pathlib import Path
import sys
import time


def main() -> None:
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("request", type=Path)
    cli.add_argument("--packages", type=Path)
    args = cli.parse_args()
    if args.packages:
        sys.path.insert(0, str(args.packages.resolve()))

    import numpy as np
    import onnxruntime as ort
    from PIL import Image

    data = json.loads(args.request.read_text(encoding="utf-8-sig"))
    output = args.request.resolve().parent
    available = ort.get_available_providers()
    preferred = [p for p in ("DmlExecutionProvider", "CoreMLExecutionProvider", "OpenVINOExecutionProvider",
                              "ROCMExecutionProvider", "MIGraphXExecutionProvider", "CUDAExecutionProvider")
                 if p in available]
    chosen = preferred + ["CPUExecutionProvider"] if data["Backend"] == "auto" else ["CPUExecutionProvider"]
    started = time.perf_counter()
    profile = data.get("Profile", False)

    def create(providers):
        opts = ort.SessionOptions()
        opts.intra_op_num_threads = min(os.cpu_count() or 1, 8)
        opts.inter_op_num_threads = 1
        opts.enable_mem_pattern = "DmlExecutionProvider" not in providers
        opts.execution_mode = ort.ExecutionMode.ORT_SEQUENTIAL
        opts.enable_profiling = profile
        opts.profile_file_prefix = str(output / "onnx-profile")
        return ort.InferenceSession(data["Model"], opts, providers=providers)

    try:
        session = create(chosen)
    except Exception as exc:
        if chosen == ["CPUExecutionProvider"]:
            raise
        print(f"Accelerator unavailable: {exc}", file=sys.stderr)
        session = create(["CPUExecutionProvider"])

    config = data.get("Config")
    settings = json.loads(Path(config).read_text(encoding="utf-8-sig")) if config else {}
    size = settings.get("size", {"width": 256, "height": 256})
    mean = np.asarray(settings.get("image_mean", (.485, .456, .406)), dtype=np.float32)
    std = np.asarray(settings.get("image_std", (.229, .224, .225)), dtype=np.float32)
    scale = settings.get("rescale_factor", 1.0 / 255)
    model_input = session.get_inputs()[0]
    dims = model_input.shape
    if len(dims) != 4 or isinstance(dims[1], int) and dims[1] != 3:
        raise ValueError(f"NCHW input required: {dims}")
    views = []
    for view in data["Views"]:
        elapsed = time.perf_counter()
        with Image.open(view["Image"]) as frame:
            original = frame.size
            width, height = size["width"], size["height"]
            if settings.get("keep_aspect_ratio") and not isinstance(dims[2], int) and not isinstance(dims[3], int):
                factor = min((width / original[0], height / original[1]), key=lambda value: abs(1 - value))
                step = settings.get("ensure_multiple_of", 1)
                width, height = (max(step, round(pixels * factor / step) * step) for pixels in original)
            width = dims[3] if isinstance(dims[3], int) else width
            height = dims[2] if isinstance(dims[2], int) else height
            rgb = np.asarray(frame.convert("RGB").resize((width, height), Image.Resampling.BICUBIC), np.float32)
        tensor = ((rgb * np.float32(scale) - mean) / std).transpose(2, 0, 1)[None].copy()
        try:
            depth = session.run(None, {model_input.name: tensor})[0]
        except Exception as exc:
            if session.get_providers() == ["CPUExecutionProvider"]:
                raise
            print(f"Accelerated inference unavailable: {exc}", file=sys.stderr)
            session = create(["CPUExecutionProvider"])
            model_input = session.get_inputs()[0]
            depth = session.run(None, {model_input.name: tensor})[0]
        plane = np.asarray(depth, dtype=np.float32).squeeze()
        if plane.ndim != 2 or not np.isfinite(plane).all() or plane.max() <= plane.min():
            raise ValueError(f"Invalid depth output for view {view['Id']}")
        aligned = np.asarray(Image.fromarray(plane).resize(original, Image.Resampling.BILINEAR), dtype="<f4")
        with (output / f"map-{view['Id']}.bin").open("wb") as stream:
            stream.write(f"{original[0]}&{original[1]}&1&".encode("ascii"))
            aligned.tofile(stream)
        views.append(dict(Id=view["Id"], Seconds=time.perf_counter() - elapsed,
                          Input=[width,height], Minimum=float(aligned.min()), Maximum=float(aligned.max())))
    nodes = {}
    if profile:
        trace = Path(session.end_profiling())
        for event in json.loads(trace.read_text(encoding="utf-8")):
            provider = event.get("args", {}).get("provider")
            if provider:
                nodes[provider] = nodes.get(provider, 0) + 1
        trace.unlink()
    (output / "inference.json").write_text(json.dumps(dict(Providers=session.get_providers(),
        ProviderEvents=nodes, Seconds=time.perf_counter() - started, Views=views), indent=2), encoding="utf-8")


if __name__ == "__main__":
    main()
