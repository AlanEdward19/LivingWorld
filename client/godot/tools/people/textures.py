"""Pinta as texturas comuns a todas as pessoas (python textures.py <pasta>): o rosto é um mapa só, no desenho da folha da cabeça; cada pessoa
liga mais ou menos de cada camada."""
import sys
from PIL import Image
from field import *
from head import Head

W, HT = 512, 1024
rs = np.random.RandomState(7)


def noise(w, h, cells, seed, wrap=False):
    r = np.random.RandomState(seed)
    a = r.uniform(-1, 1, (cells[1], cells[0])).astype(F)
    if wrap:
        a = np.tile(a, (3, 3))
        im = Image.fromarray(a).resize((w * 3, h * 3), Image.BICUBIC)
        return np.asarray(im)[h:2 * h, w:2 * w]
    return np.asarray(Image.fromarray(a).resize((w, h), Image.BICUBIC))


def save(path, *ch, mode=None):
    im = np.stack([np.clip(c, 0, 1) for c in ch], -1)
    Image.fromarray((im * 255 + .5).astype(np.uint8)).save(path)


def height_grad(h, k):
    gx = (np.roll(h, -1, 1) - np.roll(h, 1, 1)) * .5
    gy = (np.roll(h, -1, 0) - np.roll(h, 1, 0)) * .5
    return .5 + gx * k, .5 + gy * k


def face_grid():
    """x e y (alturas de cabeça) de cada ponto da textura, pela folha neutra"""
    from mold import Skin
    s = Skin(); s.build()
    h, A = s.shape({})
    u, v = s.uvg
    c0 = s.C // 2
    half = [c0 + k for k in range(len(h.COLS) - 1)]  # 0..180
    x = np.abs(np.concatenate([A[:, half, 0], A[:, :1, 0]], 1)); y = np.concatenate([A[:, half, 1], A[:, :1, 1]], 1); z = np.concatenate([A[:, half, 2], A[:, :1, 2]], 1)
    uu = np.append(u[half], .995)
    U = (np.arange(W) + .5) / W
    Vv = (np.arange(HT) + .5) / HT
    fc = np.interp(U, uu, np.arange(len(uu)))
    fr = np.interp(-Vv, -v, np.arange(len(v)))
    i, j = np.minimum(fr.astype(int), len(v) - 2), np.minimum(fc.astype(int), len(uu) - 2)
    a, b = (fr - i)[:, None], (fc - j)[None]
    def bil(g): return (g[i][:, j] * (1 - a) * (1 - b) + g[i + 1][:, j] * a * (1 - b) + g[i][:, j + 1] * (1 - a) * b + g[i + 1][:, j + 1] * a * b).astype(F)
    rows = {n: k for k, n in enumerate(h.names) if n}
    return h, bil(x), bil(y), bil(z), np.broadcast_to(fr[:, None], (HT, W)), rows


def strands(x, y, angle, freq, seed, long=6.):
    """fios: ruído esticado ao longo de `angle` (rad, campo)"""
    a = x * np.cos(angle) + y * np.sin(angle)
    b = -x * np.sin(angle) + y * np.cos(angle)
    n = 256
    g = noise(n, n, (64, 64), seed, True)
    def look(u, v): return g[(v * n).astype(int) % n, (u * n).astype(int) % n]
    return .5 + .5 * np.clip(look(a * freq / long, b * freq) * 1.3 + .6 * look(a * freq / long * 2 + .3, b * freq * 2.1), -1, 1)


