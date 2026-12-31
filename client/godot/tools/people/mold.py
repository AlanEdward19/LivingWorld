"""Assa o molde das pessoas: python mold.py <pasta de saída>. Uma peça = vértices, normais, uv, cor (parte, vão, dobra, desgaste), ossos e
deslocamentos por traço; o jogo soma os traços de cada pessoa e guarda a malha pronta."""
import json, os, struct, sys, time
from field import *
from head import Head, RE, TRAITS as FACE
from body import *
from body import TRAITS as BODY

# medidas do molde, em metros (adulto de 1,72 m)
H = 1.72
HH = .232  # altura da cabeça
HO = V(0, H - HH, .012)  # o queixo
BONES = ['pelvis', 'waist', 'chest', 'neck', 'head', 'clavL', 'clavR', 'armL', 'foreL', 'handL', 'fingL', 'tipL', 'thumbL', 'armR', 'foreR', 'handR', 'fingR', 'tipR', 'thumbR',
         'thighL', 'shinL', 'footL', 'thighR', 'shinR', 'footR', 'jaw', 'lidL', 'lidR', 'eyeL', 'eyeR', 'browL', 'browR', 'lipL', 'lipR']
B = {n: i for i, n in enumerate(BONES)}
# partes de cor
PARTS = {n: i for i, n in enumerate(['skin', 'face', 'eye', 'top', 'pants', 'shoe', 'leather', 'apron', 'mouth', 'teeth', 'wood', 'metal', 'linen', 'hat', 'hair'])}


def four(W):
    """os quatro ossos de maior peso de cada vértice"""
    i = np.argsort(-W, 1)[:, :4]
    w = np.take_along_axis(W, i, 1)
    w = np.maximum(w, 0)
    return i.astype(np.uint8), (w / np.maximum(w.sum(1, keepdims=True), 1e-6)).astype(F)



ALL = FACE + [t for t in BODY if t not in FACE]


# ---- ossos -----------------------------------------------------------------------------------------------------------------
def joints(b):
    """onde cada osso fica no molde (o pivô), para um corpo com estes traços"""
    J = np.zeros((len(BONES), 3), F)
    J[B['pelvis']] = (0, .930, -.006); J[B['waist']] = (0, 1.060, -.010); J[B['chest']] = (0, 1.200, -.016)
    J[B['neck']] = (0, 1.452, -.022); J[B['head']] = (0, HO[1] + .16 * HH, HO[2] - .055 * HH)
    for s, sg in (('L', 1), ('R', -1)):
        m = V(sg, 1, 1)
        J[B['clav' + s]] = V(.022, 1.425, -.010) * m
        J[B['arm' + s]], J[B['fore' + s]], J[B['hand' + s]] = b.sh * m, b.el * m, b.wr * m
        R = arm_frame(1)
        J[B['fing' + s]] = (b.wr + R @ V(-.003, -.086, 0)) * m
        J[B['tip' + s]] = (b.wr + R @ V(-.009, -.120, 0)) * m
        J[B['thumb' + s]] = (b.wr + R @ V(-.005, -.022, .022)) * m
        J[B['thigh' + s]], J[B['shin' + s]], J[B['foot' + s]] = b.hip * m, b.kn * m, b.an * m
        h = Head()
        J[B['lid' + s]] = J[B['eye' + s]] = head_m(V(h.ex, h.ey, h.ez)) * m
        J[B['brow' + s]] = head_m(V(.11, .615, .33)) * m
        J[B['lip' + s]] = head_m(V(h.mw, h.my, .32)) * m
    J[B['jaw']] = head_m(V(0, .36, -.02))
    return J


def head_m(p): return p * HH + HO
def arm_frame(side):
    """leva o referencial da mão (−y para baixo) ao braço aberto do molde"""
    a = ARM * side
    return np.array([[np.cos(a), -np.sin(a), 0], [np.sin(a), np.cos(a), 0], [0, 0, 1]], F)


def spine(W, y, k=1.):
    a, c = ss(.98, 1.12, y), ss(1.12, 1.27, y)
    W[:, B['pelvis']] += k * (1 - a)
    W[:, B['waist']] += k * a * (1 - c)
    W[:, B['chest']] += k * a * c


def arm_weights(W, b, p, a):
    """`a` = quanto o vértice é do braço; ao longo dele, braço, antebraço e punho"""
    q = np.stack([np.abs(p[:, 0]), p[:, 1], p[:, 2]], -1)
    s = (q - b.sh) @ b.dir.astype(F)
    e, h = ss(UPPER - .038, UPPER + .038, s), ss(UPPER + FORE - .022, UPPER + FORE + .012, s)
    for S, m in (('L', p[:, 0] > 0), ('R', p[:, 0] <= 0)):
        W[:, B['arm' + S]] += a * m * (1 - e)
        W[:, B['fore' + S]] += a * m * e * (1 - h)
        W[:, B['hand' + S]] += a * m * e * h


def leg_weights(W, b, p, t, wide, shin=1.):
    """`t` = quanto o vértice é da perna; `wide` = a faixa macia entre uma perna e a outra"""
    y = p[:, 1]
    l = ss(-wide, wide, p[:, 0])
    k = ss(b.kn[1] + .05, b.kn[1] - .05, y) * shin
    for S, m in (('L', l), ('R', 1 - l)):
        W[:, B['thigh' + S]] += t * m * (1 - k)
        W[:, B['shin' + S]] += t * m * k


def soft_armpit(W, p, t, b, turns=85):
    """na axila o peso passa do tronco ao braço aos poucos, ao longo do pano: com o braço à frente ele estica, sem rasgar em dentes"""
    e = np.unique(np.sort(np.concatenate([t[:, [0, 1]], t[:, [1, 2]], t[:, [2, 0]]]), 1), axis=0)
    a = np.stack([np.abs(p[:, 0]), p[:, 1], p[:, 2]], -1)
    k = ss(.19, .10, ln(a - (b.sh + b.dir * .085 - np.array([.02, .03, 0])).astype(F))) * ss(.17, .11, (a - b.sh) @ b.dir.astype(F))
    near = np.zeros(len(p), F); np.add.at(near, e[:, 0], 1); np.add.at(near, e[:, 1], 1)
    for _ in range(turns):
        s = np.zeros_like(W); np.add.at(s, e[:, 0], W[e[:, 1]]); np.add.at(s, e[:, 1], W[e[:, 0]])
        W = W + (k * .6)[:, None] * (s / np.maximum(near, 1)[:, None] - W)
    return W


