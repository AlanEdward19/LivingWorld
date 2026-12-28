"""Cabelo e barba em mechas: cada mecha nasce no couro, segue o penteado, pesa e encosta na cabeça sem entrar nela. python hair.py <pasta> [corte]"""
import json, os, sys, time
from mold import *

H0 = Head()
C0 = V(0, .62, -.06)


B0 = Body()
def skull0(p): return smin(H0.f(p), H0.neckf(p), .06)
def skull(p):
    """o que o fio não atravessa: a cabeça, o pescoço e, no cabelo comprido, os ombros"""
    d = smin(H0.f(p), H0.neckf(p), .06)
    if p[:, 1].min() < -.1:
        m = (p * HH + HO).astype(F)
        d = np.minimum(d, (smin(B0.torso(m), B0.arm(m), .03) - .016) / HH)
    return d
def hat(v): return v / max(np.linalg.norm(v), 1e-9)


class Style:
    """comprimento e volume por região, direção do penteado e jeito do fio"""
    def __init__(q, **k):
        q.k = dict(len=.20, vol=.030, width=.075, part=None, comb='side', wave=0., curl=0., strip=0, layers=3, dens=1., gravity=.9, lift=.5, fringe=None, back=None, side_len=None, tex=0, low=.13, segs=6, frizz=0., shell=None)
        q.k.update(k)


STYLES = dict(
    short=Style(len=.24, side_len=.13, back=.17, vol=.030, comb='side', width=.066, lift=.9, layers=3, low=.16, dens=1.35),
    crop=Style(len=.13, side_len=.075, back=.09, vol=.022, comb='fwd', width=.048, lift=.7, layers=3, low=.17, dens=1.4),
    messy=Style(len=.30, side_len=.22, back=.24, vol=.038, comb='side', width=.066, wave=.6, lift=1.1, layers=4, tex=1, low=.13, dens=1.2),
    swept=Style(len=.40, side_len=.30, back=.34, vol=.034, comb='back', width=.080, wave=.25, lift=.9, layers=3, tex=1, low=.10),
    curly=Style(len=.26, side_len=.18, back=.20, vol=.070, comb='out', width=.085, curl=1.1, lift=.8, layers=4, tex=2, low=.13, shell=.030),
    afro=Style(len=.105, side_len=.095, back=.10, vol=.030, comb='out', width=.074, curl=1.4, lift=.7, layers=3, tex=3, low=.12, gravity=.2, dens=1.9, shell=.105, segs=5),
    fringe=Style(len=.34, side_len=.30, back=.30, vol=.022, comb='down', width=.078, fringe=.25, lift=.6, layers=3, low=.08),
    bob=Style(len=.62, side_len=.56, back=.50, vol=.020, comb='down', part=.05, width=.090, wave=.15, lift=.6, layers=3, low=.05, segs=7),
    long=Style(len=1.60, side_len=1.50, back=1.35, vol=.022, comb='down', part=-.04, width=.100, wave=.35, lift=.5, layers=3, tex=0, low=.05, segs=10),
    wavy=Style(len=1.30, side_len=1.22, back=1.10, vol=.030, comb='down', part=.06, width=.105, wave=1., lift=.7, layers=4, tex=1, low=.05, segs=10),
    curls=Style(len=.72, side_len=.70, back=.72, vol=.040, comb='down', part=.0, width=.100, curl=1.2, lift=1.2, layers=4, tex=2, low=.05, segs=9),
    bun=Style(len=.50, vol=.016, comb='tie', width=.085, lift=.25, layers=2, low=.07, segs=7),
    tail=Style(len=.50, vol=.018, comb='tie', width=.085, lift=.25, layers=2, low=.07, segs=7),
    braid=Style(len=.50, vol=.016, comb='tie', width=.085, lift=.25, layers=2, low=.07, segs=7),
    ring=Style(len=.10, side_len=.10, back=.12, vol=.028, comb='down', width=.070, lift=.6, layers=3, low=.12),
    tuft=Style(len=.13, side_len=.07, back=.07, vol=.012, comb='fwd', width=.044, lift=.35, layers=2, low=.20, dens=1.4))