def face(out):
    h, x, y, z, row, R = face_grid()
    # lábios
    ly = h.mouth_line(x)
    inm = np.sqrt(np.clip(1 - (x / (h.mw * .99)) ** 2.4, 0, 1))
    cup = .008 * np.exp(-((x - .020) / .013) ** 2) - .003 * np.exp(-(x / .008) ** 2)
    up, lo = ly + (.0255 + cup) * inm, ly - .0315 * inm
    lip = ss(.0035, -.0035, y - up) * ss(-.0045, .0045, y - lo) * ss(h.mw * 1.0, h.mw * .93, x) * (z > .1)
    lines = strands(x, y, np.full_like(x, np.pi / 2) + x * 2, 26, 3, 5)
    lip = lip * (.86 + .14 * lines)
    seam = np.exp(-((y - ly) / .0030) ** 2) * ss(h.mw * 1.03, h.mw * .92, x) * (z > .1)
    # sobrancelha: distância à linha do arco, para afinar ou engrossar
    t = np.clip((x - .045) / .165, 0, 1)
    arc = .590 + .020 * np.sin(np.clip(t * 1.1, 0, 1) * np.pi * .60) - .022 * ss(.62, 1.05, t)
    th = mix(.0290, .0150, ss(.35, 1., t)) * ss(-.02, .10, (x - .045) / .165 + .06)
    d = 1 - np.abs(y - arc) / np.maximum(th, 1e-4) * .55
    ang = mix(1.25, -.10, ss(0, .45, t)) + (arc - y) * 14
    fur = strands(x, y, ang, 40, 11, 7)
    brow = np.clip(d, 0, 1) * ss(.036, .060, x) * ss(.216, .190, x) * (z > .1) * (.70 + .34 * fur)
    # barba: região (costeleta, queixo, bigode) e fios
    top = np.interp(x, [0, .045, .10, .17, .235, .30], [.155, .150, .200, .270, .330, .47]).astype(F)
    jaw = np.minimum(top - y, (y + .02) * .6 + .5 * np.clip(-z + .05, 0, 1))
    mous = np.minimum(np.minimum(.305 - y + .10 * x, y - up - .001), .125 - x)
    must = np.maximum(jaw, np.maximum(mous, np.minimum(np.minimum(.105 - np.abs(x - .120) * 3.2, y - .10), .30 - y) * .5))
    chin = np.minimum(must, np.where((y < up + .002) & (x < h.mw * 1.05), np.maximum(lo - .004 - y, y - up), 9))
    reg = ss(-.004, .050, chin) * ss(-.12, .02, z)
    bf = strands(x, y, np.full_like(x, -np.pi / 2) + np.clip(x, 0, .3) * 1.2, 34, 21, 5)
    beard = reg * (.45 + .75 * bf)
    # couro cabeludo: positivo onde nasce cabelo
    zl = np.interp(y, [.10, .30, .42, .52, .60, .68, .76, .82, .88], [-.12, -.09, .060, .115, .150, .205, .255, .300, .40]).astype(F)
    wd = np.maximum(ss(-.05, .05, zl - z), ss(.865, .925, y))
    peak = .020 * np.exp(-(x / .07) ** 2)
    front = y - (.845 - peak - .06 * ss(.10, .24, x) + .015 * ss(.0, .10, x))
    sc = np.minimum(np.where(z > .05, np.maximum(front, (zl - z) * 1.0), 1.), y - .10 - .12 * ss(-.2, .02, z))
    sf = strands(x, y, np.full_like(x, np.pi / 2) - 1.2 * x, 24, 31, 8)
    scalp = np.clip(.5 + sc * 5.0 + (sf - .5) * .22 * np.exp(-(sc / .05) ** 2), 0, 1)
    save(f'{out}/face_paint.png', np.clip(lip * .8 + seam * .0, 0, 1), brow, beard, scalp)
    # marcas da idade
    wr = np.zeros_like(x)
    def line(dist, wdt, on): return np.exp(-(dist / wdt) ** 2) * on
    for y0, a in ((.695, .8), (.735, 1.), (.775, .8)): wr = np.maximum(wr, a * line(y - y0 - .010 * np.cos(x * 16) - .004 * noise(W, HT, (9, 5), int(y0 * 999)), .0042, ss(.235, .13, x) * (z > .1)))
    fold = .064 + .40 * np.clip(h.nb - y, 0, 1)
    wr = np.maximum(wr, line(x - fold, .0070, ss(h.my - .055, h.my + .01, y) * ss(h.nb + .030, h.nb - .005, y) * (z > .1)))
    wr = np.maximum(wr, .7 * line(x - .030 - .10 * np.clip(y - .59, 0, 1), .0040, ss(.575, .60, y) * ss(.68, .645, y) * (z > .1)))
    for k, a in enumerate((-.35, 0, .38)): wr = np.maximum(wr, .8 * line((y - h.ey) - a * (x - h.ex - .055), .0032, ss(h.ex + .072, h.ex + .092, x) * ss(h.ex + .145, h.ex + .11, x) * (z > .05)))
    for e, a in ((.052, .8), (.072, .55)): wr = np.maximum(wr, a * line(y - (h.ey - e + 3.2 * (x - h.ex) ** 2), .0042, ss(.075, .035, np.abs(x - h.ex)) * (z > .1)))
    wr = np.maximum(wr, .6 * line(x - h.mw * 1.12 - .15 * np.clip(h.my - y, 0, 1), .0055, ss(h.my - .085, h.my - .03, y) * ss(h.my, h.my - .012, y) * (z > .1)))
    for y0 in (-.16, -.27, -.38): wr = np.maximum(wr, .5 * line(y - y0 - .10 * np.clip(.03 - z, 0, .2), .0055, (z > -.05) * 1.))
    fre = np.zeros_like(x)
    r = np.random.RandomState(5)
    for _ in range(330):
        fx, fy, s = abs(r.normal(0, .135)), r.normal(.425, .062), r.uniform(.0018, .0042)
        if abs(fy - h.ey) < .035 and abs(fx - h.ex) < .07: continue
        i0, i1 = np.nonzero(np.abs(y[:, 40] - fy) < .03)[0], None
        fre = np.maximum(fre, r.uniform(.35, 1) * np.exp(-((x - fx) ** 2 + (y - fy) ** 2) / s ** 2))
    fre = fre * (z > .05)
    bl = np.exp(-((x - .195) / .075) ** 2 - ((y - .375) / .060) ** 2) + .55 * np.exp(-(x / .045) ** 2 - ((y - .372) / .035) ** 2) + .35 * np.exp(-(x / .06) ** 2 - ((y - .07) / .04) ** 2)
    bl = np.clip(bl * (.85 + .3 * noise(W, HT, (22, 40), 9)), 0, 1) * (z > .0)
    # cílios e a linha da pálpebra: seguem as linhas da folha, em qualquer rosto
    a = .0610
    s = np.clip((x - h.ex) / a, -1.4, 1.4)
    u0 = row - R['U']
    on = ss(1.12, .92, np.abs(s))
    lash = np.exp(-((u0 - .10) / .62) ** 2) * on * (u0 > -.8) * (.75 + .35 * np.clip(s, -.6, 1))
    lowl = np.exp(-((row - R['L'] + .15) / .55) ** 2) * on * .42 * (row < R['L'] + .8)
    cr = np.exp(-((row - R['crease']) / .30) ** 2) * ss(1.15, .8, np.abs(s)) * .42
    lash = np.maximum(np.maximum(lash, lowl), cr)
    nostril = np.exp(-((x - .024) / .013) ** 2 - ((y - h.nb - .000) / .010) ** 2) * (z > .3) * .85
    save(f'{out}/face_age.png', wr, fre, bl, np.maximum(np.maximum(lash, seam * .95), nostril))
    # relevo: rugas (idade) e poros
    gx, gy = height_grad(-wr, 1.6)
    po = noise(W, HT, (170, 340), 41) * .6 + noise(W, HT, (80, 160), 42) * .5
    px, py = height_grad(po, .30)
    save(f'{out}/face_bump.png', gx, gy, px, py)


