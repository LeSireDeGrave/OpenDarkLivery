# SPDX-License-Identifier: GPL-3.0-or-later
"""Fit the Peugeot control nets together while preserving its source atlas."""

from dataclasses import dataclass

import numpy as np
from scipy.linalg import lstsq, null_space


def subdivide(net, at):
    a = (1-at)*net[:, :-1] + at*net[:, 1:]
    b = (1-at)*a[:, :-1] + at*a[:, 1:]
    end = (1-at)*b[:, 0] + at*b[:, 1]
    return np.stack((net[:, 0], a[:, 0], b[:, 0], end), axis=1), np.stack((end, b[:, 1], a[:, 2], net[:, 3]), axis=1)


@dataclass(frozen=True)
class Point:
    panel: str
    address: np.ndarray


@dataclass(frozen=True)
class Condition:
    name: str
    first: Point
    second: Point | None
    target: np.ndarray
    weight: float
    holdout: bool


class ControlNets:
    """Linear coordinates of the fit. Subdomains share jets at an internal edge."""

    def __init__(self, domains, splits, basis, evaluate):
        self.basis = basis
        self.evaluate_jet = evaluate
        self.indices = {}
        self.splits = splits
        nets = []
        constraints = []
        for name, domain in domains.items():
            first = len(nets)
            if name in splits:
                at, order = splits[name]
                nets.extend(subdivide(domain.net, at))
                for v in range(4):
                    a = 16*first + 4*v
                    b = a + 16
                    constraints.append({a+3: 1, b: -1})
                    if order >= 1:
                        constraints.append({a+3: 1/at, a+2: -1/at, b: 1/(1-at), b+1: -1/(1-at)})
                    if order >= 2:
                        left, right = 1/at**2, 1/(1-at)**2
                        constraints.append({a+3: left, a+2: -2*left, a+1: left,
                                            b: -right, b+1: 2*right, b+2: -right})
            else:
                nets.append(domain.net)
            self.indices[name] = first
        self.prior = np.asarray(nets).reshape(-1, 3)
        self.nets = self.prior.copy()
        matrix = np.zeros((len(constraints), len(self.nets)))
        for row, values in zip(matrix, constraints):
            for index, coefficient in values.items():
                row[index] = coefficient
        self.nullspace = null_space(matrix) if len(matrix) else np.eye(len(self.nets))
        self.report = {}

    def addresses(self, name, uv):
        index = self.indices[name]
        if name not in self.splits:
            return [(index, np.arange(len(uv)), uv)]
        at = self.splits[name][0]
        left = np.flatnonzero(uv[:, 0] <= at)
        right = np.flatnonzero(uv[:, 0] > at)
        return [(index, left, uv[left]/[at, 1]),
                (index+1, right, (uv[right]-[at, 0])/[1-at, 1])]

    def design(self, point):
        row = np.zeros(len(self.nets))
        index, _, uv = next(entry for entry in self.addresses(point.panel, np.atleast_2d(point.address)) if len(entry[1]))
        u, v = uv[0]
        row[index*16:(index+1)*16] = np.outer(self.basis(v)[0], self.basis(u)[0]).ravel()
        return row

    def evaluate(self, name, uv, original=False):
        shapes = (3, 3, 2, 1)
        result = [np.empty((len(uv), size)) for size in shapes]
        nets = self.prior if original else self.nets
        for index, selection, local in self.addresses(name, uv):
            if not len(selection):
                continue
            net = nets[index*16:(index+1)*16].reshape(4, 4, 3)
            for array, values in zip(result, self.evaluate_jet(net, local)):
                array[selection] = values.reshape(-1, array.shape[1])
        return (*result[:3], result[3][:, 0])

    def solve(self, terms, weights):
        design = np.diag(weights)
        offsets = np.zeros_like(self.prior)
        for axis in range(3):
            rows, goals = [design], [offsets[:, axis]]
            for condition, row, adjustment in terms:
                weight = condition.weight if np.isfinite(adjustment[axis]) else 0
                if weight and not condition.holdout:
                    rows.append(weight*row[None, :])
                    goals.append([weight*adjustment[axis]])
            basis = np.vstack(rows) @ self.nullspace
            delta, *_ = lstsq(basis, np.concatenate(goals), lapack_driver='gelsy')
            self.nets[:, axis] = self.prior[:, axis] + self.nullspace @ delta