KNOT = dict(bun=V(0, .66, -.475), tail=V(0, .60, -.470), braid=V(0, .40, -.440))


def hairline(name, p):
    """> 0 onde nasce cabelo (alturas de cabeça)"""
    x, y, z = np.abs(p[:, 0]), p[:, 1], p[:, 2]
    zl = np.interp(y, [.10, .30, .42, .52, .60, .68, .76, .82, .88], [-.12, -.09, .045, .100, .140, .200, .250, .300, .40])
    front = y - (.850 - .020 * np.exp(-(x / .07) ** 2) - .055 * ss(.10, .24, x))
    d = np.minimum(np.where(z > .05, np.maximum(front, zl - z), 1.), y - STYLES[name].k['low'] - .10 * ss(-.2, .02, z))
    if name == 'ring': d = np.minimum(d, np.minimum(.735 + .05 * ss(.0, -.3, z) - y, .12 - z))
    ear = ((z + .03) / .075) ** 2 + ((y - .44) / .115) ** 2
    return np.where((ear < 1) & (x > .2), -1, d)


def roots(name, rs):
    """pontos bem espalhados no couro, do alto para baixo"""
    s = STYLES[name].k
    n = int(520 * s['dens'])
    i = np.arange(n) + .5
    ph = np.arccos(1 - 2 * i / n * .92)
    th = np.pi * (1 + 5 ** .5) * i
    d = np.stack([np.sin(ph) * np.sin(th), np.cos(ph), np.sin(ph) * np.cos(th)], -1).astype(F)
    p = raycast(skull, C0, d, .9)
    return p[hairline(name, p) > .004]


def comb(name, p, nrm):
    """para onde o fio vai logo que nasce"""
    s = STYLES[name].k
    x, y, z = p
    if s['comb'] == 'tie': t = KNOT[name] - p
    elif s['comb'] == 'back': t = np.array([x * .7, -.10 - .4 * (z < -.25), -1.])
    elif s['comb'] == 'fwd': t = np.array([x * .8, -.35, .9 if y > .72 else -.15]) if y > .60 else np.array([0, -1, -.15])
    elif s['comb'] == 'side':
        top = float(ss(.68, .84, y))
        a = np.array([1.0 if x > -.12 else -.55, -.10, .42 if z > .05 else -.25])
        t = mix(np.array([0, -1., -.22]), a, top)
    elif s['comb'] == 'out': t = np.array([x, .15 * (y - .5), z + .06]) + nrm * .8
    else:  # cai da risca
        side = 1 if x >= (s['part'] or 0) else -1
        out = float(ss(.62, .95, y))
        t = np.array([side * (.35 + 1.1 * out), -1.1, .20 * (z > .1) - .30 * (z < .05)])
        if s['fringe'] and z > .10 and y > .70 and abs(x) < .20: t = np.array([x * .8, -.5, .9])
    t = np.asarray(t, float)
    return hat(t - nrm * (t @ nrm))


