"""#1420: do molde das pessoas a um molde de poucas faces: python cut.py <pasta crua do mold.py> <pasta de saída> [peças].
Cada peça ganha uma gaiola de planos largos assentada na superfície da peça de hoje, e herda dela, ponto a ponto, ossos, desenho e traços:
idade, peso, músculo, gravidez, rosto e raça continuam a valer sem ninguém modelar de novo. Peça sem gaiola própria passa por `less`."""
import heapq, json, os, sys, time
from field import *
from mold import ARM, BONES, FORE, H, HH, HO, PARTS, UPPER, Hands, Skin, Wear, Head, Body, arm_frame, four

SPIN = V(0, 0, -.012)


class Raw:
    """uma peça crua do molde de hoje"""
    def __init__(q, folder, e):
        b, at, n = open('%s/%s.raw' % (folder, e['name']), 'rb').read(), 0, e['verts']
        def cut(kind, *shape):
            nonlocal at
            size = int(np.prod(shape)); a = np.frombuffer(b, kind, size, at).reshape(shape); at += a.nbytes
            return a
        q.name = e['name']
        q.p, q.n, q.uv, q.c = cut(F, n, 3), cut(F, n, 3), cut(F, n, 2), cut(F, n, 4)
        i, w = cut(np.uint8, n, 4), cut(F, n, 4)
        q.W = np.zeros((n, len(BONES)), F); np.add.at(q.W, (np.arange(n)[:, None], i), w)
        q.t = cut(np.int32, e['tris'], 3)
        q.m = {k: cut(F, 2, n, 3)[0] for k in e['traits']}
        q.a, q.ab, q.ac = q.p[q.t[:, 0]], q.p[q.t[:, 1]] - q.p[q.t[:, 0]], q.p[q.t[:, 2]] - q.p[q.t[:, 0]]

    def hit(q, o, d, far=.5):
        """o primeiro encontro de cada raio com a peça (a distância; `far` se não há)"""
        out = []
        for a, b in zip(np.broadcast_to(o, np.shape(d)), np.asarray(d, float)):
            h = np.cross(b, q.ac); k = (q.ab * h).sum(1); k = np.where(np.abs(k) < 1e-12, 1e-12, k)
            s = a - q.a; u = (s * h).sum(1) / k
            g = np.cross(s, q.ab); v = (g @ b) / k; t = (q.ac * g).sum(1) / k
            t = t[(u >= -1e-4) & (v >= -1e-4) & (u + v <= 1 + 1e-4) & (t > 1e-4)]
            out.append(min(t.min(), far) if len(t) else far)
        return np.array(out)

    def near(q, x):
        """o triângulo mais perto e o peso de cada canto"""
        ab, ac, ap = q.ab, q.ac, x - q.a
        d1, d2 = (ab * ap).sum(1), (ac * ap).sum(1)
        aa, bb, cc = (ab * ab).sum(1), (ab * ac).sum(1), (ac * ac).sum(1)
        den = np.maximum(aa * cc - bb * bb, 1e-18)
        v, w = (cc * d1 - bb * d2) / den, (aa * d2 - bb * d1) / den
        def edge(t0, o, e):  # sobre a aresta
            t = np.clip(((x - o) * e).sum(1) / np.maximum((e * e).sum(1), 1e-18), 0, 1)
            return t
        e1, e2, e3 = edge(0, q.a, ab), edge(0, q.a, ac), edge(0, q.a + ab, ac - ab)
        opts = [(v, w, (v >= 0) & (w >= 0) & (v + w <= 1)), (e1, 0 * e1, None), (0 * e2, e2, None), (1 - e3, e3, None)]
        best = (np.inf, 0, 0, 0)
        for a, b, ok in opts:
            d = ((ab * a[:, None] + ac * b[:, None] - ap) ** 2).sum(1)
            if ok is not None: d = np.where(ok, d, np.inf)
            i = int(d.argmin())
            if d[i] < best[0]: best = (d[i], i, a[i], b[i])
        _, i, a, b = best
        return q.t[i], np.array([1 - a - b, a, b])


