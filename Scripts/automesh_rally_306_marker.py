# SPDX-License-Identifier: GPL-3.0-or-later
"""Prepare and check a one-frame ArUco Body livery for local Rally capture."""

import argparse
import io
import json
import struct
from collections import Counter
from pathlib import Path
from zipfile import ZIP_DEFLATED, ZipFile

import cv2
import numpy as np
from PIL import Image

from automesh_rally_306_panels import ATLAS_SIZE, sha256


LIVERIES = {
    'Peugeot306IIMaxi_Body.png': ('Peugeot306IIMaxiKitCar', 'ODL-Mire-Body-306'),
    'SkodaFabiaRSRally2_Body.png': ('SkodaFabiaRSRally2', 'ODL-Mire-Body-Fabia'),
}
GRID = 16
CELL = ATLAS_SIZE // GRID
MARKER = 144
MARGIN = (CELL - MARKER) // 2


def addresses():
    result = {}
    for ident in range(GRID**2):
        x, y = ident % GRID * CELL + MARGIN, ident // GRID * CELL + MARGIN
        right, bottom = x + MARKER - 1, y + MARKER - 1
        result[ident] = [[x, y], [right, y], [right, bottom], [x, bottom]]
    return result


def decode(detector, atlas_corners, raster):
    corners, ids, _ = detector.detectMarkers(raster)
    ids = ids.ravel().tolist() if ids is not None else []
    occurrences = Counter(ids)
    ambiguous = sorted(ident for ident, count in occurrences.items() if count > 1)
    unique = {ident: samples.reshape(4, 2) for ident, samples in zip(ids, corners)
              if ident in atlas_corners and occurrences[ident] == 1}
    return unique, ambiguous