def crossings(addresses, xyz, level, axis):
    end_xyz = np.roll(xyz, -1, axis=0)
    start = xyz[:, axis] - level
    end = end_xyz[:, axis] - level
    indices = np.flatnonzero((start <= 0) != (end <= 0))
    blend = (start[indices]/(start[indices]-end[indices]))[:, None]
    end_addresses = np.roll(addresses, -1, axis=0)
    return (addresses[indices]+blend*(end_addresses[indices]-addresses[indices]),
            xyz[indices]+blend*(end_xyz[indices]-xyz[indices]))


def trace_edge(outline, level, axis, choice, window, bound):
    uv, xyz = crossings(*outline, level, axis)
    selected = (xyz[:, window] >= bound[0]) & (xyz[:, window] <= bound[1])
    if not np.any(selected):
        return None
    uv, xyz = uv[selected], xyz[selected]
    return uv[np.argmin(choice(xyz))]


def nearby(left, right, arclength):
    count = len(arclength)
    for i, t in enumerate(arclength):
        a, b = left(t), right(t)
        if a is not None and b is not None:
            yield a, b, 0 < i < count-1 and i % 2 == 1


def make_conditions(domains, record, dims, evaluate):
    outlines = {name: (domain.boundary, evaluate(domain.net, domain.boundary)[0])
                for name, domain in domains.items()}
    terms = []

    def edge(name, axis, key, bound=(-np.inf, np.inf), select=2):
        return lambda level: trace_edge(outlines[name], level, axis, key, select, bound)

    def pair(name, a, b, a_edge, b_edge, levels, target, weight):
        for first, second, check in nearby(a_edge, b_edge, levels):
            terms.append(Condition(name, Point(a, first), Point(b, second), np.asarray(target), weight, check))

    for side, sign in [('g', -1), ('d', 1)]:
        wing, quarter = f'aile-av-{side}', f'aile-ar-{side}'
        door, sill = f'portiere-{side}', f'bas-caisse-{side}'
        pairs = {(j['first'], j['second']): j for j in record['joints']}
        z_min, z_max = lambda p: p[:, 2], lambda p: -p[:, 2]
        y_min, y_max = lambda p: p[:, 1], lambda p: -p[:, 1]
        for a, b, z in ((wing, door, .70), (door, quarter, -.61)):
            evidence = pairs[a, b]
            if evidence['kind'] != 'PanelGap':
                raise ValueError(f"{evidence['id']}: bodywork cut must remain open")
            bounds = (z-.16, z+.16)
            pair(evidence['id'], a, b, edge(a, 1, z_min, bounds), edge(b, 1, z_max, bounds),
                 np.linspace(.355, .742, 13), [0, 0, .009], 9)
        pair(pairs[door, sill]['id'], door, sill, edge(door, 2, y_min), edge(sill, 2, y_max),
             np.linspace(-.48, .54, 13), [0, .009, 0], 6)

        # The rear bumper and wing don't yet overlap in height in the initial CAD,
        # so each trim is sampled on its own interval before joint alignment.
        pair(pairs[wing, 'bouclier-av']['id'], wing, 'bouclier-av',
             edge(wing, 1, z_max, (1.72, 2.1)), edge('bouclier-av', 1, lambda p: -sign*p[:, 0]),
             np.linspace(.448, .542, 15), [sign*.008, 0, -.009], 5)
        pair(pairs[quarter, 'bouclier-ar']['id'], quarter, 'bouclier-ar',
             lambda t: edge(quarter, 1, z_min, (-2, -1.835))(.69+.053*t),
             lambda t: edge('bouclier-ar', 1, lambda p: -sign*p[:, 0])(.515+.055*t),
             np.linspace(0, 1, 13), [sign*.008, .016, .009], 6)

        for body, glass, interval, belt in ((door, f'vitre-portiere-{side}', (-.48, .41), .77),
                                            (quarter, f'custode-{side}', (-1.12, -.73), .89)):
            evidence = pairs[body, glass]
            for lip, body_first, glass_first, delta in (
                    ('lower', edge(body, 2, lambda p: abs(p[:, 1]-belt), (belt-.055, belt+.06), 1),
                     edge(glass, 2, y_min), .011),
                    ('upper', edge(body, 2, y_min, (.96, 1.245), 1),
                     edge(glass, 2, y_max), -.010)):
                pair(evidence['id']+'/'+lip, body, glass, body_first, glass_first, np.linspace(*interval, 13),
                     [sign*.010, delta, 0], 7)

        for axle, name in [('front', wing), ('rear', quarter)]:
            wheel = next(point for point in record['landmarks']
                         if point['id'] == f"{axle}-{'left' if side == 'g' else 'right'}-wheel-center")
            radius = dims['prototypeWheelRadius']/1000
            centre = np.asarray([radius, wheel['xyz'][2]])
            uv, xyz = outlines[name]
            yz = xyz[:, 1:] - centre
            for i, angle in enumerate(np.linspace(np.deg2rad(28), np.deg2rad(152), 17)):
                ray = np.asarray([np.sin(angle), np.cos(angle)])
                normal = np.asarray([-ray[1], ray[0]])
                local = np.column_stack((xyz[:, 0], yz@ray, yz@normal))
                pts, values = crossings(uv, local, 0, 2)
                possible = (values[:, 1] > .20) & (values[:, 1] < .53)
                if not np.any(possible):
                    continue
                choices = np.flatnonzero(possible)
                chosen = choices[np.argmin(values[possible, 1])]
                target = centre + (radius + .036)*ray
                terms.append(Condition(f'{name}/passage-de-roue', Point(name, pts[chosen]), None,
                                       np.r_[np.nan, target], 4.5, i % 2 == 1))
    return terms


