# SPDX-License-Identifier: GPL-3.0-or-later
"""Run the pinned TripoSR model on opaque or alpha-masked reference renders."""
import argparse
import sys
import time
import types
from pathlib import Path
from unittest.mock import patch

import numpy as np
import torch
from omegaconf import OmegaConf
from PIL import Image
from skimage.measure import marching_cubes


def cpu_marching_cubes(volume, level):
    vertices, faces, _, _ = marching_cubes(volume.detach().cpu().numpy(), level=level, allow_degenerate=False)
    # torchmcubes returns Z,Y,X and TripoSR restores X,Y,Z after the call.
    return torch.from_numpy(vertices[:, ::-1].copy()), torch.from_numpy(faces.copy().astype(np.int64))


def main(args):
    sys.path.insert(0, str(args.source.resolve()))
    try:
        import torchmcubes
    except ImportError:
        module = types.ModuleType("torchmcubes")
        module.marching_cubes = cpu_marching_cubes
        sys.modules["torchmcubes"] = module
    from tsr.system import TSR
    from tsr.utils import resize_foreground, to_gradio_3d_orientation

    torch.manual_seed(48603)
    torch.set_num_threads(args.threads)
    config = OmegaConf.load(args.weights / "config.yaml")
    OmegaConf.resolve(config)
    with patch("tsr.models.tokenizers.image.hf_hub_download",
               return_value=str((args.dino_config / "config.json").resolve())):
        model = TSR(config)
    model.load_state_dict(torch.load(args.weights / "model.ckpt", map_location="cpu", weights_only=True))
    model.renderer.set_chunk_size(8192)
    model.eval().to(args.device)
    for folder in args.inputs:
        started = time.monotonic()
        with Image.open(folder / "entree.png") as original:
            image = resize_foreground(original.convert("RGBA"), .85)
        rgba = np.asarray(image).astype(np.float32) / 255
        alpha = rgba[:, :, 3:4]
        rgb = Image.fromarray((255 * (rgba[:, :, :3] * alpha + .5 * (1 - alpha))).astype(np.uint8))
        with torch.inference_mode():
            codes = model([rgb], device=args.device)
            (mesh,) = model.extract_mesh(codes, True, resolution=args.resolution)
        mesh.fix_normals()
        to_gradio_3d_orientation(mesh).export(folder / "TripoSR.glb")
        print(f"{folder.name}: {len(mesh.vertices)} vertices, {len(mesh.faces)} triangles, {time.monotonic() - started:.2f} s", flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", type=Path, required=True)
    parser.add_argument("--weights", type=Path, required=True)
    parser.add_argument("--dino-config", type=Path, required=True)
    parser.add_argument("--device", default="cpu")
    parser.add_argument("--resolution", type=int, default=192)
    parser.add_argument("--threads", type=int, default=6)
    parser.add_argument("inputs", type=Path, nargs="+")
    main(parser.parse_args())