# ---- peças -----------------------------------------------------------------------------------------------------------------
class Part:
    """uma peça do molde: `rest(tr)` devolve os mesmos vértices para qualquer conjunto de traços"""
    traits = ALL
    def base(q):
        p, n, t, uv, c, w = q.build()
        q.p, q.n = q.rest({})
        q.t, q.uv, q.c, q.w, q.m = t, uv, c, w, {}
        return q
    def trait(q, tr):
        a, an = q.rest({tr: 1.})
        d = a - q.p
        return (d.astype(F), (an - q.n).astype(F)) if np.abs(d).max() > 5e-4 else None


class Skin(Part):
    """a cabeça, o pescoço e o colo"""
    def __init__(q): q.name = 'head'
    def shape(q, tr):
        h, b = Head(**{k: v for k, v in tr.items() if k in FACE}), Body(**tr)
        keep = h.neckf
        h.neckf = lambda p: np.where(p[:, 1] < -.05, smin(keep(p), (b.torso(p * HH + HO) + .005) / HH, .05), keep(p))
        A = h.warp(h.sheet())
        del h.neckf
        axis = np.stack([0 * A[..., 0], A[..., 1], np.full(A.shape[:2], -.13)], -1)
        d = A - axis
        r = ln(d)[..., None]
        low = (np.arange(len(A)) < 5)[:, None, None]
        A = np.where(low, axis + d * np.minimum(1, .43 / np.maximum(r, 1e-6)), A)
        # onde a folha do rosto encontra o leque do alto a testa quebrava numa linha: as linhas de lá se alisam ao longo da coluna
        i = h.names.index('top')
        for _ in range(8):
            for r, k in ((i - 1, .35), (i, .6), (i + 1, .6), (i + 2, .5), (i + 3, .3)): A[r] = A[r] * (1 - k) + (A[r - 1] + A[r + 1]) * .5 * k
        # alisar puxa para dentro e o crânio ficava em ponta: os pontos voltam para a superfície da cabeça
        z = A[i - 1:i + 5].reshape(-1, 3)
        for _ in range(3): z = z - ((h.f(z) + .006) * .85)[:, None] * grad(h.f, z)
        A[i - 1:i + 5] = z.reshape(A[i - 1:i + 5].shape)
        return h, A
    def build(q):
        h, A = q.shape({})
        R, C = A.shape[:2]
        q.R, q.C, q.h = R, C, h
        idx = np.arange(R * C).reshape(R, C)
        L, U, m0, m1 = [h.names.index(k) for k in ('L', 'U', 'm0', 'm1')]
        q.rows = (L, U, m0, m1)
        q.mouth = (np.abs(A[m0, :, 0]) < h.mw * .93) & (np.abs(h.th) < 1.5)  # só na frente: atrás o meio da cabeça também tem x perto de zero, e a nuca saía com uma fenda
        Q = []
        for r in range(R - 1):
            for c in range(C):
                d = (c + 1) % C
                if r == L and h.open[c] and h.open[d]: continue
                if r == m0 and q.mouth[c] and q.mouth[d]: continue
                Q.append((idx[r, c], idx[r + 1, c], idx[r + 1, d], idx[r, d]))
        q.quads = np.array(Q)
        # a beira interna: pálpebras (duas) e boca (duas)
        q.rims = []
        extra, k = [], R * C
        for row, cols, down in ((L, h.open, 0), (U, h.open, 1), (m0, q.mouth, 2), (m1, q.mouth, 3)):
            cs = np.nonzero(cols)[0]
            for g in np.split(cs, np.nonzero(np.diff(cs) != 1)[0] + 1):
                g = np.concatenate([[g[0] - 1], g, [g[-1] + 1]]) if down < 2 else g
                a = np.arange(k, k + len(g)); b = np.arange(k + len(g), k + 2 * len(g)); k += 2 * len(g)
                q.rims.append((row, g, down, a, b))
                extra += [(a[i], b[i], b[i + 1], a[i + 1]) for i in range(len(g) - 1)]
        Q2 = np.concatenate([q.quads, np.array(extra)])
        p, _ = q.rest({}, True)
        t = tris(p, Q2)
        q.tt = t
        p, n = q.rest({})
        t = orient(p, n, t)
        # desenho: colunas e linhas do rosto viram a textura
        u = np.interp(np.degrees(np.abs(h.th)), [0, 62, 180], [0, .74, .995])
        step = ln(np.diff(A, axis=0))[:, (np.abs(h.th) < 1.0)].mean(1)
        step[:5] *= .25
        v = np.concatenate([[0], np.cumsum(np.maximum(step, .004))]); v = 1 - v / v[-1] * .99 - .005
        q.uvg = (u, v)
        uv = np.stack([np.broadcast_to(u, (R, C)), np.broadcast_to(v[:, None], (R, C))], -1).reshape(-1, 2)
        ruv = [np.stack([u[g % C], np.full(len(g), v[row])], -1) for row, g, *_ in q.rims for _ in (0, 1)]
        uv = np.concatenate([uv] + ruv)
        f = lambda x: smin(h.f(x), h.neckf(x), .05)
        fe = lambda x: np.minimum(f(x), h.ear(x))
        ph = (p - HO) / HH
        ao = np.concatenate([occlusion(fe, ph[:R * C], n[:R * C], .10, .85), np.concatenate([np.concatenate([np.full(len(a), .80), np.full(len(b), .46 if d < 2 else .16)]) for _, _, d, a, b in q.rims])])
        g = ao[:R * C].reshape(R, C)
        i = h.names.index('br1')
        for _ in range(6): g[i:R - 1] = (g[i - 1:R - 2] + 2 * g[i:R - 1] + g[i + 1:R]) / 4
        ao[:R * C] = g.ravel()
        under = ss(-.03, -.30, ph[:, 1])
        ao = ao * (1 - .15 * under)
        c = np.stack([np.full(len(p), PARTS['face'] / 16), ao, 0 * ao, 0 * ao], -1)
        inner = np.concatenate([b for _, _, d, a, b in q.rims if d >= 2] + [a for _, _, d, a, b in q.rims if d >= 2])
        c[inner, 0] = PARTS['mouth'] / 16
        return p, n, t, uv, c, q.weights(p, ph)
    def rest(q, tr, only=False):
        h, A = q.shape(tr)
        p = [A.reshape(-1, 3)]
        for row, g, down, a, b in q.rims:
            e = A[row, g % q.C]
            if down < 2:
                c = h.warp(np.stack([np.sign(e[:, 0]) * h.ex, np.full(len(g), h.ey), np.full(len(g), h.ez)], -1))
                p += [e, c + unit(e - c) * (RE * (.55 + .45 * h.eye) - .003) + V(0, .004 * (1 if down else -1), 0)]
            else: p += [e, e * V(.86, 1, 1) + V(0, .010 * (1 if down == 3 else -1), -.055)]
        p = (np.concatenate(p) * HH + HO).astype(F)
        if only: return p, None
        t = q.tt
        n = face_normals(p, t)
        # as linhas quase juntas fora da pálpebra e da boca são uma só superfície
        L, U, m0, m1 = q.rows
        for a, b, on in ((L, U, h.open), (m0, m1, q.mouth)):
            i, k = a * q.C + np.arange(q.C)[~on], b * q.C + np.arange(q.C)[~on]
            near = ln(p[i] - p[k]) < .0012; i, k = i[near], k[near]
            n[i] = n[k] = unit(n[i] + n[k])
            far = np.abs(q.h.th[i % q.C]) > (.62 if a == L else .28)  # longe do olho e da boca a pele não tem vinco
            i, k = i[far], k[far]
            n[i] = n[k] = unit(n[i - q.C] + n[k + q.C])
        # o polo e a emenda da folha
        top = np.arange((q.R - 1) * q.C, q.R * q.C)
        n[top] = unit(n[top].sum(0)[None])
        c = V(0, 1.55, -.02)
        s = np.sign(((p - c) * n).sum(-1).mean())
        return p, (n * s).astype(F)
    def weights(q, p, ph):
        W = np.zeros((len(p), len(BONES)), F)
        h = q.h
        y, x, z = ph[:, 1], np.abs(ph[:, 0]), ph[:, 2]
        head = ss(-.30, -.02, y + .35 * np.clip(-z, -.1, .2))
        chest = ss(-.30, -.62, y)
        W[:, B['head']], W[:, B['neck']], W[:, B['chest']] = head, (1 - head) * (1 - chest), (1 - head) * chest
        def take(name, k, side=None):
            k = k * (1 if side is None else (ph[:, 0] > 0 if side == 'L' else ph[:, 0] <= 0))
            W[:] = W * (1 - k)[:, None]
            W[:, B[name]] += k
        ly = h.mouth_line(x)
        soft = 1 + 5 * ss(h.mw, .20, x)  # longe da boca o queixo puxa a bochecha aos poucos
        jaw = ss(.012 * soft, -.004 * soft, y - ly) * ss(-.24, -.05, y) * ss(-.02, .13, z) * ss(.27, .17, x)
        # as beiras da boca seguem o lábio delas
        idx = {}
        for row, g, d, a, b in q.rims:
            for k in (a, b): idx.setdefault(d, []).append(k)
        jaw[np.concatenate(idx[2])] = 1; jaw[np.concatenate(idx[3])] = 0
        n0 = q.R * q.C
        r = np.arange(n0) // q.C
        jaw[:n0][(r == q.rows[2])] = np.where(q.mouth, 1, jaw[:n0][(r == q.rows[2])])
        jaw[:n0][(r == q.rows[3])] = np.where(q.mouth, 0, jaw[:n0][(r == q.rows[3])])
        take('jaw', jaw)
        for S in 'LR':
            take('lip' + S, np.exp(-((x - h.mw) / .038) ** 2 - ((y - h.my) / .040) ** 2) * (z > .1) * .95, S)
            take('brow' + S, np.exp(-((x - .11) / .085) ** 2 - ((y - .612) / .034) ** 2) * (z > .1), S)
        U = q.rows[1]
        lid = np.zeros(len(p), F)
        cols = np.where(h.open, 1., 0)
        for k, v in ((U, 1.), (U + 1, .92), (U + 2, .50), (U + 3, .10)): lid[k * q.C:(k + 1) * q.C] = cols * v
        for a in idx[1]: lid[a] = 1
        for S in 'LR': take('lid' + S, lid, S)
        return W


