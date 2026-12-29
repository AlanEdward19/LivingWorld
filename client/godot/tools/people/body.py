"""O corpo do pescoço para baixo e a roupa que o segue, em metros, de braços abertos (42 graus). Cada traço muda os volumes por baixo; a roupa
cai a partir deles."""
from field import *

TRAITS = ['masc', 'fem', 'frame', 'muscle', 'legs', 'thin', 'belly', 'hips', 'fatup', 'preg', 'old', 'child', 'baby']
ARM = np.radians(42)
UPPER, FORE = .283, .252


class Body:
    def __init__(q, **g):
        q.g = {k: 0. for k in TRAITS}
        q.g.update({k: v for k, v in g.items() if k in q.g})
        G = q.g
        yo = q.young = max(G['child'], G['baby'])
        sx = .151 + .014 * G['masc'] - .015 * G['fem'] + .015 * G['frame'] + .008 * G['muscle'] - .010 * yo + .006 * G['fatup']
        q.sh = V(sx, 1.372 + .004 * G['masc'], -.014 + .010 * G['old'])
        d = np.array([np.sin(ARM), -np.cos(ARM), 0])
        q.dir = d
        q.el = (q.sh + d * UPPER).astype(F)
        q.wr = (q.el + d * FORE).astype(F)
        hx = .088 + .004 * G['fem'] - .002 * G['masc'] + .006 * G['frame'] + .010 * G['hips'] - .004 * yo
        q.hip = V(hx, .915, -.006)
        q.kn = V(hx * .55 + .046, .495, .004)
        q.an = V(hx * .45 + .056, .084, -.020)
        # estações do tronco: meia largura, frente, costas, recuo
        ys = q.ys = np.array([.80, .86, .92, .98, 1.04, 1.10, 1.16, 1.22, 1.28, 1.34, 1.385, 1.42, 1.455])
        def bump(c, s): return np.exp(-((ys - c) / s) ** 2)
        w = np.array([.120, .158, .167, .160, .144, .137, .141, .149, .154, .146, .118, .078, .056])
        fr = np.array([.055, .078, .086, .087, .087, .089, .094, .100, .103, .092, .074, .056, .046])
        bk = np.array([.080, .108, .114, .100, .088, .086, .094, .103, .108, .102, .086, .064, .050])
        w = w + G['masc'] * (.016 * bump(1.27, .11) + .007 * bump(1.08, .08) - .006 * bump(.90, .06))
        w = w + G['fem'] * (-.010 * bump(1.29, .10) - .016 * bump(1.10, .07) + .012 * bump(.90, .08))
        fr = fr + G['masc'] * .008 * bump(1.27, .09) - G['fem'] * .008 * bump(1.09, .08)
        bk = bk + G['fem'] * .010 * bump(.90, .06)
        w = w + G['frame'] * (.016 * bump(1.27, .14) + .012 * bump(.92, .12) + .008 * bump(1.08, .08))
        fr, bk = fr + G['frame'] * .008, bk + G['frame'] * .006
        w = w + G['muscle'] * (.020 * bump(1.29, .08) + .006 * bump(1.15, .08))
        fr, bk = fr + G['muscle'] * .014 * bump(1.30, .06), bk + G['muscle'] * .014 * bump(1.32, .08)
        w = w - G['thin'] * (.017 * bump(1.08, .12) + .012 * bump(1.28, .10) + .014 * bump(.91, .07))
        fr, bk = fr - G['thin'] * (.020 * bump(1.08, .12) + .008 * bump(1.28, .08)), bk - G['thin'] * (.020 * bump(.90, .06) + .007)
        w = w + G['belly'] * (.062 * bump(1.05, .13) + .020 * bump(1.24, .10) + .016 * bump(.90, .06))
        fr = fr + G['belly'] * (.088 * bump(1.045, .115) + .020 * bump(1.24, .09))
        bk = bk + G['belly'] * (.026 * bump(1.06, .12))
        w = w + G['hips'] * (.040 * bump(.905, .085) + .012 * bump(1.03, .08))
        bk = bk + G['hips'] * .036 * bump(.90, .075)
        fr = fr + G['hips'] * .012 * bump(.93, .08)
        w = w + G['fatup'] * (.022 * bump(1.28, .12) + .012 * bump(1.10, .08))
        fr, bk = fr + G['fatup'] * .022 * bump(1.27, .08), bk + G['fatup'] * .020 * bump(1.30, .10)
        fr = fr + G['old'] * (.018 * bump(1.05, .09) - .010 * bump(1.30, .06))
        bk = bk + G['old'] * (.016 * bump(1.32, .10) - .014 * bump(.90, .06))
        w = w - G['old'] * .008 * bump(1.30, .10)
        w = w + yo * (.010 * bump(1.08, .07) - .010 * bump(.90, .06) - .012 * bump(1.29, .1))
        fr = fr + yo * (.012 * bump(1.05, .09) - .010 * bump(1.30, .07)) + G['baby'] * .022 * bump(1.06, .10)
        bk = bk - yo * .010 * bump(.90, .06) - yo * .006
        q.w, q.fr, q.bk = w, fr, bk
        q.c = np.array([-.012] * 4 + [-.010, -.008, -.008, -.010, -.014, -.020, -.024, -.026, -.026]) + G['old'] * np.interp(ys, [1.1, 1.45], [0, .014])

    # ---- volumes
    def torso(q, p, w=None, fr=None, bk=None, grow=0.):
        G = q.g
        w, fr, bk = (q.w if w is None else w), (q.fr if fr is None else fr), (q.bk if bk is None else bk)
        t = loft(p, q.ys, w + grow, fr + grow, bk + grow, q.c, 2.35)
        a = np.stack([np.abs(p[:, 0]), p[:, 1], p[:, 2]], -1)
        # trapézio e clavícula: a queda do pescoço ao ombro
        s = q.sh
        r = .034 + .010 * G['muscle'] + .004 * G['masc'] - .005 * G['fem'] + .006 * G['fatup'] - .005 * G['thin']
        slope = limb(a, [(.018, 1.452 + .010 * G['muscle'], -.034), (s[0] * .50, 1.416 + .012 * G['muscle'], -.030), (s[0] * .96, s[1] + .016, -.014)], [r + .004 + grow, r - .002 + grow, r - .007 + grow], .02)
        t = smin(t, slope, .045)
        bust = G['fem'] * (1 - q.young) * (1 + .35 * G['fatup'] + .10 * G['belly'] - .30 * G['thin'])
        if bust > 0:
            lowr = .030 * G['old']
            t = smin(t, ell(a, (.068, 1.262 - lowr, .066 + .4 * grow), np.array([.066, .064 + lowr * .3, .046]) * (.72 + .28 * bust) + grow), .055)
        if G['muscle'] > 0:  # peito
            t = smin(t, ell(a, (.075, 1.30, .060), np.array([.075, .052, .038]) * (.5 + .5 * G['muscle']) + grow), .045)
        if G['preg'] > 0:
            k = G['preg']
            t = smin(t, ell(p, (0, 1.045, .055), np.array([.128, .135, .125]) * (.45 + .55 * k) + grow), .07)
        if G['belly'] > 0:  # a barriga pesa para baixo
            t = smin(t, ell(p, (0, 1.015, .070), np.array([.140, .105, .095]) * (.35 + .65 * G['belly']) + grow), .08)
        return t

    def arm_r(q):
        G = q.g
        k = 1 + .10 * G['masc'] - .11 * G['fem'] + .06 * G['frame'] - .17 * G['thin'] - .07 * G['old'] + .04 * G['child'] + .30 * G['baby']
        m, f = G['muscle'], G['fatup']
        return np.array([.0420 + .008 * m + .005 * f, .0430 + .012 * m + .009 * f, .0430 + .011 * m + .014 * f, .0375 + .004 * m + .008 * f, .0390 + .008 * m + .007 * f, .0330 + .004 * m + .006 * f, .0245 + .002 * m + .003 * f]) * k

    def arm_pts(q):
        d = q.dir
        s, e, w = q.sh, q.el, q.wr
        back = np.array([0, 0, -.004])
        return [s + d * .012, s + d * .075, s + d * .175 + back, e, e + d * .055, e + d * .140, w]

    def arm(q, p, grow=0., upto=None):
        a = np.stack([np.abs(p[:, 0]), p[:, 1], p[:, 2]], -1)
        r = q.arm_r() + grow
        G = q.g
        d = limb(a, q.arm_pts(), r, .025)
        # deltoide: o ombro arredonda para fora e desce até o meio do braço
        o = np.array([np.cos(ARM), np.sin(ARM), 0])
        dr = np.array([.034, .056, .040]) * (1 + .04 * G['masc'] - .10 * G['fem'] + .16 * G['muscle'] + .04 * G['fatup'] - .14 * G['thin'] - .08 * G['old'])
        d = smin(d, ell(a, q.sh + q.dir * .050 - o * .003, dr + grow), .024)
        if G['muscle'] > 0:
            d = smin(d, ell(a, q.sh + q.dir * .160 + np.array([0, 0, .020]), np.array([.034, .062, .030]) * (.6 + .4 * G['muscle']) + grow), .02)
        return d

    def leg_r(q):
        G = q.g
        k = 1 + .02 * G['masc'] + .01 * G['fem'] + .05 * G['frame'] - .15 * G['thin'] - .06 * G['old'] + .02 * G['child'] + .22 * G['baby']
        m, h, b = G['legs'], G['hips'], G['belly'] * .4 + G['fatup'] * .3
        return np.array([.088 + .010 * m + .022 * h + .012 * b, .080 + .013 * m + .020 * h + .012 * b, .066 + .011 * m + .013 * h + .008 * b, .0530 + .003 * m + .005 * h, .0500 + .007 * m + .004 * h, .0540 + .011 * m + .006 * h, .0400 + .003 * m + .003 * h, .0330]) * k

    def leg_pts(q):
        H, K, A = q.hip, q.kn, q.an
        b = np.array([0, 0, 1.])
        return [H, mix(H, K, .30) + b * .006, mix(H, K, .68) + b * .006, K, mix(K, A, .16) - b * .008, mix(K, A, .33) - b * .018, mix(K, A, .70) - b * .008, A]

    def leg(q, p, grow=0., side=1, ease=None):
        a = np.stack([side * np.abs(p[:, 0]), p[:, 1], p[:, 2]], -1)
        r = q.leg_r() + grow + (0 if ease is None else np.asarray(ease))
        return limb(a, q.leg_pts(), r, .03)

    # ---- mão: comprimento para baixo (−y), dedo polegar para a frente (+z), palma para dentro (−x)
    def hand_tubes(q):
        G = q.g
        k = 1 + .07 * G['masc'] - .07 * G['fem'] + .05 * G['frame']
        fat = 1 + .10 * G['fatup'] + .10 * G['muscle'] + .16 * q.young - .06 * G['thin']
        T = []
        # palma: seções ao longo da mão (centro, meia largura z, meia espessura x)
        T.append(('palm', [((0, .012, 0), .0225, .0185), ((0, -.012, .001), .0250, .0165), ((-.001, -.036, .002), .0360, .0160), ((-.002, -.066, .001), .0405, .0145), ((-.004, -.092, 0), .0395, .0115), ((-.006, -.101, 0), .0350, .0070)]))
        for i, (z, l, r, dy) in enumerate([(.0285, .072, .0088, 0), (.0098, .080, .0091, .004), (-.0088, .074, .0087, .002), (-.0262, .058, .0076, -.006)]):
            c0 = np.array([-.003, -.084 - dy, z * .97])
            a, pts = .10 + .03 * i, [c0]
            for seg, bend in ((.46, .30), (.31, .34), (.23, .22)):
                pts.append(pts[-1] + np.array([-np.sin(a), -np.cos(a), .10 * z / .03 * .3]) * l * seg)
                a += bend
            T.append(('f%d' % i, [(pts[0], r * 1.02, r * 1.02), (mix(pts[0], pts[1], .55), r * .98, r * .98), (pts[1], r * 1.0, r * 1.02), (pts[2], r * .92, r * .92), (mix(pts[2], pts[3], .7), r * .82, r * .78), (pts[3], r * .45, r * .42)]))
        t0 = [np.array(v) for v in ((-.004, -.016, .018), (-.008, -.040, .040), (-.012, -.066, .052), (-.015, -.088, .055))]
        T.append(('thumb', [(t0[0], .0125, .0125), (mix(t0[0], t0[1], .6), .0128, .0122), (t0[1], .0112, .0108), (t0[2], .0098, .0095), (mix(t0[2], t0[3], .7), .0085, .0078), (t0[3], .0045, .0040)]))
        return [(n, [(np.asarray(c, float) * k, a * k * (.6 + .4 * fat), b * k * fat) for c, a, b in S]) for n, S in T]

    def hand_field(q, p):
        d = None
        for n, S in q.hand_tubes():
            for (c0, a0, b0), (c1, a1, b1) in zip(S[:-1], S[1:]):
                if n == 'palm':
                    m = (c0 + c1) / 2
                    e = ell(p, m, ((b0 + b1) / 2, abs(c0[1] - c1[1]) * .95 + .004, (a0 + a1) / 2))
                else: e = cone(p, c0, c1, (a0 + b0) / 2, (a1 + b1) / 2)
                d = e if d is None else smin(d, e, .009)
        return d

    # ---- pé calçado
    def shoe(q, p, tall):
        G = q.g
        k = 1 + .05 * G['masc'] - .06 * G['fem'] + .04 * G['frame']
        a = np.stack([np.abs(p[:, 0]), p[:, 1], p[:, 2]], -1) - V(q.an[0], 0, q.an[2])
        a = a / k
        ux = a[:, 0] - .10 * np.clip(a[:, 2], 0, 1)  # a ponta abre um pouco para fora
        b = np.stack([ux, a[:, 1], a[:, 2]], -1)
        d = smin(ell(b, (0, .034, -.026), (.034, .040, .040)), ell(b, (.001, .038, .040), (.037, .034, .072)), .035)
        d = smin(d, ell(b, (.002, .026, .108), (.043, .026, .056)), .030)
        d = smin(d, cone(b, (0, .075, .000), (0, .040, .070), .034, .024), .030)
        # cano: até `tall`
        r = q.leg_r()
        top = cone(b, (0, .05, -.004), (0, .30, -.012), .038, r[5] + .012 if tall > .12 else .046)
        d = smin(d, smax(top, p[:, 1] - tall, .006), .022)
        d = smax(d, .004 - a[:, 1], .008)
        sole = smax(ell(b, (.002, .010, .034), (.0475, .030, .118)), np.maximum(a[:, 1] - .016, -a[:, 1]), .003)  # a sola
        heel = smax(ell(b, (0, .010, -.028), (.040, .030, .040)), np.maximum(a[:, 1] - .024, -a[:, 1]), .003)
        return np.minimum(d, np.minimum(sole, heel)) * k