class Piece:
    """a peça nova: pontos onde se quiser, com tudo o mais herdado de `raw`"""
    def __init__(q, name, raw, p, t, shade=1., part=None, exact=None):
        q.name, q.p = name, np.asarray(p, F)
        t = np.asarray(t)
        if exact is None:
            got = [raw.near(x) for x in q.p]
            take = lambda a: np.stack([(a[i] * k[:, None]).sum(0) for i, k in got]).astype(F)
        else: take = lambda a: a[exact]
        q.uv, q.c, q.W = take(raw.uv), take(raw.c).copy(), take(raw.W)
        first = got if exact is None else None
        q.c[:, 0] = raw.c[[i[np.argmax(k)] for i, k in first], 0] if first else raw.c[exact, 0]
        if part is not None: q.c[:, 0] = PARTS[part] / 16
        q.c[:, 1] *= shade
        q.t = orient(q.p, take(raw.n), t)
        q.n = q.normals(q.p)
        q.m = {}
        for k in raw.m:
            d = take(raw.m[k])
            if np.abs(d).max() > 5e-4: q.m[k] = (d, (q.normals(q.p + d) - q.n).astype(F))
        q.edges()

    def normals(q, p): return -face_normals(p, q.t)

    def edges(q):
        """quanto a forma é saliente (1) ou funda (0) em cada ponto: é o que a pintura clareia e escurece (cor.b)"""
        e = np.unique(np.sort(np.concatenate([q.t[:, [0, 1]], q.t[:, [1, 2]], q.t[:, [2, 0]]]), 1), axis=0)
        s, k = np.zeros(len(q.p)), np.zeros(len(q.p))
        for a, b in ((0, 1), (1, 0)):
            d = unit(q.p[e[:, b]] - q.p[e[:, a]])
            np.add.at(s, e[:, a], -(d * q.n[e[:, a]]).sum(1)); np.add.at(k, e[:, a], 1)
        q.c[:, 2] = np.clip(.5 + 1.1 * s / np.maximum(k, 1), 0, 1)


def add(a, b):
    """duas peças numa"""
    n = len(a.p)
    for k in set(a.m) | set(b.m):
        z = lambda q: q.m.get(k, (np.zeros_like(q.p), np.zeros_like(q.p)))
        a.m[k] = tuple(np.concatenate([x, y]) for x, y in zip(z(a), z(b)))
    for k in ('p', 'n', 'uv', 'c', 'W'): setattr(a, k, np.concatenate([getattr(a, k), getattr(b, k)]))
    a.t = np.concatenate([a.t, b.t + n])
    return a


# ---- a gaiola: só a metade direita, com a esquerda espelhada -----------------------------------------------------------------
class Cage:
    def __init__(q): q.p, q.f = [], []
    def add(q, pts):
        q.p += [np.asarray(x, float) for x in pts]
        return list(range(len(q.p) - len(pts), len(q.p)))
    def strip(q, a, b, loop=False):
        n = len(a)
        for i in range(n if loop else n - 1): q.f.append((a[i], a[(i + 1) % n], b[(i + 1) % n], b[i]))
    def done(q, both=True, center=None):
        """os quadros viram dois triângulos pela dobra que salta para fora: planos limpos e iguais dos dois lados"""
        p = np.array(q.p); c = p.mean(0) if center is None else center
        T = []
        for f in q.f:
            f = list(dict.fromkeys(f))
            if len(f) == 3: T.append(f); continue
            if len(f) < 3: continue
            i, j, k, l = f
            out = (p[f].mean(0) - (c(p[f].mean(0)) if callable(c) else c))
            T += [(i, j, k), (i, k, l)] if (p[i] + p[k] - p[j] - p[l]) @ out >= 0 else [(i, j, l), (j, k, l)]
        T = np.array(T)
        if not both: return p, T
        mid = np.abs(p[:, 0]) < 1e-5
        to = np.where(mid, np.arange(len(p)), 0); to[~mid] = len(p) + np.arange((~mid).sum())
        return np.concatenate([p, p[~mid] * [-1, 1, 1]]), np.concatenate([T, to[T]])


def loops(t):
    """as beiras abertas de uma peça"""
    e = np.sort(np.concatenate([t[:, [0, 1]], t[:, [1, 2]], t[:, [2, 0]]]), 1)
    u, k = np.unique(e, axis=0, return_counts=True)
    near = {}
    for a, b in u[k == 1]: near.setdefault(a, []).append(b); near.setdefault(b, []).append(a)
    out = []
    while near:
        todo, seen = [next(iter(near))], []
        while todo:
            a = todo.pop()
            if a in near: seen.append(a); todo += near.pop(a)
        out.append(np.array(seen))
    return out


def around(p, c, e1, e2, turns):
    """os pontos de uma beira nas direções pedidas"""
    d = p - c
    a = np.arctan2(d @ e2, d @ e1)
    o = np.argsort(a); a, p = a[o], p[o]
    a = np.concatenate([a - 2 * np.pi, a, a + 2 * np.pi]); p = np.concatenate([p, p, p])
    w = (np.asarray(turns) + np.pi) % (2 * np.pi) - np.pi
    return np.stack([np.interp(w, a, p[:, i]) for i in range(3)], -1)