class Eyes(Part):
    def __init__(q): q.name = 'eyes'
    def geo(q, tr):
        h = Head(**{k: v for k, v in tr.items() if k in FACE})
        r = RE * (.55 + .45 * h.eye)
        P, N, U = [], [], []
        for sg in (1, -1):
            for ph in (0, 14, 30, 52, 76):
                for k in range(12 if ph else 1):
                    a, e = 2 * np.pi * k / 12, np.radians(ph)
                    d = V(np.sin(e) * np.cos(a), np.sin(e) * np.sin(a), np.cos(e))
                    P.append(h.warp(V(sg * h.ex, h.ey, h.ez)) + d * r); N.append(d); U.append((d[0] * .5 + .5, d[1] * .5 + .5))
        return h, np.array(P, F) * HH + HO, np.array(N, F), np.array(U, F)
    def rest(q, tr): return q.geo(tr)[1:3]
    def build(q):
        h, p, n, uv = q.geo({})
        T = []
        for e in range(2):
            o = e * 49
            for k in range(12):
                j = (k + 1) % 12
                T.append((o, o + 1 + k, o + 1 + j))
                for r in range(3):
                    a, b = o + 1 + r * 12, o + 13 + r * 12
                    T += [(a + k, b + k, b + j), (a + k, b + j, a + j)]
        t = orient(p, n, np.array(T))
        W = np.zeros((len(p), len(BONES)), F)
        W[:, B['eyeL']], W[:, B['eyeR']] = p[:, 0] > 0, p[:, 0] <= 0
        return p, n, t, uv, np.tile(V(PARTS['eye'] / 16, 1, 0, 0), (len(p), 1)), W


class Teeth(Part):
    def __init__(q): q.name = 'teeth'
    def geo(q, tr):
        h = Head(**{k: v for k, v in tr.items() if k in FACE})
        x = np.linspace(-.80, .80, 9) * h.mw
        z = .306 - .55 * (x / .1) ** 2 * .1 - .004 * h.young
        return (h.warp(np.concatenate([np.stack([x, np.full(9, h.my + e), z], -1) for e in (.034, .006)])) * HH + HO).astype(F)
    def rest(q, tr):
        p = q.geo(tr)
        return p, unit(p - (V(0, .22, .1) * HH + HO)).astype(F)
    def build(q):
        p, n = q.rest({})
        T = [(i, i + 1, i + 10) for i in range(8)] + [(i, i + 10, i + 9) for i in range(8)]
        W = np.zeros((18, len(BONES)), F); W[:, B['head']] = 1
        return p, n, orient(p, n, np.array(T)), np.zeros((18, 2)), np.tile(V(PARTS['teeth'] / 16, .75, 0, 0), (18, 1)), W


