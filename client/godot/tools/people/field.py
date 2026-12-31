"""#1188: matemática comum do molde das pessoas: campos de distância (volumes que se fundem), malha do campo e mudança de forma na mesma malha."""
import numpy as np
F = np.float32


def V(*a): return np.array(a, F)
def ln(p): return np.sqrt((p * p).sum(-1))
def unit(p): return p / np.maximum(ln(p), 1e-9)[..., None]
def ss(a, b, x):
    t = np.clip((np.asarray(x) - a) / (b - a), 0, 1)
    return t * t * (3 - 2 * t)
def mix(a, b, t): return a + (b - a) * t
def smin(a, b, k):
    h = np.clip(k - np.abs(a - b), 0, None) / k
    return np.minimum(a, b) - h * h * h * k / 6
def smax(a, b, k): return -smin(-a, -b, k)


def ell(p, c, r):
    q = p - np.asarray(c, F)
    r = np.asarray(r, F)
    k0, k1 = ln(q / r), ln(q / (r * r))
    return k0 * (k0 - 1) / np.maximum(k1, 1e-6)


def cone(p, a, b, ra, rb):
    a, b = np.asarray(a, F), np.asarray(b, F)
    ab = b - a
    h = np.clip(((p - a) @ ab) / (ab @ ab), 0, 1)
    return ln(p - a - h[:, None] * ab) - (ra + (rb - ra) * h)


def limb(p, pts, rs, k=.02, flat=None):
    """membro de várias estações: raio contínuo ao longo do osso; `flat` achata a seção em x"""
    d = None
    for i in range(len(pts) - 1):
        c = cone(p, pts[i], pts[i + 1], rs[i], rs[i + 1])
        d = c if d is None else smin(d, c, k)
    return d


def spl(xs, ys, x):
    """interpolação cúbica monótona"""
    xs, ys = np.array(xs, float), np.array(ys, float)
    d = np.diff(ys) / np.diff(xs)
    m = np.zeros(len(xs))
    m[0], m[-1] = d[0], d[-1]
    for i in range(1, len(xs) - 1):
        m[i] = 0 if d[i - 1] * d[i] <= 0 else 2 * d[i - 1] * d[i] / (d[i - 1] + d[i])
    x = np.clip(x, xs[0], xs[-1])
    i = np.clip(np.searchsorted(xs, x) - 1, 0, len(xs) - 2)
    h = xs[i + 1] - xs[i]
    t = (x - xs[i]) / h
    t2, t3 = t * t, t * t * t
    return ((2 * t3 - 3 * t2 + 1) * ys[i] + (t3 - 2 * t2 + t) * h * m[i] + (-2 * t3 + 3 * t2) * ys[i + 1] + (t3 - t2) * h * m[i + 1]).astype(F)


def loft(p, ys, w, front, back, c, n=2.2):
    """pilha de seções ovais: meia largura, frente e costas separadas, recuo por altura"""
    y = p[:, 1]
    W, C = spl(ys, w, y), spl(ys, c, y)
    z = p[:, 2] - C
    D = np.where(z > 0, spl(ys, front, y), spl(ys, back, y))
    k = (np.abs(p[:, 0] / W) ** n + np.abs(z / D) ** n) ** (1 / n)
    return np.maximum((k - 1) * np.minimum(W, D) * .92, np.maximum(ys[0] - y, y - ys[-1]))


def grad(f, p, e=.0008):
    g = np.stack([f(p + V(e, 0, 0)) - f(p - V(e, 0, 0)), f(p + V(0, e, 0)) - f(p - V(0, e, 0)), f(p + V(0, 0, e)) - f(p - V(0, 0, e))], -1)
    return unit(g).astype(F)


def project(f, p, steps=6, lim=.02):
    """leva pontos próximos à superfície do campo"""
    p = p.astype(F)
    for _ in range(steps):
        p = (p - grad(f, p) * np.clip(f(p), -lim, lim)[:, None] * .9).astype(F)
    return p


def raycast(f, o, d, hi, n=48):
    """o primeiro ponto de cada raio em que o campo sai do corpo"""
    N = len(d)
    o = np.broadcast_to(o, d.shape)
    hs = np.linspace(0, hi, n)
    P = (o[:, None] + d[:, None] * hs[None, :, None]).reshape(-1, 3).astype(F)
    v = (f(P) > 0).reshape(N, n)
    k = np.maximum(np.where(v.any(1), v.argmax(1), n - 1), 1)
    a, b = hs[k - 1], hs[k]
    for _ in range(16):
        m = (a + b) / 2
        inside = f((o + d * m[:, None]).astype(F)) < 0
        a, b = np.where(inside, m, a), np.where(inside, b, m)
    return (o + d * a[:, None]).astype(F)