def marker_conditions(domains, observations):
    if not observations:
        return []
    samples = observations['triangulation']['landmarks']
    terms = []
    for sample in samples:
        uv = np.asarray(sample['atlas_px'], dtype=float)/4096
        xyz = np.asarray(sample['xyz_m'], dtype=float)
        if uv.shape != (2,) or xyz.shape != (3,) or not np.isfinite(uv).all() or not np.isfinite(xyz).all():
            raise ValueError('Invalid UV or XYZ coordinates in triangulated marker observations')
        hits = []
        for name, domain in domains.items():
            if domain.panel['atlas'] != 'Body' or np.any(uv < domain.uv.min(axis=0)) or np.any(uv > domain.uv.max(axis=0)):
                continue
            a, b, c = domain.uv[domain.faces].transpose(1, 0, 2)
            ab, ac, ap = b-a, c-a, uv-a

            def det(a, b):
                return a[:, 0]*b[:, 1]-a[:, 1]*b[:, 0]

            u, v = det(ap, ac)/det(ab, ac), det(ab, ap)/det(ab, ac)
            inside = np.flatnonzero((u >= -1e-8) & (v >= -1e-8) & (u+v <= 1+1e-8))
            if len(inside):
                i = inside[0]
                fitted_uv = np.array([1-u[i]-v[i], u[i], v[i]]) @ domain.parameters[domain.faces[i]]
                hits.append(Point(name, fitted_uv))
        if len(hits) == 1:
            terms.append(Condition('mire/'+hits[0].panel, hits[0], None, xyz,
                                   9, int(sample['tag']) % 5 == 0))
    return terms