def locks(name, R, N, layer, rs):
    """as linhas do meio das mechas de uma camada: [mechas, k + 1, 3]"""
    s = STYLES[name].k
    n = len(R)
    x, y, z = R.T.astype(float)
    top = ss(.62, .86, y).astype(float)
    L = np.full(n, s['len'])
    if s['side_len']: L = mix(np.where(z > -.18, s['side_len'], s['back']), s['len'], top)
    fringe = (z > .10) & (y > .70) & (np.abs(x) < .20) if s['fringe'] else np.zeros(n, bool)
    L = np.where(fringe, (s['fringe'] or 0) * rs.uniform(.9, 1.1, n), L) * rs.uniform(.86, 1.10, n) * (1 - .10 * layer)
    tie, down, out = s['comb'] == 'tie', s['comb'] == 'down', s['comb'] == 'out'
    if tie: L = ln(KNOT[name] - R) * 1.12
    k = s['segs']
    p = R.astype(float)
    d = np.array([comb(name, r, m) for r, m in zip(R, N)])
    height = s['vol'] * (.35 + .65 * top) * (.45 + .55 * layer)
    ph = rs.uniform(0, 2 * np.pi, n)
    sgn = np.where(x >= (s['part'] or 0), 1, -1)
    if s['shell']: p = p + N * (np.minimum(hairline(name, R) * .75, s['shell']) * (.55 + .2 * layer))[:, None]
    P = [p - N * .012]
    d = unit(d + N * s['lift'] * (1 if out else .12 if down else .45))
    for i in range(k):
        t = (i + 1) / k
        p = p + d * (L / k)[:, None]
        q = p.astype(F)
        dist, g = skull(q).astype(float), grad(skull, q).astype(float)
        want = height * np.sin(np.pi * min(.15 + t * .75, 1)) ** .6 + .006 + .004 * layer
        if down: want = want * (.25 + .75 * float(ss(.0, .5, np.array(t))))
        if tie: want = height * np.sin(np.pi * min(t, .97)) ** .5 + .006 + .004 * layer
        push = np.where(dist < want, want - dist, (want - dist) * .8 if s['comb'] in ('side', 'fwd', 'back', 'tie') else 0)
        if down: push = np.where((dist > want) & (p[:, 1] > .30) & ~fringe, (want - dist) * .6, push)  # nada de alça solta no alto
        p = p + g * push[:, None]
        if down:  # o rosto fica livre
            on = ~fringe & (p[:, 2] > 0) & (p[:, 1] < .80) & (p[:, 1] > -.05)
            free = np.interp(p[:, 1], [-.05, .2, .5, .7, .80], [.20, .275, .300, .270, .14])
            ax = np.abs(p[:, 0]); on &= ax < free
            p = np.where(on[:, None], np.stack([sgn * mix(ax, free, .75), p[:, 1], p[:, 2] - .5 * (free - ax)], -1), p)
        w = s['wave'] * .022 * np.sin(ph + t * 2 * np.pi * (1.6 if s['len'] > .6 else .8)) + s['curl'] * .024 * np.sin(ph + t * 2 * np.pi * (2.2 if s['len'] > .5 else 1.3))
        P.append(p + unit(np.cross(d, g)) * w[:, None] + g * np.abs(w)[:, None] * .4)
        aim = KNOT[name] - p if tie else d * .75 + np.array([0, -1, 0]) * s['gravity'] * (.25 + .9 * t) + g * np.where(dist > .01, 0, .2)[:, None]
        if not tie and s['len'] > .5:  # longe da nuca o fio só cai
            fall = (aim[:, 1] < 0) & (p[:, 1] < .2)
            aim = np.where(fall[:, None], np.stack([aim[:, 0] * .3, 0 * x - 1, aim[:, 2] * .3 - .05], -1), aim)
        aim = aim - g * (np.minimum((aim * g).sum(-1), 0) * (dist < .05))[:, None]
        d = unit(aim)
    return np.stack(P, 1)


def strip(P, width, bend, rs, tex, flip):
    """fita de três colunas, arqueada, que afina na ponta"""
    n = len(P)
    T = unit(np.gradient(P, axis=0))
    q = P.astype(F)
    G = grad(skull, q)
    far = ss(.10, .25, skull(q))[:, None]
    G = unit(G * (1 - far) + unit(q - V(0, .5, -.05)) * far)
    S = unit(np.cross(T, G))
    t = np.linspace(0, 1, n)
    w = width * np.interp(t, [0, .15, .6, 1], [.45, .95, 1., .70])[:, None] * .5
    a = P - S * w - G * bend; b = P; c = P + S * w - G * bend
    p = np.stack([a, b, c], 1).reshape(-1, 3)
    N = unit(np.cross(S, T)); N = N * np.sign((N * G).sum(-1, keepdims=True))
    N = unit(N * .25 + unit(q - V(0, .60, -.06)) * .75)
    nn = np.stack([unit(N - S * .35), N, unit(N + S * .35)], 1).reshape(-1, 3)
    u0 = tex * .25 + .004
    us = np.array([0, .121, .242]) + u0
    if flip: us = us[::-1]
    uv = np.stack([np.tile(us, n), np.repeat(.02 + .96 * t, 3)], -1)
    i = np.arange(n - 1)[:, None] * 3 + np.arange(2)
    a0, a1, b0, b1 = i.ravel(), i.ravel() + 1, i.ravel() + 3, i.ravel() + 4
    tr = np.concatenate([np.stack([a0, b0, b1], -1), np.stack([a0, b1, a1], -1)])
    return p.astype(F), nn.astype(F), uv.astype(F), np.repeat(t, 3), tr


