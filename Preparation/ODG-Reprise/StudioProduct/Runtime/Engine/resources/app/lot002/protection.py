"""Protection de l'atlas au centre du texel (origine UV en bas à gauche)."""
import numpy as np


def protected_pixels(mask, size):
    values = np.asarray(mask)
    if values.shape != (size, size) or values.dtype.kind not in "bufi":
        raise ValueError("Masque numérique à un canal attendu à la résolution de l'atlas")
    return values != 0


def triangle_samples(uv, size):
    """Centres couverts, bords inclus, et poids dans le triangle UV."""
    triangle = uv * size
    bounds = np.clip(triangle, 0, size)
    x0, y0 = np.floor(bounds.min(axis=0)).astype(int)
    x1, y1 = np.ceil(bounds.max(axis=0)).astype(int)
    y, x = np.mgrid[y0:y1, x0:x1]
    x, y = x.ravel(), y.ravel()
    basis = (triangle[1:] - triangle[0]).T
    if not len(x) or abs(np.linalg.det(basis)) < 1e-14:
        return x[:0], y[:0], np.empty((0, 3))
    vw = (np.column_stack((x + .5, y + .5)) - triangle[0]) @ np.linalg.inv(basis).T
    weights = np.column_stack((1 - vw.sum(axis=1), vw))
    inside = (weights >= -1e-12).all(axis=1)
    return x[inside], y[inside], weights[inside]
