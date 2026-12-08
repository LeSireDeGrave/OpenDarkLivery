# SPDX-License-Identifier: GPL-3.0-or-later
"""Run the pinned TRELLIS geometry experiment with locally supplied checkpoints."""

import argparse
from contextlib import contextmanager, nullcontext
import ctypes
import gc
from importlib.machinery import ModuleSpec
import json
import os
from pathlib import Path
import sys
import time
import types


os.environ.update(HF_HUB_OFFLINE="1", TRANSFORMERS_OFFLINE="1", ATTN_BACKEND="sdpa",
                  SPARSE_ATTN_BACKEND="xformers", SPCONV_ALGO="native")


def install_attention_adapter(torch):
    """Provide the two xFormers attention operations used by upstream via PyTorch SDPA."""
    from torch.nn.functional import scaled_dot_product_attention

    def attention(q, k, v, bias=None):
        if bias is None:
            return scaled_dot_product_attention(q.transpose(1, 2), k.transpose(1, 2),
                                                v.transpose(1, 2)).transpose(1, 2)
        q_sizes, kv_sizes = bias
        blocks = zip(q.split(q_sizes, dim=1), k.split(kv_sizes, dim=1), v.split(kv_sizes, dim=1), strict=True)
        return torch.cat([attention(q_block, k_block, v_block) for q_block, k_block, v_block in blocks], dim=1)

    def lengths(query, keys=None):
        return query, query if keys is None else keys

    package = types.ModuleType("xformers")
    package.__spec__ = ModuleSpec("xformers", loader=None, is_package=True)
    ops = types.ModuleType("xformers.ops")
    ops.memory_efficient_attention = attention
    ops.fmha = types.SimpleNamespace(BlockDiagonalMask=types.SimpleNamespace(from_seqlens=lengths))
    package.ops = ops
    sys.modules.update({"xformers": package, "xformers.ops": ops})


def install_tensor_check(torch):
    """Provide the shape-only validation that FlexiCubes imports from Kaolin."""
    def check_tensor(value, shape, throw=True):
        valid = isinstance(value, torch.Tensor) and value.ndim == len(shape) and all(
            expected is None or actual == expected for actual, expected in zip(value.shape, shape)
        )
        if not valid and throw:
            raise ValueError(f"Expected a tensor of shape {shape}.")
        return valid

    testing = types.ModuleType("kaolin.utils.testing")
    testing.check_tensor = check_tensor
    sys.modules[testing.__name__] = testing