class Wear:
    """uma roupa de cima: barra, manga, folga, cinto e roda; cai do corpo que está dentro"""
    KINDS = dict(
        tunic=dict(hem=.585, sleeve=1.93, ease=.014, belt=1.035, flare=.046, sl=.0080, neck=(.052, .050)),
        dress=dict(hem=.150, sleeve=1.93, ease=.010, belt=1.105, flare=.104, sl=.0062, neck=(.062, .064)),
        tee=dict(hem=.850, sleeve=.66, ease=.016, belt=None, flare=.0, sl=.024, neck=(.050, .046)),
        shirt=dict(hem=.835, sleeve=1.95, ease=.017, belt=None, flare=.004, sl=.0115, neck=(.036, .030)),
        smock=dict(hem=.640, sleeve=1.40, ease=.022, belt=None, flare=.045, sl=.026, neck=(.056, .056)))

    def __init__(q, kind, body, simple=False, open=0.):
        q.k, q.b, q.kind, q.open = dict(Wear.KINDS[kind]), body, kind, open  # `open` = quanto o pano passa da barra, para a malha ser aberta nela
        k, b = q.k, body
        ys = b.ys
        e = k['ease']
        # o pano cai do que está mais para fora acima dele
        w, f, r = b.w + e, b.fr + e, b.bk + e
        fall = {'tunic': .90, 'dress': .86, 'tee': .965, 'shirt': .955, 'smock': 1.0}[kind]
        for a in (w, f, r):
            for i in range(len(ys) - 5, -1, -1): a[i] = max(a[i], a[i + 1] * fall)
        if k['belt']:
            g = np.exp(-((ys - k['belt']) / .035) ** 2)
            w, f, r = [mix(a, t + .008, g) for a, t in ((w, b.w), (f, b.fr), (r, b.bk))]
        q.wd, q.f, q.r = w, f, r
        q.fold = 0 if simple else 1

    def skirt(q, p):
        k, b = q.k, q.b
        top = k['belt'] or 1.02
        h = k['hem']
        i = lambda a, y: float(np.interp(y, b.ys, a))
        ys = [h - .60, h, mix(h, .86, .5), .80, .88, .95, top]
        fl = k['flare'] * (1 + .15 * b.g['fem'])
        hipw, hf, hb = max(max(b.w[1:4]), b.hip[0] + b.leg_r()[0] + .004) + k['ease'], max(q.f[1:4]), max(b.bk[1:4]) + k['ease']
        wa, fa, ba = i(q.wd, top) - .004, i(q.f, top) - .004, i(q.r, top) - .004
        w = [hipw + fl, hipw + fl, hipw + fl * .52, hipw + fl * .14, hipw + fl * .05, mix(hipw, wa, .35), wa]
        fr = [hf + fl * .9, hf + fl * .9, hf + fl * .5, hf + fl * .13, hf + .003, mix(hf, fa, .4), fa]
        bk = [hb + fl * .9, hb + fl * .9, hb + fl * .5, hb + fl * .14, hb + .002, mix(hb, ba, .4), ba]
        return loft(p, ys, np.array(w), np.array(fr), np.array(bk), np.full(7, -.012), 2.1)

    def cut(q):
        """onde a manga acaba e para onde aponta"""
        s, b = q.k['sleeve'], q.b
        return (b.sh + b.dir * UPPER * s if s <= 1 else b.el + b.dir * FORE * (s - 1)), b.dir

    def neck_hole(q, p):
        wd, dp = q.k['neck']
        G = q.b.g
        grow = .010 * G['masc'] + .012 * G['muscle'] + .010 * G['fatup'] - .006 * G['fem'] - .006 * q.b.young
        p = np.stack([p[:, 0], np.minimum(p[:, 1], 1.485), p[:, 2]], -1)  # acima do meio, um cano aberto
        return ell(p, (0, 1.485, .000), (.070 + grow + .16 * wd, (.040 + dp * .62), .070 + grow + .55 * dp))

    def f3(q, p, hole=True, sleeves=True):
        k, b = q.k, q.b
        y = p[:, 1]
        t = b.torso(p, q.wd, q.f, q.r) - (0 if k['belt'] else .001)
        t = np.minimum(t, b.torso(p) - k['ease'] * .55)
        if k['hem'] < .80: t = smin(t, q.skirt(p), .025)
        else:
            t = smin(t, smax(b.leg(p, k['ease']), y - .92, .03), .05)
        th = np.arctan2(p[:, 0], p[:, 2])
        if q.fold and k['hem'] < .80:
            dn = ss(.96, k['hem'] + .05, y)
            n = 11 if k['hem'] < .3 else 9
            t = t - (.0105 if k['hem'] < .3 else .0070) * dn * np.sin(n * th + 1.4 * np.sin(2 * th + .8) + 2.2 * y)
        if q.fold and k['belt']:  # o pano repuxa no cinto e folga acima dele
            t = t - .0060 * np.exp(-((y - k['belt'] - .050) / .032) ** 2) - .0028 * np.sin(17 * th + 1) * np.exp(-((y - k['belt']) / .07) ** 2) * (1 - .8 * np.exp(-((y - k['belt']) / .012) ** 2))
        if sleeves:
            c, d = q.cut()
            a = np.stack([np.abs(p[:, 0]), y, p[:, 2]], -1)
            al = (a - np.asarray(c, F)) @ np.asarray(d, F)
            s = (a - b.sh) @ np.asarray(d, F)
            el = ss(.10, .24, s) * ss(.46, .30, s)
            loose = k['sl'] + (.007 * ss(.30, .46, s) if k['sleeve'] > 1.5 else 0)
            m = b.arm(p, 0) - loose
            if q.fold:
                ang = np.arctan2(a[:, 2], (a - b.sh) @ np.array([np.cos(ARM), np.sin(ARM), 0], F))
                m = m - .0020 * el * np.sin(s * 95 + 1.6 * np.sin(ang + .5)) * (.6 + .4 * np.cos(ang - 1.2)) - (.0012 * np.sin(s * 70 + ang) * ss(.42, .50, s) if k['sleeve'] > 1.5 else 0)
            if k['sleeve'] > 1.5: m = m + (.010) * ss(-.030, -.004, al)  # o punho fecha
            m = smax(m, al - q.open, .006)
            t = smin(t, m, .018 + .014 * ss(1.30, 1.40, y))
        t = smax(t, k['hem'] - q.open - y, .006)
        t = smax(t, y - (1.50 if hole else 1.462), .006)
        if hole: t = smax(t, -q.neck_hole(p), .004)
        return t


def pants(b, p, boots, fold=True, open=0.):
    y = p[:, 1]
    ease = np.array([.010, .012, .012, .013, .013, .010, .012, .014]) if not boots else np.array([.010, .012, .012, .012, .010, .008, .010, .010])
    f = lambda side: b.leg(p, 0, side, ease)
    d = smin(f(1), f(-1), .018)
    if fold:
        a = np.abs(p[:, 0])
        d = d - .0030 * np.sin(95 * (y + .4 * a) + 5 * p[:, 2]) * np.exp(-((y - .50) / .055) ** 2) - (.0036 * np.sin(105 * y + 12 * p[:, 2]) * np.exp(-((y - .135) / .05) ** 2) if not boots else .0040 * np.sin(80 * y + 9 * p[:, 2]) * np.exp(-((y - .37) / .05) ** 2))
    if boots: d = d + .012 * ss(.30, .25, y)  # por dentro do cano
    d = smin(d, smax(b.torso(p) - .007, y - 1.06, .01), .03)
    return smax(d, (.060 if not boots else .20) - open - y, .006)
