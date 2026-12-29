"""Cabelo e barba esculpidos: volume contínuo no rumo do penteado, que pesa e encosta na cabeça sem entrar nela. python hair.py <pasta> [corte]"""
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
    """o penteado em dados: de onde o fio parte (`pole`), até onde vai (`fall`: testa, lado, nuca), o volume e as mechas esculpidas"""
    def __init__(q, **k):
        q.k = dict(pole=(0, .93, -.22), part=None, vol=.040, side=.55, fall=(0, 0, 0), low=.14, wave=0., curl=0., lump=0., locks=60, wide=.075, high=.013, over=.10, drift=.0, comb=None, cols=72, puff=0., taper=0., flick=0.)
        q.k.update(k)


STYLES = dict(
    short=Style(pole=(.07, .92, -.20), vol=.062, side=.36, comb='side', locks=92, wide=.074, high=.026, over=.05, low=.19, taper=.30, flick=.034),
    crop=Style(pole=(0, .92, -.20), vol=.024, side=.45, locks=96, wide=.050, high=.012, over=.05, low=.21, taper=.26, flick=.012),
    messy=Style(pole=(.05, .92, -.20), vol=.070, side=.50, fall=(.12, .07, .05), locks=112, wide=.078, high=.030, over=.10, wave=.5, comb='mess', low=.17, taper=.22, flick=.055),
    swept=Style(pole=(0, .60, -.47), vol=.060, side=.42, locks=84, wide=.080, high=.018, over=.05, wave=.3, low=.17, taper=.26, flick=.016),
    curly=Style(vol=.090, side=.52, taper=.26, lump=.026, curl=.9, locks=120, wide=.070, high=.030, over=.12, low=.15),
    afro=Style(pole=(0, .95, -.10), vol=.155, side=.92, lump=.020, curl=1., locks=0, low=.13, cols=96),
    fringe=Style(vol=.040, side=.7, fall=(.21, .13, .06), locks=84, wide=.076, high=.018, over=.07, low=.14, taper=.18, flick=.018),
    bob=Style(part=.05, vol=.046, side=.8, fall=(.38, .40, .26), locks=66, wide=.088, high=.020, over=.05, low=.05, puff=.02, flick=.022),
    long=Style(part=-.04, vol=.040, side=.8, fall=(1.18, 1.22, 1.15), locks=60, wide=.105, high=.017, over=.03, wave=.25, low=.05),
    wavy=Style(part=.06, vol=.052, side=.85, fall=(.92, .98, .95), locks=70, wide=.110, high=.018, over=.04, wave=1., low=.05, puff=.02),
    curls=Style(part=.0, vol=.066, side=.9, fall=(.44, .48, .50), locks=110, wide=.085, high=.030, over=.06, wave=1.2, curl=.8, lump=.014, low=.05, puff=.05),
    bun=Style(pole=(0, .66, -.475), vol=.026, side=.8, locks=52, wide=.085, high=.007, over=-.02, low=.17),
    tail=Style(pole=(0, .56, -.462), vol=.030, side=.8, locks=52, wide=.085, high=.008, over=-.02, low=.17),
    braid=Style(pole=(0, .44, -.430), vol=.028, side=.8, locks=52, wide=.085, high=.008, over=-.02, low=.15),
    ring=Style(vol=.034, side=1., locks=44, wide=.065, high=.011, over=.03, low=.17),
    tuft=Style(vol=.020, side=.7, locks=50, wide=.055, high=.010, over=.06, low=.20))
KNOT = dict(bun=V(0, .66, -.475), tail=V(0, .56, -.462), braid=V(0, .40, -.415))


def hairline(name, p):
    """> 0 onde nasce cabelo (alturas de cabeça)"""
    x, y, z = np.abs(p[:, 0]), p[:, 1], p[:, 2]
    zl = np.interp(y, [.10, .30, .42, .52, .60, .68, .76, .82, .88], [-.12, -.09, .045, .100, .140, .200, .250, .300, .40])
    front = y - (.850 - .020 * np.exp(-(x / .07) ** 2) - .055 * ss(.10, .24, x))
    d = np.minimum(np.where(z > .05, np.maximum(front, zl - z), 1.), y - STYLES[name].k['low'] - .10 * ss(-.2, .02, z))
    if name == 'ring': d = np.minimum(d, np.minimum(.735 + .05 * ss(.0, -.3, z) - y, .12 - z))
    ear = ((z + .03) / .075) ** 2 + ((y - .44) / .115) ** 2
    return np.where((ear < 1) & (x > .2), -1, d)


def ripple(a, seed):
    """um tremor suave por coluna, sem emenda na volta"""
    r = np.random.RandomState(seed)
    return sum(r.uniform(.4, 1) / (k ** .6) * np.sin(a * k + r.uniform(0, 6.28)) for k in (3, 5, 9, 14, 23)) / 2.2


def ear_room(p):
    """o cabelo que cobre a orelha passa por fora dela"""
    return .075 * np.exp(-((p[:, 2] + .03) / .10) ** 2 - ((p[:, 1] - .44) / .14) ** 2) * (np.abs(p[:, 0]) > .15)