def peak_windows_memory():
    if sys.platform != "win32":
        return {}
    class Counters(ctypes.Structure):
        _fields_ = [("length", ctypes.c_ulong), ("faults", ctypes.c_ulong),
                    ("peak_working_set", ctypes.c_size_t), ("working_set", ctypes.c_size_t),
                    ("peak_paged_pool", ctypes.c_size_t), ("paged_pool", ctypes.c_size_t),
                    ("peak_nonpaged_pool", ctypes.c_size_t), ("nonpaged_pool", ctypes.c_size_t),
                    ("commit", ctypes.c_size_t), ("peak_commit", ctypes.c_size_t), ("private_usage", ctypes.c_size_t)]
    counters = Counters()
    counters.length = ctypes.sizeof(counters)
    if not ctypes.windll.psapi.GetProcessMemoryInfo(ctypes.c_void_p(-1), ctypes.byref(counters), counters.length):
        return {}
    return {"peak_working_set_mib": counters.peak_working_set / 2**20, "peak_commit_mib": counters.peak_commit / 2**20}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", type=Path, required=True)
    parser.add_argument("--weights", type=Path, required=True)
    parser.add_argument("--dino", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--steps", type=int, default=25)
    parser.add_argument("--seed", type=int, default=42)
    parser.add_argument("--dino-precision", choices=("float32", "float16"), default="float32")
    parser.add_argument("images", nargs="+", type=Path)
    args = parser.parse_args()
    if args.steps < len(args.images):
        parser.error("Provide at least one step per conditioning view.")

    import numpy as np
    from PIL import Image
    import torch
    import trimesh
    from transformers import Dinov2WithRegistersModel

    if not torch.cuda.is_available():
        raise RuntimeError("The local CUDA device is unavailable.")
    install_attention_adapter(torch)
    install_tensor_check(torch)
    # Upstream imports rembg eagerly. These inputs already have an authored alpha mask.
    # Omitting that package also prevents a segmentation model download.
    sys.modules["rembg"] = types.ModuleType("rembg")
    source = args.source.resolve()
    sys.path.insert(0, str(source))
    # Import the real image pipeline without the sibling text pipeline's eager
    # Open3D import. The namespace still resolves the original sampler modules.
    pipelines = types.ModuleType("trellis.pipelines")
    pipelines.__path__ = [str(source / "trellis" / "pipelines")]
    sys.modules[pipelines.__name__] = pipelines
    from trellis import models
    from trellis.pipelines import samplers
    from trellis.pipelines.trellis_image_to_3d import TrellisImageTo3DPipeline

    config = json.loads((args.weights / "pipeline.json").read_text(encoding="utf-8"))["args"]
    pipe = TrellisImageTo3DPipeline()
    pipe.sparse_structure_sampler = getattr(samplers, config["sparse_structure_sampler"]["name"])(
        **config["sparse_structure_sampler"]["args"])
    pipe.slat_sampler = getattr(samplers, config["slat_sampler"]["name"])(**config["slat_sampler"]["args"])
    pipe.slat_sampler_params = config["slat_sampler"]["params"]
    pipe.slat_normalization = config["slat_normalization"]
    timings = {}
    torch.manual_seed(args.seed)

    @contextmanager
    def stage(name):
        torch.cuda.synchronize()
        torch.cuda.empty_cache()
        torch.cuda.reset_peak_memory_stats()
        start = time.perf_counter()
        print(name, flush=True)
        yield
        torch.cuda.synchronize()
        timings[name] = {
            "seconds": time.perf_counter() - start,
            "cuda_peak_allocated_mib": torch.cuda.max_memory_allocated() / 2**20,
            "cuda_peak_reserved_mib": torch.cuda.max_memory_reserved() / 2**20,
        }
        print(timings[name], flush=True)

    def load(name):
        path = args.weights / config["models"][name]
        if not path.with_suffix(".json").is_file() or not path.with_suffix(".safetensors").is_file():
            raise FileNotFoundError(path)
        return models.from_pretrained(str(path)).eval().cuda()

    def conditioning(batches):
        return {"cond": batches, "neg_cond": torch.zeros_like(batches[:1])}

    def multi(sampler_name):
        if len(args.images) == 1:
            return nullcontext()
        return pipe.inject_sampler_multi_image(sampler_name, len(args.images), args.steps, "stochastic")

    with torch.inference_mode():
        with stage("dinov2"):
            precision = getattr(torch, args.dino_precision)
            dino = Dinov2WithRegistersModel.from_pretrained(args.dino, local_files_only=True,
                                                          use_safetensors=True, dtype=precision).eval().cuda()
            tokens = []
            means = torch.tensor([.485, .456, .406], device="cuda")[:, None, None]
            deviations = torch.tensor([.229, .224, .225], device="cuda")[:, None, None]
            for path in args.images:
                with Image.open(path) as image:
                    if image.mode != "RGBA" or image.getchannel("A").getextrema() != (0, 255):
                        raise ValueError(f"{path} requires transparent background and opaque foreground.")
                    pixels = torch.from_numpy(np.array(pipe.preprocess_image(image))).to("cuda").permute(2, 0, 1)
                normalized = ((pixels / 255.0 - means) / deviations).to(precision).unsqueeze(0)
                features = dino(pixel_values=normalized, output_hidden_states=True).hidden_states[-1].float()
                tokens.append(torch.nn.functional.layer_norm(features, features.shape[-1:]))
            cond = conditioning(torch.cat(tokens))
            del dino, tokens
        gc.collect()

        with stage("sparse_flow"):
            flow = load("sparse_structure_flow_model")
            res = flow.resolution
            noise = torch.randn((1, flow.in_channels, res, res, res), device="cuda")
            with multi("sparse_structure_sampler"):
                occupancy = pipe.sparse_structure_sampler.sample(
                    flow, noise, **cond, **(config["sparse_structure_sampler"]["params"] | {"steps": args.steps})
                ).samples
            del flow, noise
        gc.collect()

        with stage("sparse_decode"):
            decoder = load("sparse_structure_decoder")
            coords = torch.argwhere(decoder(occupancy) > 0)[:, [0, 2, 3, 4]].int()
            del decoder, occupancy
            if not len(coords):
                raise RuntimeError("TRELLIS returned an empty occupancy grid.")
        gc.collect()

        with stage("slat_flow"):
            flow = load("slat_flow_model")
            pipe.models = {"slat_flow_model": flow}
            with multi("slat_sampler"):
                latent = pipe.sample_slat(cond, coords, {"steps": args.steps})
            del flow, cond, coords
            pipe.models.clear()
        gc.collect()

        with stage("mesh_decode"):
            decoder = load("slat_decoder_mesh")
            mesh = decoder(latent)[0]
            if not mesh.success:
                raise RuntimeError("TRELLIS returned an empty mesh.")
            # Convert TRELLIS Z-up coordinates to glTF Y-up, as upstream's export does.
            vertices = mesh.vertices.detach().float().cpu().numpy()[:, [0, 2, 1]]
            vertices[:, 2] *= -1
            faces = mesh.faces.detach().cpu().numpy()
            del mesh, decoder, latent

    result = trimesh.Trimesh(vertices=vertices, faces=faces, process=False)
    args.output.parent.mkdir(parents=True, exist_ok=True)
    result.export(args.output)
    args.output.with_suffix(".json").write_text(json.dumps({
        "torch": torch.__version__, "cuda": torch.version.cuda, "gpu": torch.cuda.get_device_name(),
        "seed": args.seed, "steps_per_flow": args.steps, "dino_precision": args.dino_precision,
        "inputs": [str(path) for path in args.images],
        "vertices": len(vertices), "triangles": len(faces), "stages": timings,
        "process_memory": peak_windows_memory(),
        "native_bounds": result.bounds.tolist(),
    }, indent=2), encoding="utf-8")


if __name__ == "__main__":
    main()