def lods(out):
    """de meia distância: mechas de poucos trechos e sem a coluna do meio; de longe: só as de fora, com um joelho"""
    L, o = ([], []), 0
    for k, (a, *_, depth) in enumerate(out):
        n = len(a) // 3
        for lv, segs in ((0, 3), (1, 2)):
            if lv and (k % 2 if depth > .6 else True): continue
            r = np.unique(np.round(np.linspace(0, n - 1, segs + 1)).astype(int)) * 3 + o
            for i, j in zip(r[:-1], r[1:]): L[lv].extend([(i, j, j + 2), (i, j + 2, i + 2)])
        o += len(a)
    return [np.array(l) for l in L]


class Hair(Part):
    traits = [t for t in FACE if t in ('masc', 'fem', 'child', 'baby', 'aged', 'forehead', 'skull_w', 'brow', 'ear', 'face_w')]
    def __init__(q, name): q.style, q.name = name, 'hair_' + name
    def build(q):
        rs = np.random.RandomState(11)
        s = STYLES[q.style].k
        R = roots(q.style, rs)
        N = grad(skull0, R)
        out = []
        for layer in range(s['layers']):
            pick = np.arange(len(R)) % s['layers'] == layer
            for P in locks(q.style, R[pick], N[pick], layer, rs):
                p, nn, uv, t, tr = strip(P, s['width'] * rs.uniform(.8, 1.25) * (1.1 - .10 * layer), .010, rs, s['tex'], rs.rand() < .5)
                depth = (layer + 1) / s['layers']
                out.append((p, nn, uv, t, tr, rs.uniform(0, 1), depth))
        if q.style in KNOT: out += q.knot(rs)
        p, n, uv, c, T, o = [], [], [], [], [], 0
        q.lods = lods(out)
        base, bn, bu, bt = q.under()
        q.lods = [np.concatenate([l, bt + sum(len(a[0]) for a in out)]) for l in q.lods]
        for a, b, u, t, tr, tone, depth in out:
            d = np.clip(skull(a), 0, .12) / .12
            ao = np.clip((.42 + .58 * depth) * (.55 + .45 * ss(0, .35, t)) + .25 * d, .2, 1)
            p.append(a); n.append(b); uv.append(u); T.append(tr + o); o += len(a)
            c.append(np.stack([np.full(len(a), tone), ao, ss(0, .9, t), np.full(len(a), depth)], -1))
        p.append(base); n.append(bn); uv.append(bu); T.append(bt + o); c.append(np.tile(V(.4, .62, .5, 0), (len(base), 1)))
        p, n, uv, c, T = [np.concatenate(v) for v in (p, n, uv, c, T)]
        q.lp = p.astype(F)
        # cada ponto anda com o couro mais perto dele
        q.near = q.skin(p)
        q.p0 = (p * HH + HO).astype(F)
        q.n0 = n
        W = np.zeros((len(p), len(BONES)), F)
        low = ss(.05, -.45, p[:, 1])  # o cabelo comprido acompanha o pescoço e as costas
        W[:, B['head']] = 1 - low; W[:, B['neck']] = low * .55; W[:, B['chest']] = low * .45
        return q.p0, n, T, uv, c, W
    def under(q):
        """a base cheia rente ao couro: entre uma mecha e outra não se vê pele; no crespo é ela que dá o volume"""
        s = STYLES[q.style].k
        A, L = 34, 15
        ph, th = np.meshgrid(np.linspace(.02, 2.25, L), np.arange(A) / A * 2 * np.pi, indexing='ij')
        d = np.stack([np.sin(ph) * np.sin(th), np.cos(ph), np.sin(ph) * np.cos(th)], -1).reshape(-1, 3).astype(F)
        r = raycast(skull0, C0, d, .9)
        h = hairline(q.style, r)
        top = ss(.62, .86, r[:, 1])
        e = np.minimum(np.clip(h, 0, 1) * .75, s['shell'] or min(s['vol'] * .30 * (.35 + .65 * top).max(), .012))
        if s['shell']: e = e * (1 + .10 * np.sin(th.ravel() * 7 + ph.ravel() * 5) * np.sin(ph.ravel() * 9 + 1))
        g = grad(skull0, r)
        p = r + g * (e + .003 * ss(0, .02, h))[:, None]
        i, k = np.meshgrid(np.arange(L - 1), np.arange(A), indexing='ij')
        a, b = (i * A + k).ravel(), (i * A + (k + 1) % A).ravel()
        t = np.concatenate([np.stack([a, a + A, b + A], -1), np.stack([a, b + A, b], -1)])
        t = t[(h[t] > .006).all(1)]
        if q.style in KNOT:
            v = r - KNOT[q.style]; uv = np.stack([np.arctan2(v[:, 0], v[:, 1]) * .35, ln(v)], -1)
        else: uv = np.stack([th.ravel() * .55, ph.ravel() * .35 + .1], -1)
        n = unit(g * .4 + unit(p - V(0, .60, -.06)) * .6)
        u = np.unique(t); re = -np.ones(len(p), int); re[u] = np.arange(len(u))
        return p[u].astype(F), n[u].astype(F), uv[u].astype(F), re[t]
    def skin(q, p):
        A = H0.sheet()[5:]
        q.shape0 = A.reshape(-1, 3)
        idx = []
        for i in range(0, len(p), 400): idx.append(np.argsort(((p[i:i + 400, None] - q.shape0[None]) ** 2).sum(-1), 1)[:, :4])
        idx = np.concatenate(idx)
        d = 1 / (ln(p[:, None] - q.shape0[idx]) + .02) ** 2
        return idx, d / d.sum(1, keepdims=True)
    def rest(q, tr):
        if not tr: return q.p0, q.n0
        A = (lambda h: h.warp(h.sheet()))(Head(**tr))[5:].reshape(-1, 3) - q.shape0
        i, w = q.near
        return (q.p0 + (A[i] * w[..., None]).sum(1) * HH).astype(F), q.n0
    def knot(q, rs):
        """coque, rabo e trança: fitas em volta e ao longo de um eixo"""
        out, k = [], KNOT[q.style]
        def ribbon(P, w, tone, tex=0):
            p, n, uv, t, tr = strip(np.asarray(P, float), w, .010, rs, tex, False)
            c = np.asarray(P, float).mean(0) if q.style == 'bun' else None
            return p, n, uv, t, tr, tone, .95
        if q.style == 'bun':
            for j in range(26):
                a0, tilt = rs.uniform(0, 6.28), rs.uniform(-1.1, 1.1)
                r = .098 * rs.uniform(.80, 1.0)
                th = np.linspace(0, 2.4, 7) + a0
                e = np.stack([np.cos(th), np.sin(th) * np.cos(tilt), np.sin(th) * np.sin(tilt)], -1)
                c = k + V(0, .012, -.045)
                P = c + e * V(r * 1.05, r, r * .88)
                p, n, uv, t, tr, tone, d = ribbon(P, .058, rs.uniform(0, 1))
                n = unit(p - c).astype(F)
                # a fita encara para fora do coque
                T = unit(np.gradient(P, axis=0)); S = unit(np.cross(T, unit(P - c)))
                w = .029
                p = np.stack([P - S * w - unit(P - c) * .008, P, P + S * w - unit(P - c) * .008], 1).reshape(-1, 3).astype(F)
                out.append((p, n, uv, t * .4 + .4, tr, tone, .9))
        else:
            long = .95 if q.style == 'tail' else .98
            for j in range(30 if q.style == 'tail' else 42):
                n = 9
                t = np.linspace(0, 1, n)
                if q.style == 'tail':
                    a = rs.uniform(0, 6.28); r = .050 * np.sqrt(rs.uniform(.1, 1))
                    grow = np.interp(t, [0, .12, .45, 1], [.35, .9, 1.15, .35])
                    c = np.stack([.012 * np.sin(5 * t + a), k[1] - long * t * (.95 + .05 * np.cos(a)) + .05 * np.sin(np.pi * np.clip(t * 4, 0, 1)), k[2] - .060 * np.sin(np.pi * np.clip(t * 1.4, 0, 1)) + .05 * t], -1)
                    P = c + np.stack([np.cos(a) * r * grow, 0 * t, np.sin(a) * r * grow], -1)
                    w = .062
                else:  # três cordas que se cruzam
                    strand = j % 3
                    ph = strand * 2 * np.pi / 3
                    turns = 5.5
                    n = 28; t = np.linspace(0, 1, n)
                    amp = np.interp(t, [0, .1, .8, 1], [.018, .032, .024, .008])
                    a = rs.uniform(0, 6.28); r = .020 * np.interp(t, [0, .1, .85, 1], [.8, 1, .8, .5])
                    c = np.stack([amp * np.sin(turns * 2 * np.pi * t + ph), k[1] - .78 * t, k[2] - .020 - .012 * np.sin(np.pi * t) + amp * .55 * np.sin(2 * (turns * 2 * np.pi * t + ph))], -1)
                    P = c + np.stack([np.cos(a) * r, 0 * t, np.sin(a) * r], -1)
                    w = .034
                p, nn, uv, tt, tr = strip(P, w, .006, rs, 0, rs.rand() < .5)
                mid = np.repeat(c, 3, 0)
                nn = unit(p - mid + 1e-5).astype(F)
                T = unit(np.gradient(P, axis=0)); G = unit(P - c + 1e-5); S = unit(np.cross(T, G))
                p = np.stack([P - S * w / 2 - G * .005, P, P + S * w / 2 - G * .005], 1).reshape(-1, 3).astype(F)
                out.append((p, nn, uv, tt * .7 + .3, tr, rs.uniform(0, 1), .55 + .45 * rs.rand()))
        return out