def triangulate_views(views, calibration):
    """Triangulate common atlas corners using independently calibrated metric cameras."""
    if calibration['unit'] != 'm':
        raise ValueError('Provide the cameras in the metric vehicle coordinate system')
    matrices = {}
    observations = {}
    for view in views:
        camera = calibration['views'].get(view['name'])
        if camera is None:
            raise ValueError(f"No calibration for {view['name']}")
        pose = np.asarray(camera['projection'], dtype=float)
        if pose.shape != (3, 4) or not np.isfinite(pose).all() or np.linalg.matrix_rank(pose[:, :3]) != 3:
            raise ValueError(f"Invalid pinhole camera for {view['name']}")
        centre = np.linalg.solve(pose[:, :3], -pose[:, 3])
        matrices[view['name']] = (pose, centre, bool(camera.get('holdout')))
        for tag, match in view['tags'].items():
            for corner, (xy, uv) in enumerate(zip(match['image_corners_px'], match['atlas_corners_px'])):
                observations.setdefault((tag, corner), []).append((view['name'], np.asarray(xy), uv))

    landmarks = []
    rejected = 0
    for (tag, corner), readings in sorted(observations.items()):
        training = [(matrices[name], xy) for name, xy, _ in readings if not matrices[name][2]]
        if len(training) < 2:
            continue
        rows = np.vstack([xy[:, None]*pose[2] - pose[:2] for (pose, _, _), xy in training])
        row_norms = np.linalg.norm(rows[:, :3], axis=1)
        if np.any(row_norms < 1e-10):
            rejected += 1
            continue
        point = np.linalg.svd(rows / row_norms[:, None], full_matrices=False)[2][-1]
        if abs(point[3]) < 1e-10:
            rejected += 1
            continue
        point /= point[3]
        rays = point[:3] - np.stack([centre for (_, centre, _), _ in training])
        ray_lengths = np.linalg.norm(rays, axis=1)
        if np.any(ray_lengths < 1e-8):
            rejected += 1
            continue
        rays /= ray_lengths[:, None]
        if np.min(np.abs(rays @ rays.T)) > np.cos(np.deg2rad(3)):
            rejected += 1
            continue

        residuals = []
        holdout = []
        for name, xy, _ in readings:
            pose, _, control = matrices[name]
            pixel = pose @ point
            error = float(np.linalg.norm(pixel[:2] / pixel[2] - xy)) if pixel[2] > 0 else None
            (holdout if control else residuals).append(error)
        if any(error is None or error > 2.5 for error in residuals):
            rejected += 1
            continue
        landmarks.append(dict(tag=tag, corner=corner, atlas_px=readings[0][2], xyz_m=point[:3].tolist(),
                              fitting_views=len(residuals), training_max_px=max(residuals), holdout_errors_px=holdout))
    return dict(landmarks=landmarks, rejected=rejected, calibration_source=calibration.get('source'))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('body', type=Path, help='Official Rally Body template')
    parser.add_argument('output', type=Path)
    parser.add_argument('--capture', type=Path, nargs='+', help='Decode PNG captures instead of preparing the livery')
    parser.add_argument('--cameras', type=Path, help='JSON pinhole projections for the original PNGs')
    args = parser.parse_args()
    if args.cameras and not args.capture:
        parser.error('--cameras requires --capture')
    try:
        vehicle, folder = LIVERIES[args.body.name]
    except KeyError:
        parser.error('Use the official Peugeot 306 or Skoda Fabia RS Rally2 Body file')
    with Image.open(args.body) as template:
        if template.size != (ATLAS_SIZE, ATLAS_SIZE):
            raise ValueError('The official Body atlas must be 4096 × 4096')

    dictionary = cv2.aruco.getPredefinedDictionary(cv2.aruco.DICT_5X5_1000)
    detector = cv2.aruco.ArucoDetector(dictionary)
    atlas_corners = addresses()
    args.output.mkdir(parents=True, exist_ok=True)
    if args.capture:
        views = []
        for path in args.capture:
            with Image.open(path) as capture:
                unique, ambiguous = decode(detector, atlas_corners, np.asarray(capture.convert('L')))
                views.append({'name': path.name, 'image_px': capture.size, 'ambiguous_ids': ambiguous,
                              'tags': {ident: {'image_corners_px': samples.tolist(),
                                               'atlas_corners_px': atlas_corners[ident]}
                                       for ident, samples in sorted(unique.items())}})
        report = {'body_template_sha256': sha256(args.body), 'views': views}
        if args.cameras:
            calibration = json.loads(args.cameras.read_text(encoding='utf-8'))
            report['triangulation'] = triangulate_views(views, calibration)
        (args.output / 'captures-rally-correspondances.json').write_text(
            json.dumps(report, indent=2) + '\n', encoding='utf-8')
        for view in views:
            print(f"{view['name']} : {len(view['tags'])} codes uniques, {len(view['ambiguous_ids'])} codes ambigus.")
        return

    raster = np.full((ATLAS_SIZE, ATLAS_SIZE), 234, np.uint8)
    for ident, corners in atlas_corners.items():
        x, y = corners[0]
        raster[y:y + MARKER, x:x + MARKER] = cv2.aruco.generateImageMarker(dictionary, ident, MARKER)

    body = io.BytesIO()
    Image.fromarray(raster).convert('RGBA').save(body, format='DDS', pixel_format='DXT5')
    data = body.getvalue()
    height, width, _, _, mip_count = struct.unpack_from('<5I', data, 12)
    if data[84:88] != b'DXT5' or (height, width) != (ATLAS_SIZE, ATLAS_SIZE) or mip_count > 1:
        raise ValueError('Unexpected Rally Body DDS header')
    with Image.open(io.BytesIO(data)) as image:
        detected, ambiguous = decode(detector, atlas_corners, np.asarray(image.convert('L')))
    if detected.keys() != atlas_corners.keys() or ambiguous:
        raise ValueError('The encoded DDS did not round-trip all marker codes exactly once')
    error = max(np.linalg.norm(detected[ident] - atlas_corners[ident], axis=1).max() for ident in atlas_corners)
    if error > 1:
        raise ValueError(f'Marker addresses moved by {error:.2f} px in the decoded DDS')

    icon = io.BytesIO()
    first = raster[:CELL, :CELL]
    Image.fromarray(first).resize((48, 48), Image.Resampling.NEAREST).save(icon, format='PNG')
    archive_path = args.output / f'{folder}.zip'
    with ZipFile(archive_path, 'w', compression=ZIP_DEFLATED) as archive:
        archive.writestr(f'{folder}/body_livery_albedo.dds', data)
        archive.writestr(f'{folder}/icon.png', icon.getvalue())
        archive.writestr(f'{folder}/livery.json', json.dumps({'UseStickers': False}))
    report = {'vehicle_folder': vehicle, 'livery_folder': folder,
              'body_template_sha256': sha256(args.body), 'dictionary': 'DICT_5X5_1000',
              'atlas_px': [ATLAS_SIZE, ATLAS_SIZE], 'markers_decoded_after_bc3': len(detected),
              'max_decoded_corner_error_px': float(error), 'marker_corners_px_top_left_origin': atlas_corners}
    (args.output / 'mire-rally-mesures.json').write_text(json.dumps(report, indent=2) + '\n', encoding='utf-8')
    print(f'{len(detected)} codes décodés après compression BC3. Archive locale de {archive_path.stat().st_size} octets.')


if __name__ == '__main__':
    main()
