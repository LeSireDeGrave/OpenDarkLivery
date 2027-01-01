# SPDX-License-Identifier: GPL-3.0-or-later
"""Fit and inspect the Rally Peugeot panels described in ODL's offline library."""

import argparse
import json
from dataclasses import dataclass
from pathlib import Path

import cv2
import numpy as np
import trimesh
from PIL import Image
from scipy.spatial import Delaunay

from automesh_rally_306_panels import ATLAS_SIZE, STEPS, atlas_patch, overlap, sha256, triangles


VEHICLE = 'peugeot-306-maxi-kit-car-1997'
FABIA = 'skoda-fabia-rs-rally2-2022'
KNOWLEDGE = Path(__file__).resolve().parents[1] / 'Preparation/ODG-Reprise/Resources/VehicleKnowledge.json'


def chart(contours, parents, panel):
    seed = tuple(panel['seed'])
    outer, = (i for i in np.flatnonzero(parents < 0) if cv2.contourArea(contours[i]) > 4000
              and cv2.pointPolygonTest(contours[i], seed, False) > 0)
    openings = []
    for seed in panel.get('openingSeeds', []):
        opening, = (i for i in np.flatnonzero(parents == outer)
                    if cv2.pointPolygonTest(contours[i], tuple(seed), False) > 0)
        openings.append(contours[opening])
    return contours[outer], openings


def chart_for(mask, contours, parents, panel):
    if 'outlineBounds' not in panel:
        return chart(contours, parents, panel)
    x0, y0, x1, y1 = panel['outlineBounds']
    clipped, hierarchy = cv2.findContours(mask[y0:y1+1, x0:x1+1].copy(), cv2.RETR_TREE, cv2.CHAIN_APPROX_NONE,
                                         offset=(x0, y0))
    return chart(clipped, hierarchy[0, :, 3], panel)


def trim(contour, openings):
    """Triangulate panel domains in the source UV plane, including selected air/glass openings."""
    origin = np.min(contour[:, 0], axis=0)
    size = np.max(contour[:, 0], axis=0) - origin
    bounds = (int(size[1]) + 3, int(size[0]) + 3)
    mask = np.zeros(bounds, np.uint8)
    cv2.fillPoly(mask, [contour - origin + 1], 1)
    cv2.fillPoly(mask, [hole - origin + 1 for hole in openings], 0)

    def boundary(ring):
        points = cv2.approxPolyDP(ring, 1.8, True)[:, 0]
        result = []
        for a, b in zip(points, np.roll(points, -1, axis=0)):
            count = max(1, int(np.ceil(np.linalg.norm(b - a) / 26)))
            result.extend(a + t * (b - a) for t in np.arange(count) / count)
        return np.asarray(result)

    u, v = np.meshgrid(np.arange(14, size[0], 24), np.arange(14, size[1], 24))
    interior = np.column_stack((u.ravel(), v.ravel()))
    interior = interior[mask[interior[:, 1]+1, interior[:, 0]+1] != 0] + origin
    points = np.unique(np.vstack([interior, boundary(contour), *map(boundary, openings)]), axis=0)
    faces = Delaunay(points).simplices
    coordinates = points[faces]
    ab = coordinates[:, 1] - coordinates[:, 0]
    ac = coordinates[:, 2] - coordinates[:, 0]
    bc = coordinates[:, 2] - coordinates[:, 1]
    longest = np.maximum.reduce([np.linalg.norm(edge, axis=1) for edge in (ab, ac, bc)])
    altitude = (ab[:, 0] * ac[:, 1] - ab[:, 1] * ac[:, 0]) / longest
    samples = [coordinates.mean(axis=1)]
    for a, b in ((0, 1), (1, 2), (2, 0)):
        samples.append((coordinates[:, a] + coordinates[:, b]) / 2)
    # A two-pixel tolerance absorbs rasterization at approximated boundaries.
    tolerant = cv2.dilate(mask, np.ones((5, 5), np.uint8))
    inside = altitude >= .35
    for sample in samples:
        x, y = np.rint(sample - origin + 1).astype(int).T
        inside &= tolerant[y, x] != 0
    faces = faces[inside]
    chosen, indices = np.unique(faces, return_inverse=True)
    points = points[chosen]
    faces = indices.reshape(-1, 3)
    rendered = np.zeros_like(mask)
    for face in np.rint(points[faces] - origin + 1).astype(np.int32):
        cv2.fillConvexPoly(rendered, face, 1)
    iou = np.count_nonzero(mask & rendered) / np.count_nonzero(mask | rendered)
    return points, faces, (points - origin) / size, iou