class Beard(Hair):
    """barba comprida: mechas curtas por cima da barba pintada"""
    KINDS = dict(full=.10, long=.30)
    traits = [t for t in FACE if t in ('masc', 'aged', 'jaw', 'chin', 'chin_w', 'chin_l', 'cheekfat', 'long', 'face_w', 'mid', 'mouth_w', 'lip', 'skull_w', 'cheek')]
    def __init__(q, name): q.style, q.name = name, 'beard_' + name
    def build(q):
        rs = np.random.RandomState(4)
        size = q.KINDS[q.style]
        P0, out = [], []
        for y in np.arange(-.03, .34, .021):
            for x in np.arange(-.27, .271, .027): P0.append((x + rs.uniform(-.010, .010), y + rs.uniform(-.008, .008)))
        P0 = np.array(P0)
        r = raycast(H0.f, np.stack([0 * P0[:, 0], P0[:, 1], 0 * P0[:, 0] - .05], -1), unit(np.stack([P0[:, 0], 0 * P0[:, 0], np.sqrt(np.clip(.33 ** 2 - P0[:, 0] ** 2, .02, 1))], -1)), .8)
        x, y, z = np.abs(r[:, 0]), r[:, 1], r[:, 2]
        top = np.interp(x, [0, .045, .10, .17, .235, .30], [.150, .150, .195, .255, .310, .45])
        ly = H0.mouth_line(x)
        reg = (y < top) | ((y > ly + .040) & (y < .315) & (x < .115))
        reg &= ~((np.abs(y - ly) < .036) & (x < H0.mw * 1.02))
        r = r[reg]; N = grad(H0.f, r)
        for a, n in zip(r, N):
            m = a[1] > .235 and abs(a[0]) < .12
            L = (.075 if m else size * (.55 + .75 * ss(.16, .0, a[1]) * ss(.22, .05, abs(a[0])))) * rs.uniform(.8, 1.15)
            d = hat(np.array([np.sign(a[0]) * (1.1 if m else .10), -1. if not m else -.55, .15]) + n * .35)
            P, p = [a - n * .008], a.astype(float)
            for i in range(4):
                p = p + d * L / 4
                q_ = p[None].astype(F); dist = float(H0.f(q_)[0]); g = grad(H0.f, q_)[0]
                want = .010 + .012 * np.sin(np.pi * (i + 1) / 5) + (.016 if size > .2 else .006)
                if dist < want: p = p + g * (want - dist)
                P.append(p.copy()); d = hat(d + np.array([-p[0] * .8 * (size > .2), -.35, 0]))
            p, nn, uv, t, tr = strip(np.array(P), .037 * rs.uniform(.8, 1.2), .005, rs, 0, rs.rand() < .5)
            out.append((p, nn, uv, t, tr, rs.uniform(0, 1), rs.uniform(.6, 1)))
        p, n, uv, c, T, o = [], [], [], [], [], 0
        q.lods = lods(out)
        for a, b, u, t, tr, tone, depth in out:
            p.append(a); n.append(b); uv.append(u); T.append(tr + o); o += len(a)
            c.append(np.stack([np.full(len(a), tone), np.clip(.55 + .45 * t, 0, 1) * (.7 + .3 * depth), .2 + .7 * t, np.full(len(a), depth)], -1))
        p, n, uv, c, T = [np.concatenate(v) for v in (p, n, uv, c, T)]
        q.near, q.p0, q.n0 = q.skin(p), (p * HH + HO).astype(F), n
        W = np.zeros((len(p), len(BONES)), F)
        j = ss(.245, .215, p[:, 1]); W[:, B['jaw']] = j; W[:, B['head']] = 1 - j
        return q.p0, n, T, uv, c, W