def cloth(out):
    n = 512
    y, x = np.mgrid[0:n, 0:n].astype(F) / n
    def wave(k, ph, amp, warp): return amp * np.sin(2 * np.pi * (k * x + ph) + warp)
    w1 = 1.6 * noise(n, n, (3, 3), 1, True) + .8 * noise(n, n, (6, 4), 2, True)
    a = np.sin(2 * np.pi * 3 * x + w1 * 1.5)
    b = np.sin(2 * np.pi * 7 * x + w1 * 2.2 + 1)
    v = np.sign(a) * np.abs(a) ** .8 * .6 + .28 * b + .2 * noise(n, n, (14, 5), 3, True)  # caimento: dobras que descem
    # amassado: vincos curtos e inclinados que se cruzam
    w2 = 1.5 * noise(n, n, (4, 4), 5, True) + .7 * noise(n, n, (9, 9), 6, True)
    c = 1 - np.abs(np.sin(np.pi * (5 * y + 2 * x) + w2 * 1.7)) ** .7 * 1.6
    d = 1 - np.abs(np.sin(np.pi * (4 * y - 3 * x) + w2 * 2.1 + 2)) ** .7 * 1.6
    mask = ss(-.5, .7, noise(n, n, (5, 5), 8, True))
    # vincos macios e atravessados, sem cristas de minhoca
    def slant(k, l, seed): return noise(n, n, (k, l), seed, True)
    def shear(h, s): return np.stack([np.roll(h[:, i], int(i * s)) for i in range(n)], 1)
    cr = .9 * shear(slant(3, 9, 5), 1) + .8 * shear(slant(3, 8, 6), -1) + .5 * shear(slant(5, 16, 9), 1) * mask
    im = lambda h, s: np.asarray(Image.fromarray(np.tile(h, (3, 3)).astype(F)).resize((n * 3, n * 3))).copy()[n:2 * n, n:2 * n]
    def blur(h, r):
        for _ in range(r): h = (h + np.roll(h, 1, 0) + np.roll(h, -1, 0) + np.roll(h, 1, 1) + np.roll(h, -1, 1)) / 5
        return h
    v, cr = blur(v, 5), blur(cr, 26)
    save(f'{out}/cloth_folds.png', *height_grad(v, 9.), *height_grad(cr, 5.))
    n = 256
    y, x = np.mgrid[0:n, 0:n].astype(F) / n
    k = 32
    over = ((np.floor(x * k) + np.floor(y * k)) % 2)
    warp = np.abs(np.sin(np.pi * k * x)) ** .6; weft = np.abs(np.sin(np.pi * k * y)) ** .6
    irr = 1 + .35 * noise(n, n, (k, 6), 12, True) * (1 - over) + .35 * noise(n, n, (6, k), 13, True) * over
    h = np.where(over > .5, weft * (.55 + .45 * warp), warp * (.55 + .45 * weft)) * irr
    gx, gy = height_grad(h, .9)
    save(f'{out}/cloth_weave.png', gx, gy, np.clip(h * .8, 0, 1), .5 + .5 * np.clip(noise(n, n, (7, 7), 15, True) * .7 + noise(n, n, (23, 23), 16, True) * .5, -1, 1))