def basis(t):
    t = np.asarray(t)
    s = 1 - t
    return (np.stack((s**3, 3*t*s**2, 3*t**2*s, t**3), -1),
            np.stack((-3*s**2, 3*s**2-6*t*s, 6*t*s-3*t**2, 3*t**2), -1),
            np.stack((6*s, 6*t-12*s, 6*s-12*t, 6*t), -1))


def controls(function):
    nodes = np.linspace(0, 1, 4)
    matrix = np.linalg.inv(basis(nodes)[0])
    u, v = np.meshgrid(nodes, nodes)
    samples = function(u, v)
    return np.einsum('rv,vux,cu->rcx', matrix, samples, matrix)


def evaluate(net, addresses):
    u, v = addresses.T
    b, du, duu = basis(u)
    c, dv, dvv = basis(v)

    def field(a, b):
        return np.einsum('nr,rcd,nc->nd', a, net, b)

    position = field(c, b)
    pu, pv = field(c, du), field(dv, b)
    cross = np.cross(pu, pv)
    area = np.linalg.norm(cross, axis=1)
    if np.any(area <= 1e-8):
        raise ValueError('Singular surface differential')
    normal = cross / area[:, None]

    def product(a, b):
        return np.einsum('ij,ij->i', a, b)

    e, f, g = product(pu, pu), product(pu, pv), product(pv, pv)
    l, m, n = (product(normal, d) for d in (field(c, duu), field(dv, du), field(dvv, b)))
    mean = (g*l - 2*f*m + e*n)/(2*area**2)
    gaussian = (l*n - m*m)/area**2
    split = np.sqrt(np.maximum(0, mean**2 - gaussian))
    largest_eigenvalue = (e + g + np.hypot(e - g, 2*f)) / 2
    return position, normal, np.column_stack((mean - split, mean + split)), largest_eigenvalue / area


def section_surface(panel, sections):
    front, rear = (sections[key] for key in panel['sections'])

    def edge(station, x):
        return np.stack((station['width'] * x / 2, station['height'] - station['camber'] * x*x,
                         station['z'] - station['sweep'] * x*x), -1)

    def surface(u, v):
        x = 2*v - 1
        xyz = (1-u[..., None])*edge(front, x) + u[..., None]*edge(rear, x)
        xyz[..., 1] += panel['crown']*4*u*(1-u)*(1-.75*x*x)
        return xyz

    return surface


def placement_surface(placement):
    a, b, c, d = np.asarray(placement['corners'])
    bulge = np.asarray(placement['bulge'])

    def surface(u, v):
        u, v = u[..., None], v[..., None]
        low = (1-u)*a + u*b
        high = (1-u)*d + u*c
        return (1-v)*low + v*high + 16*u*(1-u)*v*(1-v)*bulge

    return surface


@dataclass(frozen=True)
class PanelDomain:
    panel: dict
    boundary: np.ndarray
    parameters: np.ndarray
    uv: np.ndarray
    faces: np.ndarray
    net: np.ndarray
    overlap: float
    openings: int