RIGHT = np.radians([0, 26, 54, 80, 102, 128, 154, 180])  # as colunas do tronco, da frente às costas
SIDES = np.radians(np.arange(8) * 45.)                   # as do braço: 0 = em cima, 90 = na frente
DIR, UP = np.array([np.sin(ARM), -np.cos(ARM), 0]), np.array([np.cos(ARM), np.sin(ARM), 0])
ROWS = dict(tunic=[.78, .95, 1.035, 1.14, 1.250], dress=[.45, .74, .96, 1.105, 1.250], tee=[.96, 1.10, 1.250], shirt=[.95, 1.09, 1.250], smock=[.80, .96, 1.10, 1.250])


def flat_ring(raw, y, turns, swell=1.018, c=SPIN):
    d = np.stack([np.sin(turns), 0 * turns, np.cos(turns)], -1)
    o = np.array([c[0], y, c[2]])
    return o + d * (raw.hit(o, d) * swell)[:, None]


def arm_ring(raw, sh, s, sides=SIDES, swell=1.035, far=.16):
    s = np.broadcast_to(s, sides.shape)
    d = np.outer(np.cos(sides), UP) + np.outer(np.sin(sides), [0, 0, 1.])
    o = sh + s[:, None] * DIR
    return o + d * np.array([raw.hit(o[i:i + 1], d[i:i + 1], far)[0] for i in range(len(d))])[:, None] * swell


def ends_of(raw):
    L = sorted(loops(raw.t), key=len)[-4:]
    mean = [raw.p[l].mean(0) for l in L]
    collar = max(range(len(L)), key=lambda i: mean[i][1] - 5 * abs(mean[i][0]))
    cuff = max(range(len(L)), key=lambda i: mean[i][0])
    hem = min(range(len(L)), key=lambda i: mean[i][1] + 5 * abs(mean[i][0]))
    return [raw.p[L[i]] for i in (hem, cuff, collar)]


def top(raw, kind):
    g, b = Cage(), Body()
    sh = b.sh.astype(float)
    hem, cuff, collar = ends_of(raw)
    c = collar.mean(0)
    C = around(collar, c, np.array([0, 0, 1.]), np.array([1., 0, 0]), RIGHT)
    lo = around(hem, hem.mean(0), np.array([0, 0, 1.]), np.array([1., 0, 0]), RIGHT)
    for a in (C, lo): a[[0, -1], 0] = 0
    lip = lo * [.90, 1, .90] + [0, .012, 0]
    rows = [g.add(lip), g.add(lo)]
    for y in ROWS[kind]:
        r = flat_ring(raw, y, RIGHT); r[[0, -1], 0] = 0
        rows.append(g.add(r))
    for a, d in zip(rows, rows[1:]): g.strip(a, d)
    P = rows[-1]
    # a cava: oito pontos em volta do ombro, mais para fora embaixo do braço
    A = g.add(arm_ring(raw, sh, .005 + .112 * (1 - np.cos(SIDES)) / 2, far=.13))
    pA = [g.p[i] for i in A]
    # frente e costas até a gola
    o = np.array([0, 1.25, -.012])
    def seat(x):
        d = x - o; l = np.linalg.norm(d); d = d / l
        return o + d * raw.hit(o, d[None])[0] * 1.012
    front, back = [0, 1, 2], [7, 6, 5]
    Q = {k: seat(np.array([g.p[P[k]][0], 1.345, g.p[P[k]][2]])) if k in (0, 1, 6, 7) else None for k in front + back}
    Q[2], Q[5] = seat(np.array([.118, 1.345, .07])), seat(np.array([.118, 1.345, -.10]))
    S = {k: seat(mix(C[k], Q[k], .42)) for k in (0, 1, 6, 7)}
    S[2], S[5] = seat(mix(C[2], pA[1], .55)), seat(mix(C[5], pA[7], .55))
    ridge = g.add([seat(mix((C[3] + C[4]) / 2, pA[0], .5))])[0]
    for d in (Q, S):
        for k in (0, 7): d[k][0] = 0
    iq = {k: g.add([Q[k]])[0] for k in Q}; js = {k: g.add([S[k]])[0] for k in S}
    ic = g.add(C)
    f = g.f
    for k in ([0, 1, 2], [7, 6, 5]):
        g.strip([P[i] for i in k], [iq[i] for i in k]); g.strip([iq[i] for i in k], [js[i] for i in k]); g.strip([js[i] for i in k], [ic[i] for i in k])
    f += [(P[2], P[3], A[3]), (P[3], A[4], A[3]), (P[3], P[4], A[4]), (P[4], A[5], A[4]), (P[4], P[5], A[5])]
    f += [(P[2], A[3], A[2], iq[2]), (iq[2], A[2], A[1], js[2]), (P[5], iq[5], A[6], A[5]), (iq[5], js[5], A[7], A[6])]
    f += [(js[2], A[1], A[0], ridge), (js[5], ridge, A[0], A[7]), (ic[2], js[2], ridge, ic[3]), (ic[3], ridge, ic[4]), (ic[4], ridge, js[5], ic[5])]
    # a manga
    end = around(cuff, cuff.mean(0), UP, np.array([0, 0, 1.]), SIDES)
    stop = (cuff.mean(0) - sh) @ DIR
    last = A
    for s in [.165, .240, .283, .330, .405, .47]:
        if s < stop - .035:
            r = g.add(arm_ring(raw, sh, s)); g.strip(last, r, True); last = r
    mid = sh + DIR * stop
    e = g.add(mid + (end - mid) * 1.05); g.strip(last, e, True)
    i = g.add(mid - DIR * .010 + (end - mid) * .86); g.strip(e, i, True)
    spine = lambda x: np.array([0, x[1], -.012]) if x[0] < .16 or x[1] < 1.2 and x[0] < .22 else sh + DIR * ((x - sh) @ DIR)
    p, t = g.done(center=spine)
    q = Piece('top_' + kind, raw, p, t)
    q.rows, q.lo = [np.array([g.p[i] for i in r]) for r in rows[2:]], lo
    q.collar, q.cuff, q.sh, q.belt = C, mid + (end - mid) * 1.05, sh, None
    if Wear.KINDS[kind]['belt']: q.belt = np.array([g.p[i] for i in rows[2 + ROWS[kind].index(Wear.KINDS[kind]['belt'])]])
    return q