def drop(p, d, L, k, want, free, wave, rs, col):
    """a parte que cai: do contorno do couro para baixo, por fora da cabeça e dos ombros, sem entrar no rosto. [colunas, k, 3]"""
    out, sgn, ahead = [], np.where(p[:, 0] >= 0, 1, -1), p[:, 2] > -.02
    p, d = p.astype(float), unit(d.astype(float))
    for i in range(k):
        t = (i + 1) / k
        p = p + d * (L / k)[:, None]
        q = p.astype(F)
        dist, g = skull(q).astype(float), grad(skull, q).astype(float)
        w = want * (1 - .45 * t) + ear_room(p) + .010
        high = p[:, 1] > .42
        p = p + g * np.where(dist < w, np.where(p[:, 1] > .10, w - dist, 0), np.where(high, (w - dist) * .55, 0))[:, None]
        for _ in range(4):  # nos ombros o cabelo vai para as costas ou para a frente, não se espalha por cima deles
            low = p[:, 1] < .12
            if not low.any(): break
            q = p.astype(F); dist = skull(q).astype(float); g = grad(skull, q).astype(float)
            way = unit(g * np.array([.15, 0, 1.]) + np.stack([0 * sgn, 0 * sgn, np.where(ahead, 1., -1.)], -1) * .8)
            p = p + way * np.where(low & (dist < .02), .02 - dist, 0)[:, None]
        on = free & (p[:, 2] > 0) & (p[:, 1] < .80) & (p[:, 1] > -.05)
        room = np.interp(p[:, 1], [-.05, .2, .5, .7, .80], [.21, .285, .305, .265, .14])
        ax = np.abs(p[:, 0]); on &= ax < room
        p = np.where(on[:, None], np.stack([sgn * mix(ax, room, .8), p[:, 1], p[:, 2] - .5 * (room - ax)], -1), p)
        out.append(p.copy())
        fall = p[:, 1] < .35
        aim = d * .55 + np.array([0, -1., 0]) * (.35 + .9 * t) + np.where(fall[:, None], np.array([0, -.8, 0]), 0)
        aim = np.where(fall[:, None], aim * np.array([.35, 1, .35]), aim)
        aim = aim - g * (np.minimum((aim * g).sum(-1), 0) * (dist < .06))[:, None]
        d = unit(aim)
    out = np.stack(out, 1)
    if wave:  # a onda corre igual nas vizinhas: o cabelo ondula em massa
        t = np.linspace(0, 1, k)[None]
        ph = (col[:, None] * 2.0 + t * np.maximum(L, .3)[:, None] * 13)
        q = out.reshape(-1, 3).astype(F); g = grad(skull, q).reshape(out.shape)
        out = out + g * (np.sin(ph) * .5 + .5)[..., None] * .034 * wave * np.minimum(t * 3, 1)[..., None]
    return out


def flat_normals(P, ring):
    """a normal de uma folha [colunas, linhas, 3]"""
    a = np.roll(P, -1, 0) - np.roll(P, 1, 0) if ring else np.gradient(P, axis=0)
    b = np.gradient(P, axis=1)
    n = np.cross(b, a)
    bad = ln(n) < 1e-9
    n = unit(n + 1e-12)
    n[bad] = 0
    return n


def thin(n, sides, level, style, j):
    """a corda do coque, do rabo e da trança de longe: menos anéis e menos lados, sobre os mesmos vértices"""
    if style == 'tail' and j >= (3, 1)[level]: return np.zeros((0, 3), int)
    ri = np.unique(np.round(np.linspace(0, n - 1, dict(bun=(9, 6), braid=(12, 8), tail=(8, 5))[style][level])).astype(int))
    ci = np.unique(np.round(np.linspace(0, sides, (6, 4)[level])).astype(int))
    w, t = sides + 1, []
    for a, b in zip(ri, ri[1:]):
        for c, d in zip(ci, ci[1:]): t += [(a * w + c, b * w + c, b * w + d), (a * w + c, b * w + d, a * w + d)]
    return np.array(t)