class Net(Part):
    """peça vinda de um campo: a malha nasce no corpo neutro e cada traço a leva para o campo dele"""
    part, reach, dark, step, relax = 'top', .09, .95, .018, 6
    traits = BODY
    def ends(q, b): return []  # as bocas abertas: (ponto, para fora, só no braço)
    def rest(q, tr):
        b = Body(**tr)
        f = q.field(b)
        if not tr: return q.p0, grad(f, q.p0, .003)
        dJ = joints(b) - joints(Body())
        p = project(f, q.p0 + q.W0 @ dJ, 10, .03)
        if hasattr(q, 'plain'):  # as dobras do pano ficam onde estão: só o volume por baixo delas muda
            f0, f1 = q.plain(Body()), q.plain(b)
            a0 = project(f0, q.p0, 8, .03)
            a1 = project(f1, a0 + q.W0 @ dJ, 12, .03)
            for end, end0, ring in zip(q.ends(b), q.ends(Body()), q.rings): a0, a1 = q.level(f0, a0, ring, end0), q.level(f1, a1, ring, end)
            if hasattr(q, 'low'):  # da cintura para baixo o pano só alarga: a altura de cada ponto não muda
                y = (q.p0 + q.W0 @ dJ)[:, 1]
                k = ss(q.low + .06, q.low - .02, q.p0[:, 1])[:, None]
                h = (a0 + q.W0 @ dJ).astype(F)
                for _ in range(14):
                    g = grad(f1, h, .006); g[:, 1] = 0
                    h = h - unit(g) * np.clip(f1(h) / np.maximum(ln(g), .5), -.03, .03)[:, None]
                a1 = (a1 * (1 - k) + h * k).astype(F)
            return (q.p0 + a1 - a0).astype(F), unit(q.n0 + grad(f1, a1, .006) - grad(f0, a0, .006)).astype(F)
        for end, ring in zip(q.ends(b), q.rings): p = q.level(f, p, ring, end)
        return p, grad(f, p, .003)
    @staticmethod
    def level(f, p, ring, end):
        """os vértices da boca ficam todos no plano dela, sobre o pano"""
        m = np.stack([np.where(p[ring, 0] >= 0, 1, -1), 0 * ring + 1, 0 * ring + 1], -1).astype(F)
        a = p[ring] * m
        if callable(end):  # a gola: onde o buraco encontra o pano
            for _ in range(8):
                g = grad(end, a, .003); a = a - g * np.clip(end(a), -.02, .02)[:, None]
                a = a - grad(f, a, .003) * np.clip(f(a), -.02, .02)[:, None]
            p = p.copy(); p[ring] = a * m
            return p.astype(F)
        c, d, _ = end
        for _ in range(4):
            a = a - ((a - c) @ d)[:, None] * d
            g = grad(f, a, .003); g = unit(g - (g @ d)[:, None] * d)
            a = a - g * np.clip(f(a), -.02, .02)[:, None]
        p = p.copy(); p[ring] = a * m
        return p.astype(F)
    def build(q):
        b = q.b0 = Body()
        f = q.field(b)
        p, quads = nets(f, *q.box, q.step, q.relax)
        keep = q.keep(p, b)
        quads = quads[keep[quads].any(1)]
        t = tris(p, quads)
        t, p, _ = used(t, p)
        q.rings = []
        for end in q.ends(b):
            a = np.stack([np.abs(p[:, 0]), p[:, 1], p[:, 2]], -1)
            if callable(end): out = end(p) < 0
            else: out = ((a - end[0]) @ end[1] > 0) & (q.on_arm(p, b) if end[2] else np.ones(len(p), bool))
            t = t[~out[t].all(1)]
            q.rings.append(out)
        u = np.unique(t); re = -np.ones(len(p), int); re[u] = np.arange(len(u))
        t, p = re[t], p[u]
        q.rings = [np.nonzero(r[u])[0] for r in q.rings]
        for end, ring in zip(q.ends(b), q.rings): p = q.level(f, p, ring, end)
        q.p0 = p
        n = q.n0 = grad(f, p, .003)
        q.W0 = q.weights(p, b)
        q.W0 = q.W0 / np.maximum(q.W0.sum(1, keepdims=True), 1e-6)
        ao = occlusion(q.around(b), p, n, q.reach, q.dark)
        c = np.zeros((len(p), 4), F)
        c[:, 0], c[:, 1] = PARTS[q.part] / 16, ao
        q.paint(p, n, c, b)
        t, uv = orient(p, n, t), q.uvs(p, b)
        return q.p0, n, t, uv, c, q.finish(q.W0, p, t, b)
    def finish(q, W, p, t, b): return W
    def around(q, b): return q.field(b)
    def keep(q, p, b): return np.ones(len(p), bool)
    def paint(q, p, n, c, b): pass


def everything(kind):
    """tudo o que faz sombra em volta: a roupa, as calças, os pés"""
    def g(b):
        w = Wear(kind, b, True)
        return lambda p: np.minimum(np.minimum(w.f3(p), pants(b, p, False, False)), b.shoe(p, .13))
    return g