def panel_domain(panel, contour, openings, sections):
    if 'corners' in panel and 'sections' in panel:
        u, v = np.meshgrid(np.linspace(0, 1, STEPS+1), np.linspace(0, 1, STEPS+1))
        raster_uv = atlas_patch(contour[:, 0], panel['corners'], u, v).reshape(-1, 2)
        parameters = np.column_stack((u.ravel(), v.ravel()))
        faces = triangles()
        iou = overlap(contour[:, 0], raster_uv.reshape(STEPS+1, STEPS+1, 2))
        net = controls(section_surface(panel, sections))
        boundary = np.vstack((parameters[:STEPS+1], parameters[2*STEPS+1::STEPS+1],
                              parameters[-2:-STEPS-2:-1], parameters[-2*(STEPS+1):0:-(STEPS+1)]))
    else:
        raster_uv, faces, parameters, iou = trim(contour, openings)
        geometry = section_surface(panel, sections) if 'sections' in panel else placement_surface(panel['placement'])
        net = controls(geometry)
        outline = contour[:, 0]
        boundary = (outline - outline.min(axis=0)) / np.ptp(outline, axis=0)
    return PanelDomain(panel, boundary, parameters, raster_uv / ATLAS_SIZE, faces, net, iou, len(openings))


def surface_mesh(domain, fitted=None):
    panel = domain.panel
    xyz, normals, curvatures, aspect = (evaluate(domain.net, domain.parameters) if fitted is None
                                       else fitted.evaluate(panel['id'], domain.parameters))
    faces = domain.faces
    normal = normals.mean(axis=0)
    centre = xyz.mean(axis=0)
    wanted = np.array([-.8 if panel['id'].endswith('-g') else .8 if panel['id'].endswith('-d') else 0,
                       .85 if 'sections' in panel or panel['id'] in ('aileron', 'baie-avant') else 0,
                       1 if centre[2] > 1.3 else -1 if centre[2] < -1.15 else 0])
    if normal @ wanted < 0:
        normals *= -1
        curvatures = -curvatures[:, ::-1]
    a, b, c = xyz[faces].transpose(1, 0, 2)
    cross = np.cross(b-a, c-a)
    agreement = np.einsum('ij,ij->i', cross, normals[faces[:, 0]])
    faces = faces.copy()
    faces[agreement < 0] = faces[agreement < 0][:, [0, 2, 1]]
    if np.min(np.linalg.norm(cross, axis=1)) <= 1e-12:
        raise ValueError(f"{panel['id']}: degenerate physical triangle")

    uv = domain.uv
    ua, ub, uc = uv[faces].transpose(1, 0, 2)
    uv_determinant = (ub[:, 0]-ua[:, 0])*(uc[:, 1]-ua[:, 1]) - (ub[:, 1]-ua[:, 1])*(uc[:, 0]-ua[:, 0])
    uv_area = np.abs(uv_determinant)
    if np.min(uv_area) <= 1e-13 or len(np.unique(np.sign(uv_determinant))) != 1:
        raise ValueError(f"{panel['id']}: folded or degenerate atlas triangle")
    metric_density = np.linalg.norm(cross, axis=1) / (uv_area * ATLAS_SIZE**2)
    max_curvature = np.max(np.abs(curvatures))
    report = dict(panel=panel['id'], material=panel['atlas'], triangles=len(faces), uv_overlap=domain.overlap,
                  trimmed_openings=domain.openings, geometric_status='Estimated', initial_controls_m=domain.net.tolist(),
                  principal_curvature_p05_min_per_m=float(np.percentile(curvatures[:, 0], 5)),
                  principal_curvature_p95_max_per_m=float(np.percentile(curvatures[:, 1], 95)),
                  minimum_radius_m=float(1/max_curvature) if max_curvature > 1e-10 else None,
                  xyz_parameter_aspect_p95=float(np.percentile(aspect, 95)),
                  physical_area_per_uv_pixel_p05_p95_m2=np.percentile(metric_density, [5, 95]).tolist())
    return xyz, faces, uv, normals, report


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('templates', type=Path)
    parser.add_argument('output', type=Path)
    parser.add_argument('--vehicle', choices=(VEHICLE, FABIA), default=VEHICLE)
    parser.add_argument('--continuity', action='store_true', help='Jointly fit adjacent Peugeot surfaces')
    parser.add_argument('--baseline', type=Path, help='Verify exact UV and triangle topology against this prototype GLB')
    parser.add_argument('--observations', type=Path, help='Triangulated Rally marker coordinates bound to the Body atlas')
    args = parser.parse_args()
    if args.observations and not args.continuity:
        parser.error('--observations requires --continuity')
    library = json.loads(KNOWLEDGE.read_text(encoding='utf-8'))
    record = next(item for item in library['vehicles'] if item['vehicle'] == args.vehicle)
    prefix = 'peugeot-306' if args.vehicle == VEHICLE else 'skoda-fabia'
    sections = {section['id']: section for section in record['sections']}
    scene = trimesh.Scene()
    reports = []
    expected_uv = {}
    sources = {}
    domains = {}
    materials = {}
    for atlas in record['atlases']:
        path = args.templates / atlas['file']
        digest = sha256(path)
        if digest.lower() != atlas['fileSha256'].lower():
            raise ValueError(f'Unexpected official atlas fingerprint: {path}')
        sources[atlas['id']] = digest
        with Image.open(path) as image:
            mask = (np.asarray(image.convert('L')) > 20).astype(np.uint8)
        contours, hierarchy = cv2.findContours(mask, cv2.RETR_TREE, cv2.CHAIN_APPROX_NONE)
        color = [209, 214, 218, 255] if atlas['id'] == 'Body' else [38, 73, 87, 255]
        material = trimesh.visual.material.PBRMaterial(name=atlas['id'], baseColorFactor=color,
                                                        roughnessFactor=.45, doubleSided=False)
        materials[atlas['id']] = material
        for panel in (p for p in record['panels'] if p['atlas'] == atlas['id']):
            contour, openings = chart_for(mask, contours, hierarchy[0, :, 3], panel)
            domains[panel['id']] = panel_domain(panel, contour, openings, sections)

    dims = {value['id']: value.get('value') for value in record['dimensions']}
    fitted = None
    if args.continuity:
        from automesh_rally_306_continuity import fit_body, fit_fabia
        observations = None
        if args.observations:
            observations = json.loads(args.observations.read_text(encoding='utf-8'))
            if observations['body_template_sha256'].lower() != sources['Body'].lower():
                raise ValueError('The marker observations target another Body atlas')
        fitter = fit_body if args.vehicle == VEHICLE else fit_fabia
        fitted = fitter(domains, record, dims, basis, evaluate, observations)
    for domain in domains.values():
        panel = domain.panel
        xyz, faces, uv, normals, report = surface_mesh(domain, fitted)
        texcoords = uv.copy()
        texcoords[:, 1] = 1 - texcoords[:, 1]
        expected_uv[panel['id']] = texcoords
        mesh = trimesh.Trimesh(xyz, faces, vertex_normals=normals,
                               visual=trimesh.visual.texture.TextureVisuals(uv=texcoords, material=materials[panel['atlas']]),
                               process=False)
        scene.add_geometry(mesh, node_name=panel['id'], geom_name=panel['id'])
        reports.append(report)

    grid_u, grid_v = np.meshgrid(np.linspace(0, 1, 13), np.linspace(0, 1, 13))
    for panel in record.get('auxiliaryPanels', []):
        parameters = np.column_stack((grid_u.ravel(), grid_v.ravel()))
        net = controls(placement_surface(panel['placement']))
        xyz, _, _, _ = evaluate(net, parameters)
        mesh = trimesh.Trimesh(xyz, triangles(12), process=False)
        colors = {'OptiquesAvant': [182, 199, 205, 255], 'FeuxArriere': [160, 43, 42, 255],
                  'Grilles': [38, 42, 47, 255], 'Supports': [143, 148, 153, 255]}
        mesh.visual.face_colors = colors[panel['material']]
        scene.add_geometry(mesh, node_name=panel['id'], geom_name=panel['id'])
    radius = dims['prototypeWheelRadius'] / 1000
    for centre in record['landmarks']:
        if not centre['id'].endswith('-wheel-center'):
            continue
        x, _, z = centre['xyz']
        transform = trimesh.transformations.rotation_matrix(np.pi/2, [0, 1, 0])
        transform[:3, 3] = [x, radius, z]
        tyre = trimesh.creation.cylinder(radius=radius, height=.205, sections=64, transform=transform)
        tyre.visual.face_colors = [44, 44, 44, 255]
        scene.add_geometry(tyre, geom_name=centre['id'], node_name=centre['id'])

    args.output.mkdir(parents=True, exist_ok=True)
    import io
    blob = trimesh.exchange.gltf.export_glb(scene, include_normals=True)
    restored = trimesh.load(io.BytesIO(blob), file_type='glb', force='scene', process=False)
    for key, original in expected_uv.items():
        if not np.allclose(restored.geometry[key].visual.uv, original, rtol=0, atol=6e-8):
            raise ValueError(f'UV changed during GLB serialization: {key}')
    if args.baseline:
        baseline = trimesh.load(args.baseline, force='scene', process=False)
        if baseline.geometry.keys() != restored.geometry.keys():
            raise ValueError('Panel inventory changed')
        for key, geometry in restored.geometry.items():
            previous = baseline.geometry[key]
            if not np.array_equal(geometry.faces, previous.faces) or geometry.vertices.shape != previous.vertices.shape:
                raise ValueError(f'Mesh topology changed: {key}')
            if key in expected_uv and not np.array_equal(geometry.visual.uv, previous.visual.uv):
                raise ValueError(f'Official UV coordinates changed: {key}')
    # These are positional checks at the central riveted/glazed interfaces.
    # The remaining edges include actual panel gaps and unknown correspondences.
    seams = {}
    for joint in record['joints']:
        edges = (joint['firstEdge'], joint['secondEdge'])
        if edges != ('U1', 'U0'):
            continue
        address = np.linspace(0, 1, 33)
        def edge(panel, u):
            name = joint[panel]
            samples = np.column_stack((np.full(33, u), address))
            return (evaluate(domains[name].net, samples) if fitted is None else fitted.evaluate(name, samples))[0]

        first = edge('first', 1)
        second = edge('second', 0)
        seams[joint['id']] = dict(kind=joint['kind'], estimated_gap_max_mm=float(1000*np.max(np.linalg.norm(first-second, axis=1))))
    body = np.concatenate([restored.geometry[panel['id']].vertices for panel in record['panels'] if panel['atlas'] == 'Body'])
    extent = np.ptp(body, axis=0)
    report = dict(vehicle=args.vehicle, evidence='estimated XYZ, measured atlas outlines' if not args.observations
                  else 'estimated XYZ and supplied calibrated Body markers',
                  knowledge_sha256=sha256(KNOWLEDGE), template_sha256=sources, official_uv_preserved=True,
                  prototype_body_extent_m=dict(width=float(extent[0]), height=float(extent[1]), length=float(extent[2])),
                  wheelbase_prior_m=dims['wheelbase']/1000, secondary_published_width_m=dims['width']/1000,
                  panel_reports=reports, centre_joints=seams, auxiliary_surfaces=[p['id'] for p in record.get('auxiliaryPanels', [])])
    if fitted is not None:
        report['continuity'] = fitted.report
    report['exact_topology_and_uv_against_baseline'] = args.baseline is not None
    (args.output / f'{prefix}-prototype-carrosserie.glb').write_bytes(blob)
    (args.output / f'{prefix}-prototype-mesures.json').write_text(json.dumps(report, indent=2)+'\n', encoding='utf-8')
    print(f'{len(reports)} panneaux textures, {sum(row["triangles"] for row in reports):,} triangles, UV conserves.')


if __name__ == '__main__':
    main()
