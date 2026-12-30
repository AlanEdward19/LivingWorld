"""A cabeça: um campo em alturas de cabeça (y 0 = queixo, 1 = alto) e uma folha de linhas e colunas que passa pelas pálpebras e pela boca.
As mesmas linhas valem para qualquer rosto: cada traço é só outro lugar dos mesmos vértices."""
from field import *

# traços: cada um vira um molde de deslocamento; 0 = rosto neutro, 1 = o traço inteiro (negativo faz o contrário)
TRAITS = ['masc', 'fem', 'child', 'baby', 'aged', 'jaw', 'chin', 'chin_w', 'chin_l', 'cheek', 'cheekfat', 'long', 'face_w', 'mid', 'nose_l', 'nose_w', 'nose_out', 'nose_hump',
          'nose_up', 'nose_tip', 'nose_br', 'eye_big', 'eye_sep', 'eye_tilt', 'eye_open', 'eye_deep', 'hood', 'lip', 'mouth_w', 'brow', 'brow_h', 'brow_a', 'forehead', 'ear', 'ear_point',
          'skull_w', 'neck', 'asym']
RE = .0505  # o globo do olho
Z0 = -.05


class Head:
    def __init__(q, **g):
        q.g = {k: 0. for k in TRAITS}
        q.g.update(g)
        G = q.g
        y = q.young = max(G['child'], G['baby'])
        b = G['baby']
        q.ex = .137 + .019 * G['eye_sep'] + .004 * y
        q.ey = .497 - .036 * y - .030 * b
        q.ez = .262 - .004 * y - .016 * G['eye_deep']
        q.eye = 1 + .17 * G['eye_big'] + .30 * y + .14 * b + .05 * G['fem'] - .05 * G['masc'] - .06 * G['aged']
        q.tilt = .07 + .27 * G['eye_tilt'] + .05 * G['fem'] - .10 * G['aged']
        q.my = .222 + .008 * G['fem'] - .004 * y - .013 * G['mid']  # a altura da boca
        q.mw = .095 * (1 + .24 * G['mouth_w'] - .16 * y - .13 * b + .04 * G['masc'] - .02 * G['fem'])
        q.nb = .335 + .006 * G['fem'] - .030 * G['nose_l'] - .014 * G['mid'] - .004 * G['masc'] + .004 * y + .006 * b - .010 * G['aged']  # a base do nariz

    # ---- o campo
    def skull(q, p):
        G, y = q.g, p[:, 1]
        yo, b, m, f, o = q.young, G['baby'], G['masc'], G['fem'], G['aged']
        x, z = p[:, 0], p[:, 2]
        ax = np.abs(x)
        sw = 1 + .09 * G['skull_w']
        d = ell(p, (0, .655 + .012 * yo, -.070 - .01 * yo), ((.313 + .012 * yo + .020 * b) * sw, .345 - .008 * yo + .014 * b, .398 - .012 * yo + .010 * b))
        jaw = 1 + .115 * G['jaw'] + .07 * m - .055 * f - .05 * b
        ch = 1 + .065 * G['cheek'] + .05 * yo + .05 * b
        fat = G['cheekfat'] * .020 + .014 * yo + .016 * b
        cw = 1 + .24 * G['chin_w']
        yy = y
        ys = [-.02, .02, .07, .14, .22, .31, .40, .50, .60, .72, .80]
        w = np.array([.060 * cw, .118 * (.6 + .4 * jaw) * cw, .168 * (.4 + .6 * jaw) * (.5 + .5 * cw), .214 * jaw, .244 * jaw + fat, .264 * (.6 + .4 * ch) * (.35 + .65 * jaw) + fat, .284 * ch + fat * .6, .284 * (.6 + .4 * ch), .283, .280, .22])
        fr = np.array([.262, .318, .332, .322, .334, .338, .338, .336, .354 + .015 * G['brow'] + .008 * m, .334, .262]) + .012 * yo * np.array([0, 0, 0, .4, .5, .5, .5, .3, .6, 1.4, 2])
        fr = fr + G['forehead'] * np.array([0, 0, 0, 0, 0, 0, 0, 0, -.006, -.042, -.045])
        zf, W = spl(ys, fr, yy), spl(ys, w, yy)
        zz = np.where(z > 0, z / zf, z / .24)
        n = 2.12
        k = ((ax / W) ** n + np.abs(zz) ** n) ** (1 / n)
        face = np.maximum(smax((k - 1) * np.minimum(W, zf) * .9, y - .82, .24), -.022 - y)  # o alto do rosto some no crânio sem vinco na testa
        d = smin(d, face, .10)
        front = ss(.0, .16, z)
        def g(x0, y0, sx, sy): return np.exp(-((ax - x0) / sx) ** 2 - ((y - y0) / sy) ** 2) * front
        # maçã do rosto, vão sob ela, queixo, canto da mandíbula
        d = d - (.012 + .016 * G['cheek'] + .003 * f - .004 * yo) * g(.200, .420, .080, .078)
        d = d + (.006 + .004 * G['cheek'] + .012 * o - .009 * yo - .005 * f) * (1 - np.clip(G['cheekfat'], 0, 1)) * g(.215, .290, .060, .070)
        d = d - (.012 * yo + .010 * b + .010 * max(G['cheekfat'], 0)) * g(.165, .300, .085, .085)
        d = d - (.011 + .014 * G['chin'] + .008 * m - .007 * f - .008 * yo) * g(0, .055, .078 + .026 * G['chin_w'] + .014 * m - .016 * f, .045)
        d = d + .010 * g(0, .135, .080, .026)  # o vinco entre lábio e queixo
        ang = np.exp(-((ax - .225 * jaw) / .05) ** 2 - ((y - .155) / .060) ** 2 - ((z - .03) / .10) ** 2)
        d = d - (.004 + .009 * m + .006 * G['jaw'] - .004 * f - .006 * yo) * ang
        # arcada da sobrancelha e têmpora
        d = d - (.007 + .017 * G['brow'] + .008 * m - .006 * f - .008 * yo) * g(.105, .600, .085, .030)
        d = d + (.008 + .006 * o) * np.exp(-((ax - .285) / .05) ** 2 - ((y - .60) / .09) ** 2) * ss(.02, .14, z)
        # órbita
        pm = np.stack([ax, y, z], -1)
        d = smax(d, -ell(pm, (q.ex - .004, q.ey + .018, .412), (.092, .052, .088 - .012 * yo + .014 * G['eye_deep'])), .055)
        return d

    def nose(q, p, d):
        G = q.g
        yo, m, f = q.young, G['masc'], G['fem']
        ax = np.abs(p[:, 0])
        pm = np.stack([ax, p[:, 1], p[:, 2]], -1)
        out = (.074 + .031 * G['nose_out'] + .008 * m - .010 * f - .037 * yo - .000 * G['baby'] + .006 * G['aged'])
        wd = 1 + .38 * G['nose_w'] + .06 * m - .08 * f - .24 * yo - .08 * G['baby']
        yb = q.nb
        up = G['nose_up'] + .42 * yo + .12 * G['baby'] - .35 * G['aged']
        bulb = G['nose_tip']
        bridge = .338 - .017 * G['nose_br'] + .008 * m - .022 * yo - .006 * G['baby'] + .006 * G['nose_out']
        mid = np.array([0, (yb + .545 - .032 * yo) / 2 + .01, (bridge + .338 + out) / 2 + .022 * G['nose_hump'] + .002])
        top = np.array([0, .552 - .032 * yo, bridge - .004])
        tip = np.array([0, yb + .034 + .019 * up, .336 + out - .004 * abs(up)])
        r0, r1, r2 = .023 * (.7 + .3 * wd) * (1 + .34 * G['nose_br']), .027 * (.6 + .4 * wd) * (1 + .22 * G['nose_br']), .036 * (.5 + .5 * wd) * (1 + .26 * bulb)
        b = smin(cone(p, top, mid, r0, r1), cone(p, mid, tip, r1, r2), .02)
        b = smin(b, ell(pm, (.046 * wd, yb + .022, .336 + out * .42), (.024 * (.7 + .3 * wd), .023, .038)), .024)
        b = smin(b, cone(p, (0, .50 - .032 * yo, .325 - .012 * yo), (0, yb + .030, .330 + out * .35), .028, .042 * (.6 + .4 * wd)), .020)  # o corpo do nariz, até o rosto
        b = smin(b, cone(p, (0, yb + .010 + .010 * up, .340 + out * .72), (0, yb - .006, .345), .012, .014), .016)  # o septo
        if yo: b = smin(b, ell(pm, (0, yb - .012, .330), (.034, .034, .020 * yo)), .03)  # na criança o nariz nasce macio do lábio, sem degrau
        d = smin(d, b, .050)
        return smax(d, -ell(pm, (.021 * wd, yb + .002, .340 + out * .50), (.0100 * wd * (1 - .30 * yo), .008 * (1 - .25 * yo), .016)), .012)

    def mouth_line(q, ax):
        """a linha entre os lábios: o arco do lábio de cima e os cantos"""
        t = np.clip(ax / q.mw, 0, 1.3)
        return q.my + .0045 * (1 - .55 * q.young) * np.cos(np.pi * np.clip(t * 1.5, 0, 1)) * (t < .67) - .004 * (1 - 2.3 * q.young) * (t >= .67) + .001 * np.clip(t - .67, 0, .7) * (1 - 6. * q.g['aged'])

    def lips(q, p, d):
        G = q.g
        yo = q.young
        x, y, z = p[:, 0], p[:, 1], p[:, 2]
        ax = np.abs(x)
        full = 1 + .58 * G['lip'] + .16 * G['fem'] - .12 * G['masc'] - .28 * G['aged'] + .10 * yo
        w = q.mw
        ly = q.mouth_line(ax)
        t = np.clip(ax / w, 0, 1.4)
        tp = np.sqrt(np.clip(1 - t ** 2.2, 0, 1))
        base = .338 - .010 * G['aged'] - .003 * yo
        curve = -.075 * (ax / .1) ** 2 * .38
        up = ell(np.stack([x, y - ly - .014 * full * tp, z - curve], -1), (0, 0, base), (w * 1.04, .0165 * full, .026 + .004 * full))
        lo = ell(np.stack([x, y - ly + .016 * full * tp, z - curve], -1), (0, 0, base - .003), (w * .90, .0195 * full, .025 + .006 * full))
        d = smin(d, up, .018)
        d = smin(d, lo, .018)
        d = d + .0035 * np.exp(-(ax / .012) ** 2 - ((y - (ly + .050)) / .024) ** 2) * (z > .2)  # o sulco do nariz à boca
        d = d + .006 * np.exp(-((ax - w * 1.08) / .022) ** 2 - ((y - ly) / .018) ** 2) * (z > .1)  # o canto recolhe
        return smax(d, -(np.sqrt((y - ly) ** 2 + ((z - curve - base - .034) / 2.2) ** 2) - .0050 + np.clip(ax - w * .94, 0, None) * .5), .007)

    def neckf(q, p):
        G = q.g
        yo = q.young
        r = .188 + .030 * G['masc'] - .024 * G['fem'] + .030 * G['neck'] - .040 * yo - .008 * G['aged']
        d = cone(p, (0, .22, -.110), (0, -.75, -.165), r, r * 1.04)
        ax = np.abs(p[:, 0])
        pm = np.stack([ax, p[:, 1], p[:, 2]], -1)
        # o músculo do lado do pescoço, da orelha ao meio do colo
        st = cone(pm, (.185, .16, -.075), (.040, -.70, .035), .034, .030)
        d = smin(d, st + .006 + .010 * yo - .004 * G['masc'], .05)
        if G['masc'] > 0:
            d = smin(d, ell(p, (0, -.20, .085), (.034, .046, .030 * G['masc'])), .04)  # o gogó
        return d

    def f(q, p):
        """a cabeça sem o corte dos olhos (a folha abre as pálpebras)"""
        d = q.skull(p)
        G = q.g
        ax = np.abs(p[:, 0])
        pm = np.stack([ax, p[:, 1], p[:, 2]], -1)
        lid = ln(pm - V(q.ex, q.ey, q.ez)) - (RE * (.55 + .45 * q.eye) + .0085)
        d = smin(d, lid, .020)
        d = q.nose(p, d)
        d = q.lips(p, d)
        o = G['aged']
        y, z = p[:, 1], p[:, 2]
        if o:  # a face desce: o sulco do nariz à boca, a bolsa sob o olho, a papada
            fold = .062 + .40 * np.clip(q.nb - y, 0, 1)
            d = d + .0110 * o * np.exp(-((ax - fold) / .011) ** 2) * ss(q.my - .06, q.my + .02, y) * ss(q.nb + .035, q.nb - .01, y) * (z > .1)
            d = d - .0085 * o * np.exp(-((ax - fold - .038) / .026) ** 2 - ((y - .285) / .05) ** 2) * (z > .1)
            d = d - .0065 * o * np.exp(-((ax - q.ex) / .05) ** 2 - ((y - q.ey + .070) / .014) ** 2) * (z > .1)
            d = d - .014 * o * np.exp(-((ax - .165) / .05) ** 2 - ((y - .10) / .05) ** 2) * (z > .0)
        return smin(d, q.neckf(p), .07 - .02 * q.young)

    # ---- o que muda o contorno inteiro: vale para a folha, os olhos, os dentes, as orelhas e o que assenta na cabeça
    def warp(q, p):
        G = q.g
        p = np.asarray(p, F).copy()
        x, y, z = p[..., 0], p[..., 1], p[..., 2]
        ax, sg = np.abs(x), np.tanh(x / .03)
        fade = ss(-.42, -.02, y)
        # a metade de baixo do rosto encurta ou alonga; o queixo, por si
        k = .13 * G['long'] - .15 * q.young - .05 * G['baby']
        dy = (np.minimum(y, .50) - .50) * k * fade * ss(-.30, .02, z) - .030 * G['chin_l'] * ss(.17, .02, y) * fade * ss(-.10, .10, z)
        # a abertura do olho não encolhe com o rosto estreito: o globo não encolhe junto, e sairia pela têmpora
        keep = 1 - np.exp(-((y - q.ey) / .075) ** 4) * ss(.255, .205, ax)
        dx = sg * (.030 * G['face_w'] + .010 * G['baby']) * keep * ss(.10, .27, ax) * ss(-.12, .12, y) * ss(.90, .55, y) * ss(-.40, -.05, z)
        a = G['asym']
        if a:
            fr = ss(.05, .22, z)
            dx = dx + a * fr * (.013 * np.exp(-((y - q.nb - .04) / .07) ** 2 - (x / .09) ** 2) - .012 * ss(.26, .04, y) * fade)
            dy = dy + a * fr * np.tanh(x / .07) * (.0075 * np.exp(-((y - q.my) / .06) ** 2) + .010 * np.exp(-((y - .62) / .05) ** 2) - .0035 * np.exp(-((y - q.ey) / .045) ** 2))
        p[..., 0] = x + dx; p[..., 1] = y + dy
        return p

    # ---- as pálpebras, em x a partir do centro do rosto
    def lids(q, ax):
        a = .0610 * (q.eye - .16 * q.young - .10 * q.g['baby'])
        s = np.clip((ax - q.ex) / a, -1, 1)
        rise = q.tilt * (ax - q.ex) * ss(1.9, .9, np.abs(ax - q.ex) / a)
        hu, hl = .0208 * q.eye * (1 + .30 * q.g['eye_open'] - .10 * q.g['hood'] + .22 * q.young - .16 * q.g['aged']), .0182 * q.eye * (1 + .16 * q.g['eye_open'])
        up = hu * np.clip(1 - np.abs(s + .14 * (1 - s * s)) ** 2.2, 0, 1) ** .80
        lo = hl * np.clip(1 - np.abs(s - .16 * (1 - s * s)) ** 2.1, 0, 1) ** .85
        return q.ey + rise - lo, q.ey + rise + up, np.abs(ax - q.ex) < a

    # ---- a folha
    COLS = np.radians(np.array([0, 2.2, 4.4, 6.6, 8.8, 11, 13.4, 15.8, 18.4, 21, 23.6, 26.2, 28.8, 31.4, 34, 37, 41, 46, 53, 61, 70, 80, 92, 106, 122, 142, 161, 180]))

    def sheet(q):
        """pontos [linha, coluna(−180..180), 3]; devolve também o nome das linhas especiais"""
        th = np.concatenate([-q.COLS[::-1], q.COLS[1:]])[:-1]  # 180 = -180: uma coluna só
        n = len(th)
        at = np.abs(th)
        reach = np.interp(at, np.radians([0, 34, 60, 90, 180]), [.375, .372, .33, .30, .40])
        ax = reach * np.sin(np.minimum(at, np.pi / 2))
        side = ss(np.radians(46), np.radians(78), at)
        # as colunas do olho andam com ele: paradas, o olho que muda de lugar e de tamanho passava de uma coluna a outra, e na soma dos traços o globo furava a pele
        a0, a1 = .0610, .0610 * (q.eye - .16 * q.young - .10 * q.g['baby'])
        inn, out = (q.ex - a1) - (.137 - a0), (q.ex + a1) - (.137 + a0)
        go = np.where(ax < .137 - a0, inn * ss(.034, .137 - a0, ax), np.where(ax > .137 + a0, out * ss(.300, .137 + a0, ax), inn + (out - inn) * (ax - .137 + a0) / (2 * a0)))
        eax = ax + go
        Lo, Up, op = q.lids(eax)
        op = np.abs(ax - .137) < a0
        ly = q.mouth_line(ax)
        inm = np.sqrt(np.clip(1 - (ax / (q.mw * 1.0)) ** 2.4, 0, 1))
        full = 1 + .58 * q.g['lip'] + .16 * q.g['fem'] - .12 * q.g['masc'] - .28 * q.g['aged'] + .10 * q.young
        deg = np.degrees(at)
        J = np.interp(deg, [0, 18, 40, 62, 80, 100, 130, 180], [-.004, .002, .045, .105, .160, .215, .190, .160])
        J = J - .010 * q.g['masc'] * (deg < 80) + .0 * n
        cup = .008 * np.exp(-((ax - .020) / .013) ** 2) - .003 * np.exp(-(ax / .008) ** 2)
        lb = ly - .0335 * full * inm - .007
        ub = ly + (.0270 * full + cup) * inm + .007
        nb, ey = q.nb, q.ey
        # (nome, altura na frente, altura no lado)
        gap = Up - Lo
        # a sobrancelha sobe, desce e inclina com a pessoa
        bh = (.018 * q.g['brow_h'] + .017 * q.g['brow_a'] * np.clip((ax - .125) / .085, -1.2, 1.2) - .010 * np.abs(q.g['brow_a']) * 0 - .010 * q.g['aged'] * np.clip((ax - .10) / .08, 0, 1.2)) * ss(.30, .24, ax)
        R = [('jaw', J, J)]
        for t in (.30, .58, .82): R.append(('', mix(J + .004, lb, t), None))
        R += [('lb', lb, None), ('lm', mix(lb, ly, .5), None), ('m0', ly - .0004, None), ('m1', ly + .0004, None), ('um', mix(ly, ub, .5), None), ('ub', ub, None)]
        R += [('', mix(ub, nb - .008, .45), None), ('nb', np.full(n, nb - .012), None)] + [(k, np.full(n, nb - .012 + (ey - .062 - nb + .012) * t), None) for k, t in (('', .134), ('', .268), ('', .411), ('tip', .571))]
        R += [('', np.full(n, nb - .012 + (ey - .062 - nb + .012) * .786), None), ('', np.full(n, ey - .062), None), ('', mix(ey - .062, Lo, .58), None), ('l0', Lo - .0075, None), ('L', Lo, None)]
        R += [('U', np.maximum(Up, Lo + .0005), None), ('u0', Up + .0085, None), ('crease', Up + .0200 - .0095 * q.g['hood'], None), ('', mix(Up + .020, .585 + bh, .55), None)]
        R += [('br0', .592 - .022 * q.young + bh, None), ('brow', .617 - .022 * q.young + bh, None), ('br1', .645 - .020 * q.young + bh, None), ('', np.full(n, .690), None), ('top', np.full(n, .735), None)]
        Y = np.array([r[1] for r in R])
        k = len(R)
        # longe da boca e do nariz as linhas de baixo do olho se espalham por igual: sem degrau de luz na bochecha
        iL = [r[0] for r in R].index('L')
        cheek = ss(np.radians(17), np.radians(36), at)
        t = np.linspace(0, 1, iL + 1)[:, None]
        Y[:iL + 1] = mix(Y[:iL + 1], J + (Lo - J) * t, cheek)
        even = J + (0.735 - J) * (np.linspace(0, 1, k)[:, None])
        Y = mix(Y, even, ss(np.radians(39), np.radians(66), at))
        Y = np.maximum.accumulate(Y + np.arange(k)[:, None] * 1e-5, 0)
        pts = []
        dirs = np.stack([np.sin(th), 0 * th, np.cos(th)], -1)
        f = q.f
        for r in range(k):
            o = np.stack([0 * th, Y[r], np.full(n, Z0)], -1)
            w = np.sign(th) * np.arcsin(np.clip((ax + go * ss(.150, .075, np.abs(Y[r] - q.ey))) / reach, 0, 1))
            w = np.where(np.abs(go) > 1e-6, w, th)
            pts.append(raycast(f, o, np.stack([np.sin(w), 0 * w, np.cos(w)], -1), .75))
        P = np.array(pts)
        names = [r[0] for r in R]
        # a borda das pálpebras assenta no globo
        R1 = RE * (.55 + .45 * q.eye) + .0060
        for nm in ('L', 'U'):
            i = names.index(nm)
            dx, dy = np.abs(P[i, :, 0]) - q.ex, Y[i] - q.ey
            zz = q.ez + np.sqrt(np.clip(R1 ** 2 - dx ** 2 - dy ** 2, 0, None))
            P[i, op, 2] = zz[op]
        # o alto da cabeça em leque
        crown = []
        for a in (10, 21, 33, 46, 59, 72, 82):
            a = np.radians(a)
            d = np.stack([np.sin(th) * np.cos(a), np.full(n, np.sin(a)), np.cos(th) * np.cos(a)], -1)
            crown.append(raycast(f, np.array([0, .735, Z0]), d, .8))
        pole = raycast(f, np.array([0, .735, Z0 - .0]), np.array([[0, 1., 0]]), .8)
        crown.append(np.repeat(pole, n, 0))
        # sob o queixo e o pescoço
        ring = np.stack([.20 * np.sin(th), np.interp(deg, [0, 60, 100, 180], [-.115, -.075, .02, .06]), -.10 + .20 * np.cos(th)], -1)
        under = []
        for t in (.72, .42, .18):
            g = mix(ring, P[0], t)
            o = np.array([0, .20, -.03])
            under.append(raycast(f, o, unit(g - o), .9))
        neck = [raycast(f, np.stack([0 * th, ring[:, 1] - e, np.full(n, -.115)], -1), dirs, .6) for e in (.03, .13)]
        neck += [raycast(f, np.stack([0 * th, np.full(n, y0), np.full(n, -.13)], -1), dirs, .6) for y0 in (-.36, -.52, -.68)]
        A = np.concatenate([np.array(neck[::-1]), np.array(under[::-1]), P, np.array(crown)])
        q.names = [''] * (len(neck) + len(under)) + names + [''] * len(crown)
        q.open = op
        q.th = th
        return A

    def ear(q, p):
        """a orelha direita e a esquerda (pelo módulo de x)"""
        G = q.g
        s = 1 + .24 * G['ear'] + .09 * G['aged'] + .04 * G['masc'] - .05 * G['fem'] - .02 * q.young
        c0 = np.array([.292 + .012 * q.young + .016 * G['skull_w'], .440 - .030 * q.young, -.030])
        a = np.stack([np.abs(p[:, 0]), p[:, 1], p[:, 2]], -1) - c0
        t = .42
        u, w = a[:, 0] * np.cos(t) + a[:, 2] * np.sin(t), -a[:, 0] * np.sin(t) + a[:, 2] * np.cos(t)
        y = a[:, 1] * np.cos(.14) - w * np.sin(.14)
        w = a[:, 1] * np.sin(.14) + w * np.cos(.14)
        P_ = G['ear_point']
        if P_:
            up = ss(.0, .12, y)
            y = y / (1 + .95 * P_ * up)
            w = (w + .055 * P_ * up) * (1 + 1.3 * P_ * ss(.03, .13, y))
        l = np.stack([u, y, w], -1) / s
        wd = .056 * (1 - .24 * ss(.0, -.11, l[:, 1]))
        k = np.sqrt((l[:, 2] / wd) ** 2 + ((l[:, 1] - .004) / .114) ** 2)
        body = np.maximum((k - 1) * wd * .8, np.abs(l[:, 0] - .010 * ss(.4, 1., k)) - .0105)
        body = smax(body, (k - 1) * wd * .7, .010)
        rim = np.sqrt(((k - .87) * wd) ** 2 + (l[:, 0] - .016) ** 2) - .0088  # a borda enrolada
        rim = rim + .012 * ss(-.03, -.075, l[:, 1])
        d = smin(body, rim, .008)
        shell = ell(l, (.020, -.012, .010), (.022, .052, .031))  # a concha
        d = smax(d, -shell, .010)
        anti = np.sqrt((np.sqrt((l[:, 2] - .008) ** 2 + ((l[:, 1] + .012) / 1.6) ** 2) - .037) ** 2 + (l[:, 0] - .010) ** 2) - .0065
        d = smin(d, anti + .02 * ss(.0, .03, l[:, 2]), .007)
        return d * s