class Hat(Hair):
    """chapéus que seguem o crânio: touca de pano, palha, boné de feltro e capuz"""
    KINDS = ('coif', 'straw', 'felt', 'hood')
    traits = [t for t in FACE if t in ('masc', 'fem', 'child', 'baby', 'aged', 'forehead', 'skull_w', 'neck', 'face_w')]
    def __init__(q, name): q.style, q.name = name, 'hat_' + name
    def rows(q):
        """perfil: (altura, folga do crânio, dobra) por linha, da borda ao alto"""
        k = q.style
        if k == 'coif': return [(None, e, .0) for e in (.020, .030, .036, .042, .050, .058, .062, .062)]
        if k == 'straw': return [(.735, .34, 0), (.752, .22, 0), (.765, .10, 0), (.770, .030, 0), (.815, .034, 0), (.87, .036, 0), (.96, .040, 0), (1.05, .050, 0), (1.085, -.02, 0)]
        if k == 'felt': return [(.725, .022, 0), (.76, .036, 0), (.80, .040, 0), (.85, .085, 0), (.92, .105, 0), (.99, .080, 0), (1.05, .030, 0), (1.075, -.06, 0)]
        return [(None, e, .0) for e in (.050, .060, .066, .070, .074, .078, .080, .080)]
    def build(q):
        C = 36
        th = np.linspace(0, 2 * np.pi, C, endpoint=False)
        R = q.rows()
        P = []
        flat = np.stack([np.sin(th), 0 * th, np.cos(th)], -1).astype(F)
        cov = q.style in ('coif', 'hood')
        for i, (y, e, _) in enumerate(R):
            if cov:  # da linha da testa, passando atrás da orelha, à nuca
                a = np.abs((th + np.pi) % (2 * np.pi) - np.pi)
                low = np.interp(np.degrees(a), [0, 30, 55, 75, 95, 130, 180], [.80, .775, .69, .50, .22, .02, -.02] if q.style == 'coif' else [.86, .83, .70, .40, .05, -.10, -.14])
                t = i / (len(R) - 1)
                c = V(0, .60, -.08)
                y0 = np.stack([.30 * np.sin(th), low - .60, .36 * np.cos(th)], -1); d0 = unit(y0)
                up = np.array([0, 1, -.15 if q.style == 'coif' else -.55])
                ang = t ** 1.0
                d = unit(d0 * (1 - ang) * 1.0 + up * ang * 1.0 + 1e-6)
                s = raycast(skull0, c, d.astype(F), 1.1)
                p = s + grad(skull0, s) * e
                if q.style == 'hood': p = p + np.outer(np.sin(np.pi * t) * np.clip(-np.cos(th), 0, 1), [0, .0, -.05]) + V(0, .02 * t, -.05 * t)
            else:
                yy = min(y, .97)
                s = raycast(skull0, V(0, min(yy, .93), -.07), flat, .7)
                r = ln(s - V(0, min(yy, .93), -.07))
                r = (np.maximum(r, .10) if y < .9 else r * (1 - .3 * ss(.93, 1.08, y))) + e
                dip = 0
                if q.style == 'straw' and i < 3: dip = -.030 * np.cos(2 * th) * (3 - i) / 3 - .010 * (3 - i)
                if q.style == 'felt' and i >= 3: dip = .035 * np.sin(th + .8) * (i - 2) / 5
                p = np.stack([np.sin(th) * r, np.full(C, y) + dip, -.07 + np.cos(th) * r], -1)
                p = p + np.outer(p[:, 2] * 0 + 1, [0, 0, .0]); p[:, 1] += .09 * (p[:, 2] + .07) * .5  # um pouco para trás
            P.append(p)
        n = len(P)
        pole = P[-1].mean(0)[None] + (V(0, .012, 0) if not cov else 0)
        p = np.concatenate(P + [pole]).astype(F)
        T = []
        for r in range(n - 1):
            for k in range(C):
                j = (k + 1) % C; a, b = r * C, (r + 1) * C
                T += [(a + k, b + k, b + j), (a + k, b + j, a + j)]
        T += [((n - 1) * C + k, (n - 1) * C + (k + 1) % C, n * C) for k in range(C)]
        T = np.array(T)
        fn = face_normals(p, T); mid = V(0, .6, -.07)
        if (fn * (p - mid)).sum() < 0: fn = -fn
        q.lp = p; q.near = q.skin(p)
        q.p0, q.n0 = (p * HH + HO).astype(F), fn
        W = np.zeros((len(p), len(BONES)), F)
        low = ss(.02, -.20, p[:, 1]) * .6
        W[:, B['head']], W[:, B['neck']] = 1 - low, low
        row = np.minimum(np.arange(len(p)) // C, n - 1)
        ao = np.interp(row, [0, 1, 3], [.80, .95, 1.]) if cov else np.where(row == 3, .55, 1.)
        band = row < 0
        c = np.stack([np.where(band, PARTS['leather'], PARTS['hat']) / 16, ao, 0 * ao + .1, 0 * ao + (.5 if cov else .15)], -1)
        uv = np.stack([np.tile(np.abs((th + np.pi) % (2 * np.pi) - np.pi), n).tolist() + [0], np.concatenate([np.repeat(np.arange(n) / n * .25, C), [.25]])], -1)
        q.lods = []
        return q.p0, q.n0, orient(q.p0, fn, T), uv * V(.13, 1), c, W


def job(a):
    kind, name = a
    q = dict(hair=Hair, beard=Beard, hat=Hat)[kind](name)
    q.base()
    for t in q.traits:
        r = q.trait(t)
        if r is not None: q.m[t] = r
    return q


if __name__ == '__main__':
    from multiprocessing import Pool
    out, only = sys.argv[1], sys.argv[2].split(',') if len(sys.argv) > 2 else None
    todo = [('hair', n) for n in STYLES] + [('beard', n) for n in Beard.KINDS] + [('hat', n) for n in Hat.KINDS]
    todo = [t for t in todo if not only or t[1] in only]
    t0 = time.time()
    with Pool(min(6, len(todo))) as pool: L = pool.map(job, todo, 1)
    for q in L:
        if hasattr(q, 'shape0'): del q.shape0
    index = write(out, L)
    path = f'{out}/index.json'
    info = json.load(open(path))
    new = {p['name'] for p in index}
    info['pieces'] = [p for p in info['pieces'] if p['name'] not in new] + index
    json.dump(info, open(path, 'w'))
    print(' '.join('%s:%d' % (q.name, len(q.t)) for q in L), '%.0fs' % (time.time() - t0))