class Top(Net):
    part = 'top'
    def __init__(q, kind):
        q.name, q.kind = 'top_' + kind, kind
        h = Wear.KINDS[kind]['hem']
        q.box = ((-.66, h - .06, -.34 if h < .3 else -.26), (.66, 1.50, .34 if h < .3 else .28))
        q.step = .0205 if h < .3 else .018
        q.low = .96 if h < .8 else h + .07
    def around(q, b): return everything(q.kind)(b)
    def field(q, b):
        w = Wear(q.kind, b, open=.045)
        return lambda p: w.f3(p, hole=False)
    def plain(q, b):
        w = Wear(q.kind, b, open=.40); w.fold = 0  # sem fundo por perto: o ponto da barra anda para o lado, não para baixo
        return lambda p: w.f3(p, hole=False)
    def ends(q, b):
        c, d = Wear(q.kind, b).cut()
        return [(V(0, Wear.KINDS[q.kind]['hem'], 0), V(0, -1, 0), False), (c.astype(F), d.astype(F), True), Wear(q.kind, b).neck_hole]
    def finish(q, W, p, t, b): return soft_armpit(W, p, t, b)
    def on_arm(q, p, b): return q.arm_of(p, b)[0] > .5
    def arm_of(q, p, b):
        a = np.stack([np.abs(p[:, 0]), p[:, 1], p[:, 2]], -1)
        s = (a - b.sh) @ b.dir.astype(F)
        side = (a - b.sh) @ np.array([np.cos(ARM), np.sin(ARM), 0], F)  # para cima e para fora do braço
        w = Wear(q.kind, b)
        t, m = b.torso(p, w.wd, w.f, w.r), b.arm(p, 0)
        near = ss(-.030, .040, t - m + .004)
        return near * ss(-.045, .055, s) * ss(-.16, -.05, side + .1), s
    def weights(q, p, b):
        W = np.zeros((len(p), len(BONES)), F)
        a, s = q.arm_of(p, b)
        y, x = p[:, 1], np.abs(p[:, 0])
        hem = Wear.KINDS[q.kind]['hem']
        r = 1 - a
        clav = .55 * ss(.05, .13, x) * ss(1.34, 1.42, y)
        if hem < .8: leg = ss(.93, .70, y) * .86
        else: leg = ss(.96, .83, y) * .80
        W0 = np.zeros_like(W)
        spine(W0, y)
        for S, m in (('L', p[:, 0] > 0), ('R', p[:, 0] <= 0)): W[:, B['clav' + S]] += r * clav * m
        W += W0 * (r * (1 - clav) * (1 - leg))[:, None]
        leg_weights(W, b, p, r * leg, .19 if hem < .45 else .10 if hem < .8 else .045, .62)
        arm_weights(W, b, p, a)
        return W
    def uvs(q, p, b):
        a, s = q.arm_of(p, b)
        g = np.stack([np.abs(p[:, 0]), p[:, 1], p[:, 2]], -1)
        ang = np.abs(np.arctan2(g[:, 2], (g - b.sh) @ np.array([np.cos(ARM), np.sin(ARM), 0], F)))
        body = np.stack([np.abs(np.arctan2(p[:, 0], p[:, 2] + .012)) * .155, p[:, 1]], -1)
        return np.where((a > .5)[:, None], np.stack([ang * .055 + .5, s + .31], -1), body)
    def paint(q, p, n, c, b):
        a, s = q.arm_of(p, b)
        y = p[:, 1]
        k = Wear.KINDS[q.kind]
        torso = a < .5
        pit = np.exp(-(ln(np.stack([np.abs(p[:, 0]), y, p[:, 2]], -1) - (b.sh + b.dir * .06 - np.array([.03, .05, 0])).astype(F)) / .10) ** 2)
        c[:, 1] = np.maximum(c[:, 1], .58 + .32 * pit)  # o vão da axila é medido de braço aberto; de braço baixo ou à frente ele virava uma mancha
        drop = ss(1.0, k['hem'], y) if k['hem'] < .8 else .25 * ss(1.15, .9, y)
        c[:, 2] = np.where(torso, .15 + .85 * drop, .10)
        crush = np.where(torso, .25 + .55 * np.exp(-((y - (k['belt'] or 1.03) - .03) / .07) ** 2) + .3 * ss(1.24, 1.36, y), .35 + .65 * np.exp(-((s - UPPER) / .09) ** 2))
        c[:, 3] = np.clip(crush, 0, 1)


class Pants(Net):
    part = 'pants'
    box = ((-.30, .0, -.22), (.30, 1.05, .22))
    def __init__(q, boots):
        q.boots, q.name = boots, 'pants_boots' if boots else 'pants_shoes'
    def around(q, b): return everything('tee')(b)
    def field(q, b): return lambda p: pants(b, p, q.boots, open=.04)
    def ends(q, b): return [(V(0, .20 if q.boots else .060, 0), V(0, -1, 0), False)]
    def weights(q, p, b):
        W, W0 = np.zeros((len(p), len(BONES)), F), np.zeros((len(p), len(BONES)), F)
        y = p[:, 1]
        t = ss(.965, .825, y - .25 * np.clip(np.abs(p[:, 0]) - .08, 0, .1))
        spine(W0, y)
        W += W0 * (1 - t)[:, None]
        leg_weights(W, b, p, t, .014)
        return W
    def uvs(q, p, b):
        a = np.abs(p[:, 0]) - b.hip[0]
        return np.stack([np.abs(np.arctan2(a, p[:, 2])) * .075, p[:, 1]], -1)
    def paint(q, p, n, c, b):
        y = p[:, 1]
        c[:, 2] = .15
        c[:, 3] = np.clip(.25 + .7 * np.exp(-((y - .50) / .08) ** 2) + .6 * np.exp(-((y - (.32 if q.boots else .12)) / .07) ** 2), 0, 1)


class Shoes(Net):
    part, step, relax, reach = 'shoe', .0125, 4, .05
    def __init__(q, boots):
        q.boots, q.name = boots, 'boots' if boots else 'shoes'
        q.tall = .245 if boots else .088
        q.box = ((-.20, -.01, -.13), (.20, q.tall + .02, .20))
    def field(q, b): return lambda p: b.shoe(p, q.tall)
    def around(q, b): return lambda p: np.minimum(b.shoe(p, q.tall), pants(b, p, q.boots, False))
    def keep(q, p, b): return (pants(b, p, q.boots, False) > -.006) | (p[:, 1] < q.tall - .05)
    def weights(q, p, b):
        W = np.zeros((len(p), len(BONES)), F)
        k = ss(.17, .07, p[:, 1])
        for S, m in (('L', p[:, 0] > 0), ('R', p[:, 0] <= 0)): W[:, B['foot' + S]], W[:, B['shin' + S]] = m * k, m * (1 - k)
        return W
    def uvs(q, p, b): return np.stack([p[:, 2] + .3, p[:, 1] + .3], -1)
    def paint(q, p, n, c, b):
        c[:, 3] = .25 + .5 * np.exp(-((p[:, 1] - .10) / .03) ** 2)
        c[:, 1] *= np.where(p[:, 1] < .017, .45, 1)


class Tubes(Part):
    """anéis de vértices ao longo de um eixo"""
    @staticmethod
    def quads(rings, sides, close):
        T = []
        for r in range(rings - 1):
            for k in range(sides):
                j = (k + 1) % sides
                a, b = r * sides, (r + 1) * sides
                T += [(a + k, b + k, b + j), (a + k, b + j, a + j)]
        if close: T += [((rings - 1) * sides + k, (rings - 1) * sides + (k + 1) % sides, rings * sides) for k in range(sides)]
        return np.array(T)