def band(g, ring, section, loop=False):
    """uma tira de seção cheia ao longo de uma linha: `section(ponto)` diz os cantos"""
    rows = [g.add([section(x)[k] for x in ring]) for k in range(len(section(ring[0])))]
    for a, b in zip(rows, rows[1:] + rows[:1]): g.strip(a, b, loop)


def trim(raw, kind, t):
    g = Cage(); c = t.collar.mean(0)
    def neck(x):
        o = unit((x - c) * [1, 0, 1]); u = np.array([0, 1., 0])
        return [x + o * .012 - u * .012, x + o * .010 + u * .007, x - o * .003 + u * .010, x - o * .006 - u * .006]
    band(g, t.collar, neck)
    m = t.cuff.mean(0)
    def wrist(x):
        o = unit(x - m)
        return [x + o * .004 - DIR * .034, x + o * .0075 - DIR * .030, x + o * .0075 + DIR * .001, x - o * .006 + DIR * .001]
    band(g, t.cuff, wrist, True)
    p, f = g.done(center=lambda x: np.array([0, x[1], c[2]]) if x[0] < .13 else t.sh + DIR * ((x - t.sh) @ DIR))
    return Piece('trim_' + kind, raw, p, f, .80)


def belt(raw, kind, t):
    g = Cage()
    def s(x):
        o = unit(x * [1, 0, 1] - SPIN)
        return [x + o * .004 - [0, .021, 0], x + o * .011 - [0, .019, 0], x + o * .011 + [0, .019, 0], x + o * .004 + [0, .021, 0]]
    band(g, t.belt, s)
    p, f = g.done(center=lambda x: np.array([0, x[1], -.012]))
    q = Piece('belt_' + kind, raw, p, f)
    z = t.belt[0][2] + .010; y = t.belt[0][1]; g = Cage()
    a = g.add([(0, y + .024, z), (.020, y + .024, z - .002), (.020, y - .024, z - .002), (0, y - .024, z)])
    b = g.add([(0, y + .020, z + .008), (.016, y + .020, z + .006), (.016, y - .020, z + .006), (0, y - .020, z + .008)])
    g.strip(a, b); g.f.append(tuple(b))
    p, f = g.done(center=np.array([0, y, 0]))
    return add(q, Piece('', raw, p, f, 1., 'metal'))


def pants(raw, boots):
    g, b = Cage(), Body()
    hip, kn, an = [np.array(v, float) for v in (b.hip, b.kn, b.an)]
    def axis(y): return mix(hip, kn, np.clip((hip[1] - y) / (hip[1] - kn[1]), 0, 1)) if y > kn[1] else mix(kn, an, np.clip((kn[1] - y) / (kn[1] - an[1]), 0, 1))
    last = None
    for y in [.93, .84, .73, .60, .535, .480, .400, .31] + ([.205] if boots else [.18, .066]):
        c = axis(y); d = np.stack([np.sin(SIDES + .39), 0 * SIDES, np.cos(SIDES + .39)], -1); o = np.array([c[0], y, c[2]])
        p = o + d * (raw.hit(o, d, .17) * 1.035)[:, None]
        p[:, 0] = np.maximum(p[:, 0], .003)
        r = g.add(p)
        if last: g.strip(last, r, True)
        last = r
    p, t = g.done(center=lambda x: axis(x[1]) * [1, 0, 1] + [0, x[1], 0])
    return Piece(raw.name, raw, p, t)