class Hair(Part):
    """cabelo esculpido: uma folha contínua que veste o couro no rumo do penteado e, por cima, mechas largas de ponta fina. Sem transparência."""
    traits = [t for t in FACE if t in ('masc', 'fem', 'child', 'baby', 'aged', 'forehead', 'skull_w', 'brow', 'ear', 'face_w', 'neck')]
    def __init__(q, name): q.style, q.name = name, 'hair_' + name
    def paths(q):
        """as colunas: de onde o fio parte até o fim do couro. Devolve pontos no couro [C, R, 3], o fim de cada uma e a volta fechada ou não"""
        s = STYLES[q.style].k
        C, M, R = s['cols'], 56, 12
        if s['part'] is None:
            a = hat(V(*s['pole']) - C0)
            e1 = hat(np.cross(np.array([1., 0, 0]), a)); e2 = np.cross(a, e1)
            th = np.arange(C) / C * 2 * np.pi
            far = np.outer(np.cos(th), e1) + np.outer(np.sin(th), e2)
            ang = np.linspace(.02, 2.95, M)
            D = np.cos(ang)[None, :, None] * a + np.sin(ang)[None, :, None] * far[:, None]
            ring = True
        else:  # duas cortinas, da risca para cada lado
            half = C // 2
            t = np.linspace(0, 1, half)
            S = np.stack([np.full(half, s['part']), 0 * t, np.interp(t, [0, .55, 1], [.27, -.05, -.24])], -1)
            S[:, 1] = np.interp(S[:, 2], [-.24, 0, .15, .27], [.93, .99, .97, .86])
            th = np.interp(t, [0, .35, 1], np.radians([58, 92, 180]))
            D = []
            for sg in (-1, 1):
                a0 = unit(S - C0)
                a1 = np.stack([sg * np.sin(th) * .92, np.full(half, -.62), np.cos(th) * .92], -1)
                a1[:, 0] = np.where(th > 3.1, sg * .02, a1[:, 0]); a1 = unit(a1)
                w = np.arccos(np.clip((a0 * a1).sum(-1), -1, 1))[:, None, None]
                u = np.linspace(0, 1, M)[None, :, None]
                d = (np.sin((1 - u) * w) * a0[:, None] + np.sin(u * w) * a1[:, None]) / np.sin(w)
                D.append(d if sg < 0 else d[::-1])
            D = np.concatenate(D); ring = False
        r = raycast(skull0, C0, D.reshape(-1, 3).astype(F), .9)
        h = hairline(q.style, r)
        ear = (((r[:, 2] + .03) / .085) ** 2 + ((r[:, 1] - .44) / .125) ** 2 < 1) & (np.abs(r[:, 0]) > .2)
        h = np.where(ear & (r[:, 1] > STYLES[q.style].k['low'] + .06), .01, h).reshape(C, M)  # a coluna passa por trás da orelha e segue
        go = h > .004 + (.009 * ripple(np.arange(C) * 2.9, 4) + .009 * ripple(np.arange(C) / C * 6.283, 6))[:, None] * (s['part'] is None)
        if s['part'] is not None:  # as da frente descem rente à testa antes de entrar no couro da têmpora
            y = r[:, 1].reshape(C, M)
            go = go | (y > .66)
        first = np.where(go.any(1), go.argmax(1), 0)
        after = ~go & (np.arange(M)[None] > first[:, None])
        last = np.where(after.any(1), after.argmax(1) - 1, M - 1)
        # o ponto exato do contorno, entre as duas amostras
        i = np.arange(C); n1 = np.minimum(last + 1, M - 1)
        ha, hb = h[i, last], h[i, n1]
        last = last + np.where((ha > .004) & (hb < .004) & (hb > -.5), (ha - .004) / np.maximum(ha - hb, 1e-6), 0)
        if q.style in ('bun', 'tail', 'braid', 'swept'): first = first * 0
        t = np.linspace(0, 1, R) ** .85
        at = first[:, None] + (last - first)[:, None] * t[None]
        k = np.clip(at.astype(int), 0, M - 2); f = (at - k)[..., None]
        d = unit(np.take_along_axis(D, k[..., None], 1) * (1 - f) + np.take_along_axis(D, k[..., None] + 1, 1) * f)
        p = raycast(skull0, C0, d.reshape(-1, 3).astype(F), .9).reshape(C, R, 3).astype(float)
        return p, ring
    def sheet(q, rs):
        s = STYLES[q.style].k
        B_, ring = q.paths()
        C, R = B_.shape[:2]
        col = np.arange(C) / C * 2 * np.pi
        G = grad(skull0, B_.reshape(-1, 3).astype(F)).reshape(C, R, 3).astype(float)
        seg = np.concatenate([np.zeros((C, 1)), np.cumsum(ln(np.diff(B_, axis=1)), 1)], 1)
        end = seg[:, -1:] - seg
        x, y, z = B_[..., 0], B_[..., 1], B_[..., 2]
        top = ss(.55, .86, y)
        E = B_[:, -1]
        front = (E[:, 2] > .08) & (E[:, 1] > .66)
        back = E[:, 2] < -.18
        L = np.where(front, s['fall'][0], np.where(back, s['fall'][2], s['fall'][1])).astype(float)
        for _ in range(3): L = (np.roll(L, 1) + L + np.roll(L, -1)) / 3 if ring else np.concatenate([L[:1], (L[:-2] + L[1:-1] + L[2:]) / 3, L[-1:]])
        L = L * (1 + .10 * ripple(col, 5))
        falls = L > .03
        vol = s['vol'] * (s['side'] + (1 - s['side']) * top)
        if q.style in KNOT: vol = vol * (1 + .10 * ripple(col, 3))[:, None]
        round_ = lambda d, w: np.sqrt(np.clip(1 - (1 - np.clip(d / w, 0, 1)) ** 2, 0, 1))
        edge = round_(end, max(s['vol'] * 1.25, .05))
        keep = np.where(falls, np.where(front, .45, .85), 0)[:, None]
        e = vol * np.maximum(edge, keep)
        if s['part'] is not None:
            e = e * (.30 + .70 * round_(seg, .10))
            side = np.minimum(np.arange(C), np.arange(C)[::-1])[:, None]  # a borda da frente afina
            e = e * (.35 + .65 * np.clip(side / 4, 0, 1))
        if q.style == 'ring': e = e * round_(seg, .06)
        if s['taper']:  # curto dos lados e na nuca: o volume é do alto e some até a pele, sem a beira de capacete
            back = ss(.10, -.10, E[:, 2])[:, None]
            e = e * (1 - back * .82 * (1 - ss(0, s['taper'], end)))
        ear = np.exp(-((z + .03) / .07) ** 2 - ((y - .44) / .11) ** 2) * (np.abs(x) > .2)
        e = e * (1 - np.where(falls[:, None], .3, .9) * np.clip(ear * 1.6, 0, 1))
        P = B_ + G * (e + .002)[..., None]
        if s['lump']:
            f = P.reshape(-1, 3); a = 26. if q.style == 'afro' else 17.
            m = np.sin(f[:, 0] * a + 1.3 * np.sin(f[:, 1] * a * .7)) * np.sin(f[:, 1] * a + 1.1 * np.sin(f[:, 2] * a * .8)) + .6 * np.sin(f[:, 2] * a * 1.1 + 2 * np.sin(f[:, 0] * a * .5))
            P = P + G * (s['lump'] * m.reshape(C, R) * edge * (1 - ss(-.05, -.20, z) * ss(.55, .40, y)))[..., None]  # na nuca sem caroço: o côncavo dobrava
        # no côncavo da nuca o volume empurra uma linha por cima da outra e a folha dobrava, um traço preto atravessado: ela alisa e só desce
        low = ss(-.12, -.28, z[:, 1:-1]) * ss(.50, .36, y[:, 1:-1])
        for _ in range(6): P[:, 1:-1] = P[:, 1:-1] * (1 - .6 * low[..., None]) + (P[:, :-2] + P[:, 2:]) * .5 * (.6 * low[..., None])
        for r in range(1, R):
            step = B_[:, r] - B_[:, r - 1]; got = P[:, r] - P[:, r - 1]
            short = np.maximum(.35 - (got * step).sum(-1) / np.maximum((step * step).sum(-1), 1e-9), 0) * ss(-.10, -.20, z[:, r]) * ss(.55, .45, y[:, r])
            P[:, r] += step * short[:, None]
        q.R = R
        if falls.any():
            K = 5 if max(s['fall']) < .3 else 8 if max(s['fall']) < .7 else 11
            d0 = unit(P[:, -1] - P[:, -2]) * .6 + np.array([0, -.5, 0])
            want = np.maximum(e[:, -1], .012) + s['puff']
            tail = drop(P[:, -1], d0, np.where(falls, L, 0.), K, want, ~front | (s['part'] is not None), s['wave'], rs, col)
            if s['lump']:
                f = tail.reshape(-1, 3); g = grad(skull, f.astype(F)).astype(float)
                tail = tail + (g * (s['lump'] * np.sin(f[:, 1] * 24 + np.repeat(col, K) * 9) * np.sin(np.repeat(col, K) * 17))[:, None]).reshape(tail.shape)
            P = np.concatenate([P, np.where(falls[:, None, None], tail, P[:, -1:])], 1)
        N = flat_normals(P, ring)
        flip = np.sign((N[:, 1:R] * G[:, 1:]).sum(-1).mean()); N = N * flip
        N = np.where(ln(N)[..., None] < .5, np.concatenate([G, np.repeat(G[:, -1:], P.shape[1] - R, 1)], 1), N)
        N[:, 0] = N[:, 0].mean(0) if ring and q.style != 'ring' else N[:, 0]
        q.ring, q.falls = ring, falls
        return P, unit(N * .7 + unit(P - V(0, .55, -.06)) * .3), L, B_
    def build(q):
        rs = np.random.RandomState(11)
        s = STYLES[q.style].k
        P, N, L, base = q.sheet(rs)
        C, R = P.shape[:2]
        seg = np.concatenate([np.zeros((C, 1)), np.cumsum(ln(np.diff(P, axis=1)), 1)], 1)
        # o fio: `u` anda de lado (na largura do meio da coluna), `v` ao longo dela
        gap = ln(np.roll(P, -1, 0) - P)
        mid = np.concatenate([[0], np.cumsum(np.median(gap[:, 2:], 1))[:-1]])
        uv = np.stack([np.repeat(mid[:, None], R, 1), seg], -1)
        idx = np.arange(C * R).reshape(C, R)
        def quads(ci, ri):
            t = []
            pairs = list(zip(ci, ci[1:])) + ([(ci[-1], ci[0])] if q.ring else [])
            for a, b in pairs:
                for r0, r1 in zip(ri, ri[1:]):
                    t += [(idx[a, r0], idx[a, r1], idx[b, r1]), (idx[a, r0], idx[b, r1], idx[b, r0])]
            t = np.array(t); f = P.reshape(-1, 3)[t]
            return t[ln(np.cross(f[:, 1] - f[:, 0], f[:, 2] - f[:, 0])) > 1e-7]
        pick = lambda n, k: np.unique(np.round(np.linspace(0, n - 1, k)).astype(int))
        T = [quads(np.arange(C), np.arange(R))]
        q.lods = []
        for cn, rn in ((C // 2, 6 + (R > 12) * 3), (C // 5, 4 + (R > 12))):
            ci = np.arange(0, C, max(C // cn, 1)) if q.ring else pick(C, cn)
            q.lods.append(quads(ci, pick(R, rn)))
        curl = s['curl']
        p, n, w = [P.reshape(-1, 3)], [N.reshape(-1, 3)], [uv.reshape(-1, 2)]
        shade = .80 if s['locks'] else .95
        ao = np.full((C, R), shade); ao[:, :1] = shade * .9
        if q.style == 'afro':  # os cachinhos: o vão escurece um pouco
            ao = .86 + .14 * ss(-1, 1, ripple(np.arange(C * R) * 1.7, 9)).reshape(C, R)
        c = [np.stack([np.full(C * R, 14 / 16), ao.ravel(), np.full(C * R, curl), np.repeat(.5 + .10 * ripple(np.arange(C) / C * 2 * np.pi, 8), R)], -1)]
        o = C * R
        parts = q.locks(P, N, seg, rs) + (q.knot(rs) if q.style in KNOT else [])
        for a, b, u, tr, g, tone in parts:
            p.append(a); n.append(b); w.append(u); T.append(tr + o); o += len(a)
            c.append(np.stack([np.full(len(a), 14 / 16), g, np.full(len(a), curl), np.full(len(a), tone)], -1))
        for k, (a, b, u, tr, g, tone) in enumerate(parts):
            if getattr(q, 'always', 0) and k >= len(parts) - q.always:
                off = o - sum(len(x[0]) for x in parts[k:])
                q.lods = [np.concatenate([l, thin(*q.ropes[k - len(parts) + q.always], i, q.style, k - len(parts) + q.always) + off]) for i, l in enumerate(q.lods)]
        p, n, w, c, T = [np.concatenate(v) for v in (p, n, w, c, T)]
        return q.finish(p, n, w, c, T)
    def finish(q, p, n, w, c, T):
        q.near = q.skin(p)
        q.p0, q.n0 = (p * HH + HO).astype(F), unit(n).astype(F)
        W = np.zeros((len(p), len(BONES)), F)
        low = ss(.05, -.45, p[:, 1])  # o cabelo comprido acompanha o pescoço e as costas
        W[:, B['head']] = 1 - low; W[:, B['neck']] = low * .55; W[:, B['chest']] = low * .45
        fn = q.n0
        q.lods = [orient(q.p0, fn, l) for l in q.lods]
        return q.p0, q.n0, orient(q.p0, fn, T), w.astype(F), c.astype(F), W
    def locks(q, P, N, seg, rs):
        """mechas largas deitadas na folha, no rumo dela: nascem enterradas e acabam em ponta, um pouco além da borda"""
        s = STYLES[q.style].k
        C, R = P.shape[:2]
        out, n = [], s['locks']
        curly = s['curl'] > .5
        ks = 7 if max(s['fall']) > .7 else 5
        size = ln(np.roll(P, -1, 0) - P).mean(1); cum = np.concatenate([[0], np.cumsum(size)])
        for j in range(n):
            c0 = np.interp((j + rs.uniform(.15, .85)) / n * cum[-1], cum, np.arange(C + 1))
            c0 = (c0 + (j % 3) * 0) % C
            if not q.ring: c0 = np.clip(c0, .6, C - 1.6)
            full = seg[int(c0) % C, -1]
            if full < .05: continue
            a = rs.uniform(.12, .5) if j % 3 else rs.uniform(.02, .2)
            if q.style in KNOT: a = rs.uniform(.10, .45)
            span = rs.uniform(.45, .80)
            if curly: a, span = rs.uniform(.0, .85), rs.uniform(.12, .22) / full
            b = min(a + span, 1 + s['over'] * rs.uniform(.2, 1.) * (.18 if full > 1 else .4 if full > .6 else 1))
            t = np.linspace(0, 1, ks + 1)
            v = (a + (b - a) * t) * full
            swing = {'side': .9, 'mess': rs.uniform(-1.6, 1.6)}.get(s['comb'], rs.uniform(-.35, .35))
            cc = c0 + swing * t ** 1.4 * 2.2 * C / 72
            if curly: cc = cc + 1.6 * np.sin(t * np.pi * 1.3 + rs.uniform(0, 6)) * C / 72
            if not q.ring: cc = np.clip(cc, .05, C - 1.05)
            Q, M = [], []
            for x, y in zip(cc, v):
                i = int(np.floor(x)); f = x - i; got = []
                for k in (i % C, (i + 1) % C):
                    r = np.interp(y, seg[k], np.arange(R)); m = min(int(r), R - 2); g = r - m
                    pt = P[k, m] * (1 - g) + P[k, m + 1] * g; nn = N[k, m] * (1 - g) + N[k, m + 1] * g
                    if y > seg[k, -1]:
                        back = P[k, -1] - P[k, int(np.searchsorted(seg[k], seg[k, -1] - .05))]
                        pt = P[k, -1] + hat(back) * (y - seg[k, -1])
                    got.append((pt, nn))
                Q.append(got[0][0] * (1 - f) + got[1][0] * f); M.append(got[0][1] * (1 - f) + got[1][1] * f)
            Q, M = np.array(Q), unit(np.array(M))
            dist = skull(Q.astype(F)).astype(float)
            Q = Q + M * np.maximum(.008 + .006 * ss(.6, 1., t) - dist, 0)[:, None]
            rise = s['high'] * rs.uniform(.6, 1.2) * np.sin(np.pi * np.clip(t * .82 + .06, 0, 1)) ** .7
            if s['flick']:  # a ponta solta da cabeça: o contorno do cabelo fica quebrado, não liso
                up = s['flick'] * rs.uniform(-.2, 1.) * ss(.35, .75, Q[:, 1]) * t ** 2
                Q = Q + M * np.maximum(up, 0)[:, None]
            wd = s['wide'] * rs.uniform(.7, 1.2) * np.interp(t, [0, .2, .55, .85, 1], [.25, .85, 1., .72, .14]) * .5
            Tn = unit(np.gradient(Q, axis=0)); S = unit(np.cross(Tn, M))
            tip = np.clip(rise, .002, None)[:, None]
            l, m, r = Q - S * wd[:, None] - M * .002, Q + M * (tip + .003), Q + S * wd[:, None] - M * .002
            p = np.stack([l, m, r], 1).reshape(-1, 3)
            tilt = np.clip(s['high'] * 32, .18, .55)
            nn = np.stack([unit(M - S * tilt), M, unit(M + S * tilt)], 1).reshape(-1, 3)
            u0 = rs.uniform(0, 3)
            uv = np.stack([(u0 + np.outer(np.ones(ks + 1), [-.5, 0, .5]) * s['wide']).ravel(), np.repeat(v, 3)], -1)
            i = np.arange(ks)[:, None] * 3 + np.arange(2)
            a0, a1, b0, b1 = i.ravel(), i.ravel() + 1, i.ravel() + 3, i.ravel() + 4
            tr = np.concatenate([np.stack([a0, b0, b1], -1), np.stack([a0, b1, a1], -1)])
            g = np.stack([.80 + 0 * t, np.interp(t, [0, .3, 1], [.84, 1, 1]), .80 + 0 * t], 1).ravel()
            tone = float(np.clip(.5 + rs.normal(0, .16), .1, .9))
            if not curly and min((Tn[1:] * Tn[:-1]).sum(-1).min(), (S[1:] * S[:-1]).sum(-1).min()) < .45: continue  # a mecha que dobra de repente na nuca virava um espeto atravessado
            if Q[:, 2].min() < -.12 and Q[:, 1].min() < .5:  # na nuca nenhuma face virada: aparecia como um risco preto
                way = (np.cross(p[tr[:, 1]] - p[tr[:, 0]], p[tr[:, 2]] - p[tr[:, 0]]) * nn[tr].sum(1)).sum(-1)
                if (way * np.sign(np.median(way)) <= 0).any(): continue
            out.append((p, nn, uv, tr, g, tone))
        return out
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
        """coque, rabo e trança: cordas maciças"""
        out, k = [], KNOT[q.style]; q.ropes = []
        def rope(c, r, sides, flat=1., tone=.5, shut=True):
            n = len(c); q.ropes.append((n, sides))
            T = unit(np.gradient(c, axis=0)); X = unit(np.cross(T, np.array([0, .12, 1.]))); Y = np.cross(X, T)
            a = np.arange(sides + 1) / sides * 2 * np.pi
            e = np.cos(a)[None, :, None] * X[:, None] + np.sin(a)[None, :, None] * Y[:, None] * flat
            p = c[:, None] + e * np.asarray(r)[:, None, None]
            i = np.arange(n - 1)[:, None] * (sides + 1) + np.arange(sides)
            i = i.ravel(); j = i + sides + 1
            tr = np.concatenate([np.stack([i, j, j + 1], -1), np.stack([i, j + 1, i + 1], -1)])
            v = np.concatenate([[0], np.cumsum(ln(np.diff(c, axis=0)))])
            uv = np.stack([np.tile(a * float(np.mean(r)), n), np.repeat(v, sides + 1)], -1)
            return p.reshape(-1, 3), unit(e.reshape(-1, 3) + 1e-9), uv, tr, np.full(n * (sides + 1), .95), tone
        def hang(y, r, out):
            """o caminho de quem pende da nuca: solta do nó, encosta no pescoço e descansa nas costas, por cima da roupa"""
            o = np.stack([0 * y, y, 0 * y - .10], -1).astype(F)
            z = raycast(skull, o, np.tile(V(0, 0, -1), (len(y), 1)), .8)[:, 2].astype(float) - .030 * ss(.02, -.12, y) - r * .80
            z[0] = k[2] - out
            z = np.minimum(z, np.interp(np.arange(len(y)), [0, len(y) * .28, len(y)], [z[0], z[0] - .02, 9]))
            for _ in range(len(y) // 2): z[1:-1] = np.minimum((z[:-2] + 2 * z[1:-1] + z[2:]) / 4, z[1:-1] + .004)
            return z
        if q.style == 'bun':
            c = k + V(0, .010, -.050)
            for j, (r0, r1, lift) in enumerate(((.082, .066, .0), (.036, .066, -.052))):  # duas voltas enroladas
                th = np.linspace(0, 2 * np.pi, 19)
                w = np.stack([np.cos(th) * r0, np.sin(th) * r0, np.full(19, lift)], -1)
                P = c + w
                out.append(rope(P, r1 * (1 + .10 * np.sin(th * 2 + j)), 9, 1., .45 + .1 * j))
        elif q.style == 'tail':
            t = np.linspace(0, 1, 12)
            y = k[1] - .92 * t + .05 * np.sin(np.pi * np.clip(t * 4, 0, 1))
            c = np.stack([.012 * np.sin(5 * t), y, hang(y, np.interp(t, [0, .12, .45, .8, 1], [.03, .07, .100, .075, .02]), .020)], -1)
            out.append(rope(c, np.interp(t, [0, .06, .12, .45, .8, 1], [.060, .042, .070, .105, .075, .008]), 10, .8))
            for j in range(7):
                a = j / 7 * 6.28 + .3
                o = np.stack([np.cos(a) * np.interp(t, [0, .12, .45, .9, 1], [.02, .045, .070, .045, .02]), 0 * t, np.sin(a) * np.interp(t, [0, .12, .45, .9, 1], [.02, .04, .058, .034, .015])], -1)
                out.append(rope(c + o - [0, .02 + .05 * rs.rand(), 0] * t[:, None], np.interp(t, [0, .12, .5, .85, 1], [.018, .028, .042, .028, .003]), 5, .8, rs.uniform(.3, .7)))
        else:
            for j in range(3):
                t = np.linspace(0, 1, 34); ph = j * 2 * np.pi / 3; w = 5.5 * 2 * np.pi * t + ph
                amp = np.interp(t, [0, .1, .8, 1], [.024, .048, .036, .012])
                y = k[1] - .84 * t
                c = np.stack([amp * np.sin(w), y, hang(y, np.full(34, .062), .012) + amp * .5 * np.sin(2 * w)], -1)
                out.append(rope(c, np.interp(t, [0, .08, .85, 1], [.032, .042, .032, .007]), 7, .85, .4 + .1 * j))
        q.always = len(out) if q.style != 'tail' else 8
        return out


class Beard(Hair):
    """barba comprida: a folha segue o queixo de orelha a orelha e cai; bigode em duas mechas"""
    KINDS = dict(full=.10, long=.34)
    traits = [t for t in FACE if t in ('masc', 'aged', 'jaw', 'chin', 'chin_w', 'chin_l', 'cheekfat', 'long', 'face_w', 'mid', 'mouth_w', 'lip', 'skull_w', 'cheek')]
    def __init__(q, name): q.style, q.name = name, 'beard_' + name
    def build(q):
        rs = np.random.RandomState(4)
        size = q.KINDS[q.style]
        C, R0, K = 41, 7, 5
        s = np.linspace(-1, 1, C); ax = np.abs(s)
        th = s * 1.62  # a volta do rosto, da orelha ao queixo
        yt = np.interp(ax, [0, .12, .20, .45, .75, 1], [.128, .132, .175, .215, .300, .42])
        yb = np.interp(ax, [0, .4, .8, 1], [-.035, -.02, .10, .24])
        rows = np.linspace(0, 1, R0)
        Y = yt[:, None] * (1 - rows) + yb[:, None] * rows
        o = np.stack([0 * Y, Y, 0 * Y - .04], -1).reshape(-1, 3)
        d = np.stack([np.sin(th), 0 * th, np.cos(th)], -1)
        d = np.repeat(d[:, None], R0, 1).reshape(-1, 3)
        r = raycast(H0.f, o.astype(F), d.astype(F), .8).reshape(C, R0, 3).astype(float)
        g = grad(H0.f, r.reshape(-1, 3).astype(F)).reshape(C, R0, 3).astype(float)
        vol = (.034 if size > .2 else .030) * np.interp(ax, [0, .6, 1], [1, .8, .25])
        up = np.sqrt(np.clip(1 - (1 - np.clip(rows / .5, 0, 1)) ** 2, 0, 1))
        P = r + g * (.003 + vol[:, None] * up)[..., None]
        L = size * np.interp(ax, [0, .30, .60, 1], [1, .85, .42, .10]) * (1 + .10 * ripple(s * 3, 2))
        p, dr, tail = P[:, -1], np.array([0, -1., .22]) + 0 * P[:, -1], []
        for i in range(K):
            t = (i + 1) / K
            p = p + unit(dr) * (L / K)[:, None]
            p = p * np.array([1 - .04 * (size > .2) * t, 1, 1])
            q_ = p.astype(F); dist = skull(q_).astype(float); gg = grad(skull, q_).astype(float)
            p = p + gg * np.maximum(.022 * (1 - t) + .008 - dist, 0)[:, None]
            dr = dr + np.array([0, -.3, -.10])
            tail.append(p.copy())
        P = np.concatenate([P, np.stack(tail, 1)], 1)
        R = P.shape[1]
        N = flat_normals(P, False); N = N * np.sign((N[:, 1:R0] * g[:, 1:]).sum(-1).mean())
        q.ring = False
        seg = np.concatenate([np.zeros((C, 1)), np.cumsum(ln(np.diff(P, axis=1)), 1)], 1)
        idx = np.arange(C * R).reshape(C, R)
        def quads(ci, ri):
            t = []
            for a, b in zip(ci, ci[1:]):
                for r0, r1 in zip(ri, ri[1:]): t += [(idx[a, r0], idx[a, r1], idx[b, r1]), (idx[a, r0], idx[b, r1], idx[b, r0])]
            return np.array(t)
        pick = lambda n, k: np.unique(np.round(np.linspace(0, n - 1, k)).astype(int))
        T = [quads(np.arange(C), np.arange(R))]
        q.lods = [quads(pick(C, 15), pick(R, 6)), quads(pick(C, 9), pick(R, 4))]
        u = np.repeat(np.cumsum(np.concatenate([[0], ln(np.diff(P[:, 3], axis=0))]))[:, None], R, 1)
        pp, n, w = [P.reshape(-1, 3)], [N.reshape(-1, 3)], [np.stack([u, seg], -1).reshape(-1, 2)]
        c = [np.stack([np.full(C * R, 14 / 16), np.full(C * R, .84), np.full(C * R, .25), np.full(C * R, .5)], -1)]
        STYLES[q.name] = Style(fall=(size, size, size), locks=46 if size > .2 else 40, wide=.062 if size > .2 else .050, high=.012, over=.16, wave=.2)
        keep, q.style = q.style, q.name
        parts = q.locks(P, N, seg, rs)
        q.style = keep
        for sg in (-1, 1):  # o bigode
            for j in range(5):
                x0 = .006 + .017 * j; t = np.linspace(0, 1, 6)
                x = x0 + (.055 + .035 * j / 4) * t; ym = H0.my + .062 - .006 * j - (.030 + .040 * j / 4) * t ** 1.4
                o = np.stack([0 * x, ym, 0 * x - .04], -1); d = unit(np.stack([sg * x, 0 * x, np.sqrt(.33 ** 2 - x ** 2)], -1))
                Q = raycast(H0.f, o.astype(F), d.astype(F), .8).astype(float); M = grad(H0.f, Q.astype(F)).astype(float)
                Tn = unit(np.gradient(Q, axis=0)); S = unit(np.cross(Tn, M)); wd = .019 * np.interp(t, [0, .3, .7, 1], [.7, 1, .9, .1])[:, None]
                Q = Q + M * .006
                p = np.stack([Q - S * wd - M * .006, Q + M * .013 * np.sin(np.pi * (t * .8 + .15))[:, None], Q + S * wd - M * .006], 1).reshape(-1, 3)
                nn = np.stack([unit(M - S * .4), M, unit(M + S * .4)], 1).reshape(-1, 3)
                i = np.arange(5)[:, None] * 3 + np.arange(2)
                a0, a1, b0, b1 = i.ravel(), i.ravel() + 1, i.ravel() + 3, i.ravel() + 4
                parts.append((p, nn, np.stack([np.tile([0, .02, .04], 6) + j, np.repeat(t * .1, 3)], -1), np.concatenate([np.stack([a0, b0, b1], -1), np.stack([a0, b1, a1], -1)]), np.tile([.85, 1, .85], 6), .4 + .05 * j))
        o = C * R
        for a, b, uv, tr, gp, tone in parts:
            pp.append(a); n.append(b); w.append(uv); T.append(tr + o); o += len(a)
            c.append(np.stack([np.full(len(a), 14 / 16), gp, np.full(len(a), .25), np.full(len(a), tone)], -1))
        p, n, w, c, T = [np.concatenate(v) for v in (pp, n, w, c, T)]
        out = q.finish(p, n, w, c, T)
        W = np.zeros((len(p), len(BONES)), F)
        j = ss(.245, .200, p[:, 1]); W[:, B['jaw']] = j; W[:, B['head']] = 1 - j
        return out[:5] + (W,)


class Hat(Hair):
    """chapéus que seguem o crânio: touca de pano, palha, boné de feltro e capuz"""
    KINDS = ('coif', 'straw', 'felt', 'hood')
    traits = [t for t in FACE if t in ('masc', 'fem', 'child', 'baby', 'aged', 'forehead', 'skull_w', 'neck', 'face_w')]
    def __init__(q, name): q.style, q.name = name, 'hat_' + name
    def rows(q):
        """perfil: (altura, folga do crânio, dobra) por linha, da borda ao alto"""
        k = q.style
        if k == 'coif': return [(None, e, .0) for e in (.020, .030, .036, .042, .050, .058, .062, .062)]
        if k == 'straw': return [(.735, .34, 0), (.752, .22, 0), (.765, .10, 0), (.770, .030, 0), (.815, .036, 0), (.88, .036, 1.), (.96, .034, .97), (1.03, .026, .90), (1.065, .0, .70), (1.075, 0., .36)]
        if k == 'felt': return [(.725, .022, 0), (.76, .036, 0), (.80, .040, 0), (.85, .085, 0), (.92, .105, 0), (.99, .080, 0), (1.05, .030, 0), (1.075, -.06, 0)]
        return [(None, e, .0) for e in (.050, .060, .066, .070, .074, .078, .080, .080)]
    def build(q):
        C = 36
        th = np.linspace(0, 2 * np.pi, C, endpoint=False)
        R = q.rows()
        P = []
        flat = np.stack([np.sin(th), 0 * th, np.cos(th)], -1).astype(F)
        cov = q.style in ('coif', 'hood')
        for i, (y, e, stiff) in enumerate(R):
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
                if stiff:  # a copa sobe reta e fecha em cima, em vez de seguir o crânio em cone
                    s = raycast(skull0, V(0, .80, -.07), flat, .7); r = np.maximum(ln(s - V(0, .80, -.07)), .10) * stiff + e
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