class Hands(Tubes):
    """as mãos: palma e cinco dedos, com a luz contínua entre eles"""
    traits = BODY
    def __init__(q): q.name = 'hands'
    def geo(q, tr):
        b = Body(**tr)
        P, N, G = [], [], []
        R = arm_frame(1)
        f = b.hand_field
        for n, S in b.hand_tubes():
            sides = 12 if n == 'palm' else 7
            C = np.array([s[0] for s in S], float)
            Tg = unit(np.gradient(C, axis=0))
            pts = []
            for (c, a, h), tg in zip(S, Tg):
                z = V(0, 0, 1) - tg * tg[2]; z = unit(z); x = np.cross(tg, z)
                th = np.arange(sides) / sides * 2 * np.pi
                co, si = np.cos(th), np.sin(th)
                if n == 'palm': co, si = np.sign(co) * np.abs(co) ** .85, np.sign(si) * np.abs(si) ** .85
                pts.append(c + np.outer(co * a, z) + np.outer(si * h, x))
            pts = np.concatenate(pts + [C[-1:] + Tg[-1:] * S[-1][1] * .5])
            P.append(pts); G.append((n, len(S), sides))
        p = np.concatenate(P).astype(F)
        nn = grad(f, p, .0022)
        out = []
        for sg in (1, -1):
            m = V(sg, 1, 1)
            out.append(((b.wr + p @ R.T) * m, (nn @ R.T) * m))
        return b, p, G, np.concatenate([o[0] for o in out]).astype(F), np.concatenate([o[1] for o in out]).astype(F)
    def rest(q, tr): return q.geo(tr)[3:]
    def build(q):
        b, l, G, p, n = q.geo({})
        T, o, W = [], 0, np.zeros((len(p), len(BONES)), F)
        N = len(l)
        for name, rings, sides in G:
            T.append(q.quads(rings, sides, True) + o)
            k = np.arange(o, o + rings * sides + 1)
            for S, d in (('L', 0), ('R', N)):
                y = l[k, 1]
                if name == 'palm':
                    w = ss(.016, -.008, y); W[k + d, B['hand' + S]], W[k + d, B['fore' + S]] = w, 1 - w
                elif name == 'thumb':
                    w = ss(-.020, -.040, y); W[k + d, B['thumb' + S]], W[k + d, B['hand' + S]] = w, 1 - w
                else:
                    ring = np.minimum((k - o) // sides, rings)
                    w1 = np.array([.15, 1, .5, 0, 0, 0, 0])[ring]; w2 = np.array([0, 0, .5, 1, 1, 1, 1])[ring]
                    W[k + d, B['fing' + S]], W[k + d, B['tip' + S]], W[k + d, B['hand' + S]] = w1, w2, 1 - w1 - w2
            o += rings * sides + 1
        T = np.concatenate(T); T = np.concatenate([T, T + N])
        ao = occlusion(b.hand_field, l, grad(b.hand_field, l, .002), .016, .75)
        ao = np.concatenate([ao, ao])
        nail = np.zeros(len(p))
        tip = np.concatenate([np.concatenate([np.repeat(np.arange(r), s), [r]]) >= r - 2 if nm != 'palm' else np.zeros(r * s + 1, bool) for nm, r, s in G])
        nail[:N], nail[N:] = tip, tip
        c = np.stack([np.zeros(len(p)), ao, nail, 0 * ao], -1)
        return p, n, orient(p, n, T), np.concatenate([l[:, [2, 1]], l[:, [2, 1]]]) + .5, c, W


class Arms(Tubes):
    """a pele do braço, do ombro ao punho (aparece com manga curta ou arregaçada)"""
    traits = BODY
    S = np.array([.07, .12, .17, .22, .255, .283, .31, .34, .375, .42, .47, .51, .535])
    def __init__(q): q.name = 'arms'
    def geo(q, tr):
        b = Body(**tr)
        th = np.arange(11) / 11 * 2 * np.pi
        o = np.array([np.cos(ARM), np.sin(ARM), 0])
        d = np.outer(np.cos(th), o) + np.outer(np.sin(th), [0, 0, 1.])
        f = lambda x: smin(b.arm(x), b.hand_field((x - b.wr) @ arm_frame(1)), .012)
        P = np.concatenate([raycast(f, b.sh + b.dir * s + V(0, 0, -.003), d, .14) for s in q.S]).astype(F)
        n = grad(f, P, .003)
        return b, np.concatenate([P, P * V(-1, 1, 1)]), np.concatenate([n, n * V(-1, 1, 1)])
    def rest(q, tr): return q.geo(tr)[1:]
    def build(q):
        b, p, n = q.geo({})
        N = len(p) // 2
        T = q.quads(len(q.S), 11, False)
        T = np.concatenate([T, T + N])
        W = np.zeros((len(p), len(BONES)), F)
        arm_weights(W, b, p, np.ones(len(p)))
        c = np.tile(V(0, 1, 0, 0), (len(p), 1))
        c[:, 1] = np.tile(np.repeat(np.interp(q.S, [.07, .2, .5, .53], [.7, .95, 1, .95]), 11), 2)
        return p, n, orient(p, n, T), np.tile(np.stack([np.tile(np.arange(11) / 11., len(q.S)), np.repeat(q.S, 11)], -1), (2, 1)), c, W


class Ears(Net):
    part, step, relax, reach, dark = 'skin', .0050, 3, .012, .9
    traits = ['masc', 'fem', 'child', 'baby', 'aged', 'ear', 'ear_point', 'skull_w', 'face_w']
    def __init__(q): q.name = 'ears'
    def build(q):
        h = Head()
        f = lambda p: h.ear((p - HO) / HH) * HH
        lo, hi = V(-.40, .28, -.16) * HH + HO, V(.40, .60, .06) * HH + HO
        p, quads = nets(f, lo, hi, .0046, 3)
        inn = h.f((p - HO) / HH) * HH > -.003
        quads = quads[inn[quads].any(1)]
        t = tris(p, quads)
        t, p, _ = used(t, p)
        q.p0 = p
        n = grad(f, p, .0012)
        W = np.zeros((len(p), len(BONES)), F); W[:, B['head']] = 1
        c = np.zeros((len(p), 4), F)
        c[:, 1] = occlusion(lambda x: np.minimum(f(x), h.f((x - HO) / HH) * HH), p, n, .014, .95)
        return p, n, orient(p, n, t), np.full((len(p), 2), .5), c, W
    def rest(q, tr):
        h, h0 = Head(**{k: v for k, v in tr.items() if k in FACE}), Head()
        f = lambda p: h.ear((p - HO) / HH) * HH
        p = q.p0
        if tr:
            l = (p - HO) / HH
            y = l[:, 1] - .44
            up = ss(0, .10, y)
            P = tr.get('ear_point', 0)
            l = l + np.stack([0 * y, y * .9 * P * up, -.05 * P * up], -1)
            s = 1 + .24 * tr.get('ear', 0)
            g = V(.30, .44, -.03) * np.stack([np.sign(l[:, 0]), 0 * y + 1, 0 * y + 1], -1)
            l = g + (l - g) * s + np.stack([np.sign(l[:, 0]) * (.012 * h.young + .016 * h.g['skull_w']), -.030 * h.young + 0 * y, 0 * y], -1)
            p = project(f, l * HH + HO, 14, .004)
            p = p + (h.warp(V(.29, .44, -.02)) - V(.29, .44, -.02)) * HH * np.stack([np.sign(l[:, 0]), 0 * y + 1, 0 * y + 1], -1)
        return p.astype(F), grad(f, p.astype(F), .0012)


class Cord(Part):
    """uma tira em volta de uma peça: gola, barra, punho, cinto. Traçada raio a raio, sem o serrilhado da grade"""
    traits = [t for t in BODY]
    def __init__(q, name, part, kind, spots, shade=.92): q.name, q.part, q.kind, q.spots, q.shade = name, part, kind, spots, shade
    def ring(q, b, spot):
        """[n,3] pontos da linha e o campo em que ela assenta"""
        what = spot[0]
        w = Wear(q.kind, b, q.name.startswith('belt')) if q.kind else None
        n = spot[-1]
        th = np.arange(n) / n * 2 * np.pi
        flat = np.stack([np.sin(th), 0 * th, np.cos(th)], -1)
        if what == 'level':  # em volta do corpo, numa altura
            f = lambda p: w.f3(p, sleeves=False, hole=False)
            C = raycast(f, V(0, spot[1], -.012), flat, .45)
            return C, f, 0
        if what == 'cuff':
            f = lambda p: w.f3(p)
            c, d = w.cut()
            o = np.array([np.cos(ARM), np.sin(ARM), 0])
            C = raycast(f, (c - d * .007).astype(F), np.outer(np.cos(th), o) + np.outer(np.sin(th), [0, 0, 1.]), .14)
            return C, f, 1
        if what == 'collar':
            f = lambda p: w.f3(p, hole=False)
            lo, hi = np.full(n, .02), np.full(n, 1.75)
            q0 = lambda a: np.stack([.16 * np.sin(th) * np.sin(a), 1.492 - .20 * np.cos(a), .004 + .20 * np.cos(th) * np.sin(a)], -1).astype(F)
            # ao longo de cada meridiano, onde o buraco encontra o pano: desce pela superfície do buraco
            c0 = V(0, 1.492, .004)
            def on(a):
                d = unit(q0(a) - c0)
                return raycast(lambda x: w.neck_hole(x), c0, d, .3)
            for _ in range(18):
                m = (lo + hi) / 2
                ins = f(on(m)) < 0
                lo, hi = np.where(ins, m, lo), np.where(ins, hi, m)
            return on(lo), f, 0
        if what == 'bootleg':
            f = lambda p: b.shoe(p, spot[1] + .01)
            C = raycast(f, V(b.an[0], spot[1] - .006, b.an[2] - .006), flat, .09)
            return C, f, 1
    def geo(q, tr):
        b = Body(**tr)
        P, N, I = [], [], []
        for spot, ru, rv in q.spots:
            C, f, mirror = q.ring(b, spot)
            for _ in range(2): C = (np.roll(C, 1, 0) + 2 * C + np.roll(C, -1, 0)) / 4
            C = C.astype(F)
            nn = grad(f, C, .004)
            Tg = unit(np.roll(C, -1, 0) - np.roll(C, 1, 0))
            Bn = unit(np.cross(Tg, nn)); nn = unit(np.cross(Bn, Tg))
            a = np.radians([-20, 35, 90, 145, 200])
            p = C[:, None] + Bn[:, None] * (np.cos(a) * ru)[None, :, None] + nn[:, None] * (np.sin(a) * rv)[None, :, None]
            m = unit(Bn[:, None] * (np.cos(a) / ru)[None, :, None] + nn[:, None] * (np.sin(a) / rv)[None, :, None])
            for sg in ((1, -1) if mirror else (1,)):
                P.append((p.reshape(-1, 3) * V(sg, 1, 1))); N.append((m.reshape(-1, 3) * V(sg, 1, 1))); I.append((len(C), 5))
        return b, np.concatenate(P).astype(F), np.concatenate(N).astype(F), I
    def rest(q, tr): return q.geo(tr)[1:3]
    def build(q):
        b, p, n, I = q.geo({})
        T, o, uv = [], 0, []
        for r, s in I:
            i, k = np.meshgrid(np.arange(r), np.arange(s - 1), indexing='ij')
            a = o + i * s + k; c = o + ((i + 1) % r) * s + k
            T += [np.stack([a, c, c + 1], -1).reshape(-1, 3), np.stack([a, c + 1, a + 1], -1).reshape(-1, 3)]
            uv.append(np.stack([np.repeat(np.minimum(np.arange(r), r - np.arange(r)) * .02, s), np.tile(np.arange(s) * .006, r)], -1))
            o += r * s
        W = np.zeros((len(p), len(BONES)), F)
        if q.kind:
            t = Top(q.kind)
            W = t.weights(p, b)
            if q.name == 'belt': W[:] = 0; spine(W, p[:, 1])
        else:
            for S, m in (('L', p[:, 0] > 0), ('R', p[:, 0] <= 0)): W[:, B['shin' + S]] = m
        W = W / np.maximum(W.sum(1, keepdims=True), 1e-6)
        c = np.tile(V(PARTS[q.part] / 16, q.shade, 0, .15), (len(p), 1))
        return p, n, orient(p, n, np.concatenate(T)), np.concatenate(uv), c, W


class Apron(Part):
    """o avental: uma folha de pano traçada sobre a roupa que está por baixo, então acompanha qualquer corpo"""
    traits = BODY
    def __init__(q, kind, bib): q.kind, q.bib, q.name = kind, bib, 'apron_%s%s' % (kind, '_bib' if bib else '')
    def rest(q, tr):
        w = Wear(q.kind, Body(**tr))
        belt, hem = w.k['belt'], w.k['hem']
        lo = hem + (.085 if hem > .4 else .20)
        k = float(np.interp(1.0, w.b.ys, w.b.w)) / .155  # quem é mais largo tem avental mais largo
        rows = [(y, np.interp(y, [lo, belt - .03, belt + .02], [.205 if hem < .4 else .175, .140, .125]) * k, np.interp(y, [lo, belt - .06, belt], [.013, .009, .003])) for y in np.linspace(lo, belt + .004, 13)]
        if q.bib: rows += [(y, np.interp(y, [belt, belt + .05, 1.30], [.120, .115, .080]) * (.5 + .5 * k), np.interp(y, [belt, belt + .04, 1.30], [.003, .009, .007])) for y in np.linspace(belt + .006, 1.30, 8)]
        u = np.linspace(-1, 1, 15)
        o = np.concatenate([np.stack([u * wd, np.full(15, y) - .006 * np.cos(u * 2) * (y < lo + .01), np.full(15, .0)], -1) for y, wd, _ in rows]).astype(F)
        f = lambda p: w.f3(p, sleeves=False, hole=False)
        p = raycast(f, o, np.tile(V(0, 0, 1), (len(o), 1)), .40)
        n = grad(f, p, .012)
        e = np.repeat([r[2] for r in rows], 15)[:, None]
        q.R = len(rows)
        return (p + n * e).astype(F), n
    def build(q):
        p, n = q.rest({})
        i = np.arange(q.R - 1)[:, None] * 15 + np.arange(14)
        a = i.ravel()
        t = np.concatenate([np.stack([a, a + 15, a + 16], -1), np.stack([a, a + 16, a + 1], -1)])
        c = np.zeros((len(p), 4), F)
        col = np.abs(np.tile(np.linspace(-1, 1, 15), q.R))
        c[:, 0], c[:, 1] = PARTS['apron'] / 16, np.where(col > .99, .72, 1.)
        c[:15, 1] = .75
        c[:, 2] = .15 + .5 * ss(1.0, .4, p[:, 1]); c[:, 3] = .25
        return p, n, orient(p, n, t), np.stack([np.abs(p[:, 0]), p[:, 1]], -1), c, Top(q.kind).weights(p, Body())


def pieces():
    L = [Skin(), Eyes(), Teeth(), Ears(), Hands(), Arms()]
    for k, d in Wear.KINDS.items():
        L.append(Top(k))
        s = [(('collar', 40), .0062, .0042), (('cuff', 18), .0065 if d['sleeve'] > 1.5 else .0055, .0034)]
        L.append(Cord('trim_' + k, 'top', k, s))
        if d['belt']:
            c = Cord('belt', 'leather', k, [(('level', d['belt'], 44), .0175, .0090)], 1.0); L.append(c); c.out = 'belt_' + k
    L += [Pants(True), Pants(False), Shoes(True), Shoes(False), Cord('boot_top', 'shoe', None, [(('bootleg', .243, 18), .0065, .0045)], .85)]
    L += [Apron('dress', False), Apron('tunic', True)]
    return L


def write(folder, L):
    """uma pasta de peças cruas; `bake.gd` as reduz, junta os níveis de detalhe e grava o molde que o jogo lê"""
    os.makedirs(folder, exist_ok=True)
    index = []
    for q in L:
        name = getattr(q, 'out', q.name)
        i, w = four(q.w)
        with open(f'{folder}/{name}.raw', 'wb') as f:
            for a in (q.p, q.n, np.asarray(q.uv, F), np.asarray(q.c, F), i, w): f.write(np.ascontiguousarray(a).tobytes())
            f.write(q.t.astype(np.int32).tobytes())
            for k in q.m: f.write(np.ascontiguousarray(q.m[k][0]).tobytes() + np.ascontiguousarray(q.m[k][1]).tobytes())
            lods = [np.asarray(l, np.int32) for l in getattr(q, 'lods', [])]
            for l in lods: f.write(l.tobytes())
        index.append(dict(name=name, verts=len(q.p), tris=len(q.t), traits=list(q.m), lods=[len(l) for l in lods]))
    return index


def bones_info():
    j0 = joints(Body())
    out = {}
    for t in BODY:
        d = joints(Body(**{t: 1.})) - j0
        if np.abs(d).max() > 1e-5: out[t] = d.round(5).tolist()
    # olhos e boca andam com os traços do rosto
    h0 = Head()
    for t in FACE:
        h = Head(**{t: 1.})
        d = np.array(out.get(t, np.zeros((len(BONES), 3)).tolist()))
        e = (h.warp(V(h.ex, h.ey, h.ez)) - h0.warp(V(h0.ex, h0.ey, h0.ez))) * HH if t != 'asym' else V(0, 0, 0)
        m = (h.warp(V(h.mw, h.my, .3)) - h0.warp(V(h0.mw, h0.my, .3))) * HH if t != 'asym' else V(0, 0, 0)
        for S, sg in (('L', 1), ('R', -1)):
            d[B['eye' + S]] = d[B['lid' + S]] = e * V(sg, 1, 1)
            d[B['lip' + S]] = m * V(sg, 1, 1)
        if np.abs(d).max() > 1e-5: out[t] = d.round(5).tolist()
    return dict(bones=BONES, rest=j0.round(5).tolist(), move=out)


_mine = {}


def work(job):
    """um traço de uma peça (cada processo monta a base da peça uma vez)"""
    i, tr = job
    if i not in _mine:
        _mine.clear()
        _mine[i] = pieces()[i].base()
    return _mine[i].trait(tr) if tr else _mine[i]


if __name__ == '__main__':
    from multiprocessing import Pool
    out, only = sys.argv[1], sys.argv[2].split(',') if len(sys.argv) > 2 else None
    L = pieces()
    names = [getattr(q, 'out', q.name) for q in L]
    todo = [i for i, n in enumerate(names) if not only or any(n.startswith(o) for o in only)]
    t0 = time.time()
    with Pool(int(os.environ.get('JOBS', '6'))) as pool:
        base = {i: pool.apply_async(work, ((i, None),)) for i in todo}
        jobs = [(i, tr) for i in todo for tr in L[i].traits]
        res = pool.map(work, jobs, 5)
        done = {i: b.get() for i, b in base.items()}
    for (i, tr), r in zip(jobs, res):
        if r is not None: done[i].m[tr] = r
    for i in todo: print(names[i], len(done[i].p), len(done[i].t), ' '.join(done[i].m), flush=True)
    index = write(out, [done[i] for i in todo])
    print('%.0fs' % (time.time() - t0))
    path = f'{out}/index.json'
    old = json.load(open(path))['pieces'] if only and os.path.exists(path) else []
    new = {p['name'] for p in index}
    json.dump(dict(bones_info(), pieces=[p for p in old if p['name'] not in new] + index), open(path, 'w'))