def boot_top(raw):
    g = Cage(); an = Body().an.astype(float); y = .238
    d = np.stack([np.sin(SIDES + .39), 0 * SIDES, np.cos(SIDES + .39)], -1); o = np.array([an[0], y, an[2] - .006])
    ring = o + d * .052
    ring = o + d * np.array([np.linalg.norm((raw.p[i] - o) * [1, 0, 1]) for i in [np.argmax((unit((raw.p - o) * [1, 0, 1]) @ k) - 10 * (raw.p[:, 0] < 0)) for k in d]])[:, None]
    band(g, ring, lambda x: [x + unit(x - o) * .002 - [0, .024, 0], x + unit(x - o) * .010 - [0, .018, 0], x + unit(x - o) * .011 + [0, .010, 0], x - unit(x - o) * .008 + [0, .010, 0]], True)
    p, t = g.done(center=lambda x: np.array([an[0], x[1], an[2]]))
    return Piece('boot_top', raw, p, t)


def arms(raw):
    g, last, sh = Cage(), None, Body().sh.astype(float)
    for s in [.07, .16, .225, .283, .335, .39, .46, .535]:
        r = g.add(arm_ring(raw, sh, s, swell=1.03 + .05 * np.exp(-((s - .36) / .05) ** 2) - .10 * (s > .5)))
        if last: g.strip(last, r, True)
        last = r
    p, t = g.done(center=lambda x: sh + DIR * ((x - sh) @ DIR))
    return Piece('arms', raw, p, t)


def hands(raw):
    """palma de seis lados e dedos de quatro, com as juntas no lugar das de hoje"""
    b, g = Body(), Cage()
    R = arm_frame(1)
    for name, S in b.hand_tubes():
        C = np.array([s[0] for s in S], float); Tg = unit(np.gradient(C, axis=0))
        palm = name == 'palm'
        th = np.radians([0, 55, 125, 180, 235, 305]) if palm else np.radians([45, 135, 225, 315])
        want = range(len(S)) if palm else [0, 2, 3, 5]
        last = None
        if palm:  # o punho entra pelo antebraço: entre os dois não sobra vão
            c, a, h = S[0]
            last = g.add([b.wr + R @ (np.asarray(c) + V(0, .038, 0) + V(0, 0, 1) * np.cos(t) * a + V(1, 0, 0) * np.sin(t) * h) for t in th])
        for i in want:
            c, a, h = S[i]
            if i == len(S) - 1 and not palm: a, h = S[i - 1][1] * .86, S[i - 1][2] * .86  # a ponta é cortada, não em bico
            z = unit(V(0, 0, 1) - Tg[i] * Tg[i][2]); x = np.cross(z, Tg[i]) if palm else np.cross(Tg[i], z)
            k = 1.0 if palm else 1.36
            r = g.add([(b.wr + R @ (np.asarray(c) + z * np.cos(t) * a * k + x * np.sin(t) * h * k)) for t in th])
            if last: g.strip(last, r, True)
            last = r
        g.f += [(last[0], last[1], last[2], last[3])] + ([(last[0], last[3], last[4], last[5])] if palm else [])
    p, t = hand_faces(g)
    return Piece('hands', raw, p, t)


def hand_faces(g):
    n = len(g.p); T = []
    for f in g.f: T += [(f[0], f[1], f[2]), (f[0], f[2], f[3])]
    T = np.array(T); p = np.array(g.p)
    return np.concatenate([p, p * [-1, 1, 1]]), np.concatenate([T, T + n])