def hair(out):
    """quatro mechas: fios lisos, ondulados, cacheados e crespos; vermelho = tom do fio, verde = brilho, alfa = onde há fio"""
    n = 512
    y, x = np.mgrid[0:n, 0:n].astype(F) / n
    tone, a, spec = np.zeros((n, n), F), np.zeros((n, n), F), np.zeros((n, n), F)
    r = np.random.RandomState(3)
    q = n // 4
    for k, (wav, amp, count, tw) in enumerate([(1.0, .006, 95, .0038), (2.5, .035, 85, .0042), (6., .075, 75, .0050), (13., .10, 90, .0050)]):
        X, Y = (np.arange(q) + .5) / q, y[:, 0]
        t0, a0 = np.zeros((n, q), F), np.zeros((n, q), F)
        ph0 = r.uniform(0, 6)
        for s in range(count):
            u0 = r.beta(1.35, 1.35)
            end = 1 - .22 * abs(u0 * 2 - 1) ** 2 - r.beta(1.2, 1.6) * .55
            start = r.uniform(.0, .12) + .05 * abs(u0 * 2 - 1)
            ph = ph0 + r.normal(0, .35)
            c = .5 + (u0 - .5) * (.90 - .16 * ss(.35, 1.1, Y)) + amp * np.sin(2 * np.pi * wav * Y + ph) + .012 * np.sin(9 * Y + s)
            w = tw * 2.1 * r.uniform(.7, 1.4) * np.clip(ss(end + .02, end - .25, Y), .15, 1)
            m = np.exp(-((X[None] - c[:, None]) / w[:, None]) ** 2) * ((Y < end) & (Y > start))[:, None]
            tn = r.uniform(.45, 1)
            t0 = np.where(m > .35, mix(t0, tn, np.clip(m * 1.4, 0, 1)), t0)
            a0 = np.maximum(a0, m)
        tone[:, k * q:(k + 1) * q], a[:, k * q:(k + 1) * q] = t0, a0
    # o tom se espalha para fora do fio (sem borda preta no corte)
    fill, w = tone.copy(), (a > .3).astype(F)
    for _ in range(12):
        s = sum(np.roll(fill * w, d, ax) for ax in (0, 1) for d in (-1, 1)); c = sum(np.roll(w, d, ax) for ax in (0, 1) for d in (-1, 1))
        new = (w < .5) & (c > 0)
        fill[new] = (s / np.maximum(c, 1))[new]; w[new] = 1
    save(f'{out}/hair.png', fill, fill, fill, np.clip(a * 1.25, 0, 1))


if __name__ == '__main__':
    for f in (face, cloth, hair):
        if len(sys.argv) < 3 or f.__name__ in sys.argv[2]: f(sys.argv[1])