def fit_body(domains, record, dims, basis, evaluate, observations):
    # These are virtual subdivisions of the same pressed surface, not seams
    # between parts. They create no new UVs or triangles.
    splits = {name: (.58 if name.startswith('aile-ar-') else .49, 2)
              for name in domains if name.startswith(('aile-av-', 'aile-ar-'))}
    splits.update({name: (.5, 1) for name in ('bouclier-av', 'bouclier-ar')})
    return fit_conditions(domains, splits, make_conditions(domains, record, dims, evaluate),
                          basis, evaluate, observations)


def fit_fabia(domains, record, dims, basis, evaluate, observations):
    outlines = {name: (domain.boundary, evaluate(domain.net, domain.boundary)[0])
                for name, domain in domains.items() if not domain.panel.get('sections')}
    conditions = []
    for joint in record['joints']:
        first, second = joint['first'], joint['second']
        if first not in outlines or second not in outlines:
            continue
        if joint['kind'] == 'PanelGap' and not second.startswith('bas-caisse'):
            station = (.858 if first.startswith('aile-av-') else -1.145 if first.startswith('portiere-ar-') else -.283)
            a = lambda height: trace_edge(outlines[first], height, 1, lambda p: p[:, 2], 2, (station-.15, station+.15))
            b = lambda height: trace_edge(outlines[second], height, 1, lambda p: -p[:, 2], 2, (station-.15, station+.15))
            levels, target = np.linspace(.38, .80, 11), [0, 0, .009]
        elif second.startswith('bas-caisse'):
            a = lambda z: trace_edge(outlines[first], z, 2, lambda p: p[:, 1], 1, (.19, .40))
            b = lambda z: trace_edge(outlines[second], z, 2, lambda p: -p[:, 1], 1, (.19, .40))
            levels, target = np.linspace(-.20, .64, 11), [0, .008, 0]
        elif second.startswith(('vitre-ar-', 'vitre-portiere-')):
            a = lambda z: trace_edge(outlines[first], z, 2, lambda p: -p[:, 1], 1, (.77, 1.095))
            b = lambda z: trace_edge(outlines[second], z, 2, lambda p: p[:, 1], 1, (.77, 1.095))
            levels = np.linspace(-.886, -.37, 11) if first.startswith('portiere-ar-') else np.linspace(-.16, .69, 11)
            target = [-.010 if first.endswith('-g') else .010, .009, 0]
        else:
            continue
        for aa, bb, holdout in nearby(a, b, levels):
            conditions.append(Condition(joint['id'], Point(first, aa), Point(second, bb), np.asarray(target), 4, holdout))
    splits = {name: (.5, 2) for name in domains if name.startswith(('aile-av-', 'aile-ar-'))}
    splits.update({name: (.5, 1) for name in ('bouclier-av', 'bouclier-ar')})
    return fit_conditions(domains, splits, conditions, basis, evaluate, observations)