def nets(f, lo, hi, step, relax=6):
    """malha do campo numa grade (surface nets), alisada na própria superfície para os quadros ficarem iguais"""
    xs, ys, zs = [np.arange(a, b + s, s).astype(F) for a, b, s in zip(lo, hi, step if hasattr(step, '__len__') else (step,) * 3)]
    X, Y, Z = len(xs), len(ys), len(zs)
    P = np.stack(np.meshgrid(xs, ys, zs, indexing='ij'), -1).reshape(-1, 3).astype(F)
    v = np.concatenate([f(P[i:i + 100000]) for i in range(0, len(P), 100000)]).reshape(X, Y, Z)
    s = v < 0
    cell = np.zeros((X - 1, Y - 1, Z - 1), np.int32)
    for i in (0, 1):
        for j in (0, 1):
            for k in (0, 1):
                cell += s[i:X - 1 + i, j:Y - 1 + j, k:Z - 1 + k]
    on = (cell > 0) & (cell < 8)
    ids = -np.ones(on.shape, np.int64)
    ids[on] = np.arange(on.sum())
    I = np.argwhere(on)
    acc, cnt = np.zeros((len(I), 3)), np.zeros(len(I))
    ax = [xs, ys, zs]
    cs = [(0, 0, 0), (1, 0, 0), (0, 1, 0), (1, 1, 0), (0, 0, 1), (1, 0, 1), (0, 1, 1), (1, 1, 1)]
    for a in range(8):
        for b in range(a + 1, 8):
            if sum(abs(cs[a][q] - cs[b][q]) for q in range(3)) != 1:
                continue
            A, B = I + cs[a], I + cs[b]
            va, vb = v[A[:, 0], A[:, 1], A[:, 2]], v[B[:, 0], B[:, 1], B[:, 2]]
            m = (va < 0) != (vb < 0)
            t = np.where(m, va / np.where(m, va - vb, 1), 0)
            pa = np.stack([ax[q][A[:, q]] for q in range(3)], -1)
            pb = np.stack([ax[q][B[:, q]] for q in range(3)], -1)
            acc[m] += (pa + (pb - pa) * t[:, None])[m]
            cnt += m
    p = (acc / cnt[:, None]).astype(F)
    faces = []
    for q in range(3):
        o = [r for r in range(3) if r != q]
        s0i, s1i = [slice(None)] * 3, [slice(None)] * 3
        s0i[q], s1i[q] = slice(0, -1), slice(1, None)
        for r in o:
            s0i[r] = s1i[r] = slice(1, -1)
        s0, s1 = s[tuple(s0i)], s[tuple(s1i)]
        E = np.argwhere(s0 != s1)
        if not len(E):
            continue
        inn = s0[tuple(E.T)]
        base = E.copy()
        base[:, o[0]] += 1
        base[:, o[1]] += 1
        def at(da, db):
            c = base.copy()
            c[:, o[0]] += da
            c[:, o[1]] += db
            return ids[c[:, 0], c[:, 1], c[:, 2]]
        quad = np.stack([at(-1, -1), at(0, -1), at(0, 0), at(-1, 0)], -1)
        flip = inn if q != 1 else ~inn
        quad[~flip] = quad[~flip][:, ::-1]
        faces.append(quad)
    q = np.concatenate(faces)
    p = project(f, p, 2)
    e = np.concatenate([q[:, [0, 1]], q[:, [1, 2]], q[:, [2, 3]], q[:, [3, 0]]])
    for _ in range(relax):
        acc, cnt = np.zeros_like(p), np.zeros(len(p))
        for a, b in ((0, 1), (1, 0)):
            np.add.at(acc, e[:, a], p[e[:, b]])
            np.add.at(cnt, e[:, a], 1)
        p = project(f, mix(p, acc / np.maximum(cnt, 1)[:, None], .55), 1)
    return project(f, p, 3), q


def tris(p, q):
    """quadros em triângulos pela diagonal mais curta"""
    a = ln(p[q[:, 0]] - p[q[:, 2]]) <= ln(p[q[:, 1]] - p[q[:, 3]])
    t = np.concatenate([q[a][:, [0, 1, 2]], q[a][:, [0, 2, 3]], q[~a][:, [0, 1, 3]], q[~a][:, [1, 2, 3]]])
    fn = np.cross(p[t[:, 1]] - p[t[:, 0]], p[t[:, 2]] - p[t[:, 0]])
    return t[ln(fn) > 1e-9]


def orient(p, n, t):
    """todos os triângulos com a frente para a normal, na ordem do Godot (horária)"""
    fn = np.cross(p[t[:, 1]] - p[t[:, 0]], p[t[:, 2]] - p[t[:, 0]])
    bad = (fn * n[t].sum(1)).sum(-1) > 0
    t = t.copy()
    t[bad] = t[bad][:, ::-1]
    return t


def face_normals(p, t):
    """normais lisas dos triângulos (ordem anti-horária), com vértices no mesmo lugar juntos"""
    fn = np.cross(p[t[:, 1]] - p[t[:, 0]], p[t[:, 2]] - p[t[:, 0]])
    n = np.zeros_like(p, float)
    for k in range(3):
        np.add.at(n, t[:, k], fn)
    return unit(n).astype(F)


def occlusion(f, p, n, reach=.07, k=1.0):
    """o escurecido das dobras e dos vãos, guardado no vértice"""
    o, tot = np.zeros(len(p), F), 0
    for i, w in ((.15, .5), (.35, .8), (.65, 1.), (1., .8)):
        d = reach * i
        o += w * np.clip((d - f((p + n * d).astype(F))) / d, 0, 1)
        tot += w
    return np.clip(1 - k * o / tot, .2, 1)


def used(t, *arrays):
    u = np.unique(t)
    re = -np.ones(int(t.max()) + 1, np.int64)
    re[u] = np.arange(len(u))
    return (re[t], *(a[u] for a in arrays), u)