def head(raw):
    """a folha do rosto com só as linhas e colunas que fazem os planos: queixo, boca, nariz, pálpebra, sobrancelha, mandíbula"""
    s = Skin(); s.build()
    names, C, q0 = s.h.names, s.C, s.R * s.C
    k = [0, 3, 5, 7, 10, 12, 14, 17, 19, 21, 23, 25, 27]
    cols = [27 - i for i in k[::-1]][:-1] + [27 + i for i in k][:-1]
    first = names.index('jaw')
    at = lambda n, d=0: names.index(n) + d
    rows = [0, 2, 4, 6, first, at('jaw', 2), at('lb'), at('m0'), at('m1'), at('ub'), at('nb'), at('nb', 2), at('tip'), at('tip', 2), at('L'), at('U'), at('crease'), at('br0'), at('br1'), at('top'), at('top', 2), at('top', 4), at('top', 6), s.R - 1]
    keep, ix = [], {}
    def v(i):
        if i // C == s.R - 1 and i < q0: i = (s.R - 1) * C  # o polo é um só
        if i not in ix: ix[i] = len(keep); keep.append(i)
        return ix[i]
    L, U, m0, m1 = s.rows
    f, n = [], len(cols)
    for a, b in zip(rows, rows[1:]):
        for i in range(n):
            c, d = cols[i], cols[(i + 1) % n]
            if a == L and s.h.open[c] | s.h.open[d] and b == U: continue
            if a == m0 and s.mouth[c] and s.mouth[d]: continue
            x = (v(a * C + c), v(b * C + c), v(b * C + d), v(a * C + d))
            f.append((x, i >= n // 2))
    for row, g, down, a, b in s.rims:
        i = [j for j, c in enumerate(g) if c % C in cols]
        for x, y in zip(i, i[1:]): f.append(((v(a[x]), v(b[x]), v(b[y]), v(a[y])), g[x] >= 27))
    p = raw.p[keep]; T = []
    mid = (V(0, .45, -.02) * HH + HO)
    for (a, b, c, d), right in f:
        out = p[[a, b, c, d]].mean(0) - mid
        x, y = (p[a] + p[c]) @ out, (p[b] + p[d]) @ out
        ok = x > y + 1e-7 if right else x >= y - 1e-7
        T += [(a, b, c), (a, c, d)] if ok else [(a, b, d), (b, c, d)]
    T = np.array([t for t in T if len(set(t)) == 3])
    # nas faces do lado as linhas do rosto se juntam em lascas: a metade direita perde as que não fazem plano, e a esquerda é o espelho dela
    pair = {k: i for i, k in enumerate(keep)}
    rim = {}
    for row, g, down, a, b in s.rims:
        for q in (a, b):
            for i, j in zip(range(len(g)), g): rim[(row, down, q is a, j % C)] = q[i]
    back = {v: k for k, v in rim.items()}
    def twin(i):
        k = keep[i]
        if k < q0: return i if k // C == s.R - 1 else pair[k // C * C + (C - k % C) % C]
        r, d, e, c = back[k]; return pair[rim[(r, d, e, (C - c) % C)]]
    to = np.array([twin(i) for i in range(len(keep))])
    x = p[:, 0]
    half = T[(x[T] > -1e-5).all(1) & (x[T].max(1) > 1e-5)]
    fixed = np.zeros(len(p), bool); fixed[[i for i, k in enumerate(keep) if k >= q0 or k // C in (L, U, m0, m1)]] = True
    half = less(p, half, GOAL['head'] // 2, False, 400., fixed)[1]
    T = np.concatenate([half, to[half]])
    T, _, u = used(T, p)
    return Piece('head', raw, p[u], T, exact=np.array(keep)[u])


def apron(raw, name, kind, t):
    """o avental usa os cantos da própria roupa, um pouco para fora: nunca atravessa"""
    g = Cage(); w = Wear.KINDS[kind]['belt']; bib = 'bib' in name
    rows = []
    ys = ROWS[kind]
    for i, y in enumerate(ys):
        if y > w and not bib: break
        r = t.rows[i]
        n = 2 if y > w else 3
        out = .018 if y < w else .026 if y == w and bib else .004 if y == w else .018
        p = [x + unit(x * [1, 0, 1] - SPIN) * out for x in r[:n]]
        if n == 2: p.append(mix(p[1], r[2] + unit(r[2] * [1, 0, 1] - SPIN) * out, .40))
        rows.append(g.add(p))
    low = [np.array(g.p[k]) + (t.lo[i] - g.p[k]) * .72 + unit(np.array(g.p[k]) * [1, 0, 1] - SPIN) * .007 for i, k in enumerate(rows[0])]
    rows.insert(0, g.add(low))
    for a, b in zip(rows, rows[1:]): g.strip(a, b)
    p, f = g.done(center=lambda x: np.array([0, x[1], -.012]))
    return Piece(name, raw, p, f, 1., 'apron')


# ---- o caminho geral: qualquer peça, de qualquer forma -----------------------------------------------------------------------
def less(p, t, goal, move=True, rim=30., fixed=None, loose=False):
    """junta arestas pela que menos muda os planos, até `goal` triângulos; `move` falso só junta num dos dois pontos (níveis de longe)"""
    p, t = np.array(p, float), np.array(t, int)
    K, near, tri = np.zeros((len(p), 4, 4)), [set() for _ in p], [set(x) for x in [()] * len(p)]
    fn = np.cross(p[t[:, 1]] - p[t[:, 0]], p[t[:, 2]] - p[t[:, 0]]); area = np.linalg.norm(fn, axis=1); fn = fn / np.maximum(area, 1e-15)[:, None]
    pl = np.concatenate([fn, -(fn * p[t[:, 0]]).sum(1)[:, None]], 1)
    Q = pl[:, :, None] * pl[:, None, :] * area[:, None, None]
    count = {}
    for i, f in enumerate(t):
        for j in range(3):
            a, b = int(f[j]), int(f[(j + 1) % 3]); K[a] += Q[i]; tri[a].add(i); near[a].add(b); near[b].add(a)
            e = (min(a, b), max(a, b)); count[e] = count.get(e, []) + [i]
    for (a, b), fs in count.items():
        if len(fs) == 1:
            d = p[b] - p[a]; n = np.cross(d, fn[fs[0]]); l = np.linalg.norm(n)
            if l > 1e-12:
                n = n / l; h = np.append(n, -n @ p[a]); h = np.outer(h, h) * (d @ d) * rim; K[a] += h; K[b] += h
    def cost(a, b):
        q = K[a] + K[b]; spots = [p[a], p[b]]
        if move:
            spots.append((p[a] + p[b]) / 2)
            m = q[:3, :3] + np.eye(3) * 1e-9 * np.trace(q)
            try:
                x = np.linalg.solve(m, -q[:3, 3])
                if np.linalg.norm(x - spots[2]) < np.linalg.norm(p[a] - p[b]) * 1.2: spots.append(x)
            except np.linalg.LinAlgError: pass
        e = [np.append(x, 1) @ q @ np.append(x, 1) for x in spots]; i = int(np.argmin(e))
        return e[i] + 1e-9 * ((p[a] - p[b]) ** 2).sum(), spots[i]
    stamp, heap = [0] * len(p), []
    def push(a, b):
        a, b = min(a, b), max(a, b); c, x = cost(a, b); heapq.heappush(heap, (c, a, b, stamp[a], stamp[b], tuple(x)))
    for a in range(len(p)):
        for b in near[a]:
            if a < b: push(a, b)
    alive = len(t)
    while alive > goal and heap:
        c, a, b, sa, sb, x = heapq.heappop(heap)
        if stamp[a] != sa or stamp[b] != sb: continue
        if fixed is not None and (fixed[a] or fixed[b]): continue
        x = np.array(x)
        if not loose and len(near[a] & near[b]) > 2: continue
        bad = False
        for v, o in ((a, b), (b, a)):
            for i in tri[v]:
                if o in t[i]: continue
                f = p[t[i]]; g = f.copy(); g[list(t[i]).index(v)] = x
                n0, n1 = np.cross(f[1] - f[0], f[2] - f[0]), np.cross(g[1] - g[0], g[2] - g[0])
                if n0 @ n1 < (.0 if loose else .25) * np.linalg.norm(n0) * np.linalg.norm(n1): bad = True; break
            if bad: break
        if bad: continue
        keep, gone = (a, b) if move or np.allclose(x, p[a]) else (b, a)
        p[keep] = x; K[keep] = K[a] + K[b]
        for i in list(tri[gone]):
            if keep in t[i]:
                for v in t[i]: tri[v].discard(i)
                t[i] = -1; alive -= 1
            else:
                t[i][list(t[i]).index(gone)] = keep; tri[keep].add(i)
        for v in near[gone]:
            near[v].discard(gone)
            if v != keep: near[v].add(keep); near[keep].add(v)
        near[keep].discard(gone); near[gone] = set(); stamp[gone] += 1; stamp[keep] += 1
        for v in near[keep]: push(keep, v)
    t = t[t[:, 0] >= 0]
    return (p, t) if not move else used(t, p)[1::-1]


def plain(raw, goal, pairs=False):
    if not pairs: return Piece(raw.name, raw, *less(raw.p, raw.t, goal))
    t = raw.t[(raw.p[raw.t][:, :, 0] > 0).all(1)]
    t, p, _ = used(t, raw.p)
    p, t = less(p, t, goal // 2)
    return Piece(raw.name, raw, np.concatenate([p, p * [-1, 1, 1]]), np.concatenate([t, t + len(p)]))


def biggest(p, t):
    """só os volumes que contam: farrapo solto não fica"""
    to = np.arange(len(p))
    while True:
        m = to[t].min(1); new = to.copy()
        for k in range(3): np.minimum.at(new, t[:, k], m)
        if (new == to).all(): break
        to = new
    area = ln(np.cross(p[t[:, 1]] - p[t[:, 0]], p[t[:, 2]] - p[t[:, 0]]))
    sums = np.bincount(to[t[:, 0]], area, len(p))
    return t[sums[to[t[:, 0]]] > sums.max() * .12]


def lump(raw, goal, r=.0115, step=.0088, skin=.0062):
    """cabelo e barba: as mechas soltas viram um volume só, com poucos cantos"""
    s = np.concatenate([raw.p, raw.p[raw.t].mean(1), (raw.p[raw.t[:, 0]] + raw.p[raw.t[:, 1]]) / 2]).astype(F)
    _, i = np.unique(np.round(s / .006).astype(int), axis=0, return_index=True); s = s[i]
    def f(x):
        out = []
        for a in range(0, len(x), 512):
            c = x[a:a + 512]
            out.append(np.sqrt(np.maximum((c * c).sum(1)[:, None] + (s * s).sum(1) - 2 * c @ s.T, 0).min(1)))
        return np.concatenate(out).astype(F) - r
    p, quads = nets(f, s.min(0) - .02, s.max(0) + .02, step, 5)
    p = p - grad(f, p, .003) * (r - skin)  # engorda até fechar os vãos entre as mechas e volta ao tamanho delas
    t = tris(p, quads)
    h = Head()
    deep = np.minimum(h.f((p - HO) / HH), h.neckf((p - HO) / HH)) * HH
    t = t[~(deep[t] < -.003).all(1)]
    t, p, _ = used(t, p)
    t = biggest(p, t)
    p, t = less(p, t, goal, rim=4., loose=True)
    q = Piece(raw.name, raw, p, t)
    d = q.p - (V(0, .50, -.05) * HH + HO)
    q.uv = np.stack([np.abs(np.arctan2(d[:, 0], d[:, 2])) * .11, q.p[:, 1]], -1).astype(F)
    return q


GOAL = dict(head=560, boots=260, shoes=220, ears=88, hat=150)
def cut(job):
    folder, e, made = job
    raw = Raw(folder, e); n = raw.name; kind = n.split('_', 1)[-1]
    if n.startswith(('top_', 'trim_', 'belt_')):
        t = top(raw if n.startswith('top_') else Raw(folder, made['top_' + kind]), kind)
        q = t if n.startswith('top_') else trim(raw, kind, t) if n.startswith('trim_') else belt(raw, kind, t)
    elif n.startswith('pants'): q = pants(raw, 'boots' in n)
    elif n == 'arms': q = arms(raw)
    elif n == 'boot_top': q = boot_top(raw)
    elif n == 'hands': q = hands(raw)
    elif n == 'head': q = head(raw)
    elif n.startswith('apron'): k = n.split('_')[1]; r = Raw(folder, made['top_' + k]); q = apron(r, n, k, top(r, k))
    elif n.startswith('hair'): q = lump(raw, 560 if kind in ('long', 'wavy', 'curls', 'bun', 'tail', 'braid') else 440)
    elif n.startswith('beard'): q = lump(raw, 170, .0110, .0080, .0050)
    elif n in ('eyes', 'teeth'): q = Piece(n, raw, raw.p, raw.t, exact=np.arange(len(raw.p)))
    else: q = plain(raw, next(v for k, v in list(GOAL.items())[::-1] if n.startswith(k)), n in ('boots', 'shoes', 'ears'))
    q.lods = []
    t = q.t
    small = n in ('teeth',) or n.startswith(('trim', 'belt', 'boot_top'))
    for k in ((.45, 0, 0) if small else (.52, .22, .09)):
        goal = int(len(q.t) * k)
        t = less(q.p, t, goal, False, loose=n.startswith(('hair', 'beard')))[1] if goal else np.zeros((0, 3), int)
        if len(t): t = orient(q.p, q.n, t)
        q.lods.append(t)
    return q


if __name__ == '__main__':
    from multiprocessing import Pool
    from mold import write
    src, out, only = sys.argv[1], sys.argv[2], sys.argv[3].split(',') if len(sys.argv) > 3 else None
    info = json.load(open(src + '/index.json')); by = {e['name']: e for e in info['pieces']}
    t0 = time.time()
    with Pool(int(os.environ.get('JOBS', '5'))) as pool:
        made = pool.map(cut, [(src, e, by) for e in info['pieces'] if not only or any(e['name'].startswith(o) for o in only)], 1)
    for q in made: q.w = q.W; print(q.name, len(q.p), len(q.t), [len(l) for l in q.lods])
    index = write(out, made)
    path = out + '/index.json'
    if only and os.path.exists(path):
        old = json.load(open(path))['pieces']; mine = {e['name'] for e in index}; index = [e for e in old if e['name'] not in mine] + index
    json.dump(dict(info, pieces=index), open(path, 'w'))
    print('%.0fs' % (time.time() - t0))