def fit_conditions(domains, splits, terms, basis, evaluate, observations):
    model = ControlNets(domains, splits, basis, evaluate)
    markers = marker_conditions(domains, observations)
    if observations is not None and not any(not marker.holdout for marker in markers):
        raise ValueError('There are no unambiguous training markers on the painted panels')
    terms.extend(markers)
    rows = []
    for condition in terms:
        row = model.design(condition.first)
        if condition.second is not None:
            row -= model.design(condition.second)
        rows.append((condition, row, condition.target - row @ model.prior))
    accepted = {term.first.panel for term in terms}
    accepted.update(term.second.panel for term in terms if term.second is not None)
    accepted = sorted(accepted)
    weights = np.full(len(model.nets), .45)
    best_error = np.inf
    best = None
    trials = []
    for _ in range(5):
        model.solve(rows, weights)
        corrected = model.nets.copy()
        offenders = [name for name in accepted if not nonfolding(domains[name], model)]
        for portion in (1, .9, .8, .7, .6, .5, .4, .3, .2, .1):
            model.nets[:] = model.prior + portion*(corrected-model.prior)
            if all(nonfolding(domains[name], model) for name in offenders):
                # The other panels must also remain admissible along the interpolation.
                if all(nonfolding(domains[name], model) for name in accepted if name not in offenders):
                    break
        else:
            portion = 0
        if portion:
            delta = model.nets-model.prior
            errors = [(row@delta-adjustment)[np.isfinite(adjustment)]*condition.weight
                      for condition, row, adjustment in rows if not condition.holdout]
            training_error = float(np.linalg.norm(np.concatenate(errors)))
            if training_error < best_error:
                best_error = training_error
                best = (model.nets.copy(), portion)
        trials.append(dict(foldover_panels=offenders, admissible_displacement_fraction=portion))
        if not offenders:
            break
        for name in offenders:
            index = model.indices[name]
            count = 2 if name in splits else 1
            weights[16*index:16*(index+count)] *= 2
    if best is None:
        raise ValueError('The joint adjustment folds at least one official UV triangle')
    model.nets[:], fraction = best

    groups = {}
    for condition, row, _ in rows:
        checks = groups.setdefault((condition.name, condition.holdout), [])
        before, after = row @ model.prior, row @ model.nets
        mask = np.isfinite(condition.target)
        error = [1000*np.linalg.norm(p[mask]-condition.target[mask]) for p in (before, after)]
        values = [1000*np.linalg.norm(p[mask]) for p in (before, after)] if condition.second else [None, None]
        checks.append((*error, *values))
    metrics = {}
    for (name, holdout), measures in groups.items():
        group = metrics.setdefault(name, {})
        group['held_out_samples' if holdout else 'fit_samples'] = dict(
            n=len(measures), target_error_p95_mm=np.percentile(np.asarray(measures)[:, :2].astype(float), 95, axis=0).tolist(),
            pair_spacing_p95_mm=np.percentile(np.asarray(measures)[:, 2:].astype(float), 95, axis=0).tolist()
            if measures[0][2] is not None else None)
    model.report = dict(evidence=('documented interfaces, estimated XYZ correspondences'
                                  if observations is None else 'documented interfaces and triangulated Body observations'),
                        accepted_displacement_fraction=fraction, trials=trials, conditions=metrics,
                        split_joins={name: differential_check(model, name) for name in splits},
                        parameters={name: dict(
                            split_u=splits[name][0] if name in splits else None,
                            controls_m=model.nets[16*index:16*(index+(2 if name in splits else 1))].reshape(-1, 4, 4, 3).tolist())
                                    for name, index in model.indices.items() if name in accepted})
    return model


def nonfolding(domain, model):
    position, normal, *_ = model.evaluate(domain.panel['id'], domain.parameters)
    before_position, before_normal, *_ = model.evaluate(domain.panel['id'], domain.parameters, original=True)
    if np.min(np.sum(before_normal*normal, axis=1)) < .20:
        return False
    def triangle_sign(xyz, normals):
        a, b, c = xyz[domain.faces].transpose(1, 0, 2)
        return np.sum(np.cross(b-a, c-a)*normals[domain.faces[:, 0]], axis=1)
    return np.all(triangle_sign(position, normal)*triangle_sign(before_position, before_normal) > 0)


def differential_check(model, name):
    index = model.indices[name]
    u = np.linspace(.013, .987, 37)
    a = model.evaluate_jet(model.nets[16*index:16*(index+1)].reshape(4, 4, 3), np.column_stack((np.ones(len(u)), u)))
    b = model.evaluate_jet(model.nets[16*(index+1):16*(index+2)].reshape(4, 4, 3), np.column_stack((np.zeros(len(u)), u)))
    return dict(order=f'G{model.splits[name][1]}',
                max_position_mm=float(1000*np.max(np.linalg.norm(a[0]-b[0], axis=1))),
                max_normal_degrees=float(np.rad2deg(np.max(np.arctan2(np.linalg.norm(np.cross(a[1], b[1]), axis=1),
                                                                      np.sum(a[1]*b[1], axis=1))))),
                max_principal_difference_per_m=float(np.max(np.abs(a[2]-b[2]))))
