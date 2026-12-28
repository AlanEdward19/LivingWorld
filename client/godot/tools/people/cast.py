"""O elenco do estúdio e as folhas de fotos: python cast.py <saída.json> [folhas]. É dado inventado, no mesmo formato que o jogo passa ao PersonForm."""
import json, sys

SKIN = dict(clara='#e6bb9c', rosada='#dfa98a', media='#c98f66', morena='#a86f47', escura='#7a4c30', negra='#573423')
HAIR = dict(preto='#1c1613', castanho='#3b2619', claro='#6d4a2c', ruivo='#7c3a1c', loiro='#a8824c')
EYE = dict(castanho='#4a3222', mel='#7a5a2c', verde='#5c7350', azul='#5b7d95', preto='#2a1d16')
OUT = ['#7c7a58', '#6f7f8a', '#8a5a48', '#9a8a66', '#5d6b57', '#86707e', '#a08048', '#56687a', '#75604c', '#94655a', '#667060', '#8b8778']


def P(sex, age, h=0, body=None, face=None, skin='clara', hair='castanho', eye='castanho', cut='short', wear=None, color=None, **k):
    w = dict(wear or {})
    if color is not None: w.setdefault('colors', {}); w['colors'] = dict(dict(top=OUT[color % 12]), **w['colors'])
    return dict(dict(sex=dict(m='Male', f='Female')[sex], age=age, height_cm=h, body=body or {}, face=face or {}, skin=SKIN.get(skin, skin), hair=HAIR.get(hair, hair), eye=EYE.get(eye, eye), cut=cut, wear=w), **k)


# as mesmas seis pessoas das outras folhas
def C(**k): return dict(colors={a: '#' + v for a, v in k.items()})
SIX = [
    P('m', 6, 115, dict(fat=.45), dict(ear=.7, nose_out=.4), '#d9a680', '#5a3a26', '#5b7a55', 'messy', dict(C(top='8c8262', pants='5a5346', shoe='4a3626'), top='tunic', sleeve=1.45), freckles=.7),
    P('f', 24, 166, dict(fat=.38, muscle_arms=.4), dict(cheek=.75, lips=.7, eye_big=.65, jaw=.35), '#8a5a40', '#2a1d18', '#4a2f1e', 'wavy', dict(C(top='6d7f8c', pants='5b5145', shoe='4a3626'), top='dress')),
    P('m', 29, 181, dict(fat=.35, muscle_arms=.7, muscle_trunk=.7, frame=.6), dict(jaw=.7, brow=.65, nose_long=.6), '#e6bd9c', '#8a6238', '#6d5136', 'short', dict(C(top='a58a63', pants='4f4a42', shoe='3f2e23'), top='tunic'), beard=.45),
    P('f', 34, 160, dict(fat=.68, fat_hips=.75), dict(cheek=.6, long=.35, nose_wide=.6), '#c99873', '#4b3021', '#4b3a28', 'tuft', dict(C(top='76845f', apron='cfc4ac', shoe='51392a', hat='d8d0be'), top='dress', hat='coif', apron=True)),
    P('m', 41, 176, dict(fat=.78, fat_belly=.8, muscle_arms=.75, frame=.75), dict(jaw=.6, nose_wide=.75, nose_out=.6, lips=.4), '#b27a56', '#231a16', '#33241a', 'crop', dict(C(top='96594a', pants='4c463d', shoe='3f2e23', apron='5a4231', hat='4a5058'), top='tunic', hat='felt', apron=True, sleeve=1.40), beard=.75),
    P('f', 69, 156, dict(fat=.50, stoop=.6), dict(long=.6, nose_out=.65, cheek=.6), '#d3a987', '#6a5a4a', '#5e6a70', 'bun', dict(C(top='8d7a5e', shoe='4c3828'), top='dress')),
]
TWELVE = [
    P('m', 27, 188, dict(fat=.12, muscle_arms=.2, muscle_trunk=.2, frame=.35), dict(long=.85, jaw=.35, nose_long=.8, nose_out=.7, ear=.75), 'clara', 'claro', 'azul', 'messy', dict(top='tunic'), 0),
    P('f', 31, 158, dict(fat=.80, fat_hips=.85), dict(cheek=.65, long=.25, lips=.6), 'rosada', 'ruivo', 'verde', 'bun', dict(top='dress'), 1, freckles=.6),
    P('m', 35, 178, dict(muscle_arms=1., muscle_trunk=1., muscle_legs=.8, frame=.85, fat=.42), dict(jaw=.9, brow=.8, chin=.7), 'escura', 'preto', 'preto', 'crop', dict(top='tee', boots=True), 2, beard=.35),
    P('f', 23, 174, dict(fat=.25, muscle_arms=.4), dict(cheek=.8, jaw=.35, eye_tilt=.7, long=.6), 'negra', 'preto', 'preto', 'afro', dict(top='dress'), 6),
    P('m', 48, 169, dict(fat=.95, fat_belly=1., frame=.6, muscle_arms=.4), dict(long=.2, nose_wide=.8, jaw=.6), 'rosada', 'castanho', 'castanho', 'ring', dict(top='shirt'), 8, beard=.7, bald=1.),
    P('f', 45, 163, dict(fat=.45, muscle_arms=.75, muscle_trunk=.6, frame=.75), dict(jaw=.7, nose_wide=.6, brow=.6), 'morena', 'preto', 'castanho', 'braid', dict(top='smock', sleeve=1.0), 9),
    P('m', 22, 164, dict(fat=.30, muscle_arms=.45, frame=.25), dict(jaw=.25, eye_big=.7, cheek=.7, nose_wide=.65, lips=.75), 'escura', 'preto', 'preto', 'curly', dict(top='shirt', boots=False), 6),
    P('f', 29, 169, dict(fat=.35), dict(nose_out=.7, nose_hump=.8, chin=.6), 'clara', 'loiro', 'azul', 'wavy', dict(top='dress'), 7, pregnancy=.9),
    P('m', 70, 171, dict(fat=.25, stoop=.85, frame=.45), dict(long=.7, nose_long=.75, ear=.85), 'clara', 'castanho', 'mel', 'ring', dict(top='tunic'), 11, beard=.9, bald=.9),
    P('f', 38, 181, dict(fat=.55, frame=.8, muscle_arms=.6, muscle_legs=.7), dict(jaw=.75, chin=.7, long=.65, eye_apart=.7), 'media', 'castanho', 'mel', 'tail', dict(top='tunic'), 3),
    P('m', 40, 173, dict(fat=.62, frame=.5, fat_hips=.6, muscle_arms=.35), dict(cheek=.35, lips=.3, eye_tilt=.25, long=.4), 'media', 'preto', 'castanho', 'swept', dict(top='tunic', hat='straw'), 5, beard=.6),
    P('f', 62, 154, dict(fat=.70, fat_belly=.75, stoop=.55), dict(long=.3, nose_wide=.65, cheek=.6), 'morena', 'preto', 'castanho', 'bob', dict(top='dress', apron=True), 10),
]
G = dict(jaw=.35, cheek=.7, nose_out=.65, nose_long=.6, eye_tilt=.65, lips=.6, chin=.6, ear=.6)
def grow(age, **k): return P('f', age, 0, dict(fat=.45), G, 'media', 'castanho', 'verde', dict_cut(age), dict(top='tunic' if age < 5 else 'dress', boots=False), 5, **k)
def dict_cut(a): return 'tuft' if a < 2 else 'crop' if a < 4 else 'bob' if a < 11 else 'long' if a < 40 else 'braid' if a < 60 else 'bun'
FATHER = dict(jaw=.75, long=.7, nose_out=.8, nose_long=.75, nose_hump=.7, brow=.7, ear=.75, lips=.35, eye_apart=.4)
MOTHER = dict(jaw=.35, long=.35, nose_out=.35, nose_wide=.65, cheek=.8, lips=.8, eye_big=.75, eye_tilt=.7)
def child(t): return {k: round((1 - t) * FATHER.get(k, .5) + t * MOTHER.get(k, .5), 3) for k in {**FATHER, **MOTHER}}
FAMILY = [
    P('m', 38, 182, dict(muscle_arms=.6, frame=.6, fat=.45), FATHER, 'media', 'castanho', 'mel', 'swept', dict(top='tunic'), 4, beard=.6),
    P('f', 35, 164, dict(fat=.55, fat_hips=.6), MOTHER, 'escura', 'preto', 'castanho', 'curls', dict(top='dress'), 2),
    P('m', 14, 0, dict(fat=.35), child(.25), 'morena', 'castanho', 'mel', 'messy', dict(top='tunic'), 9),
    P('f', 8, 0, dict(fat=.45), child(.75), 'morena', 'preto', 'castanho', 'curls', dict(top='dress', boots=False), 6),
    P('m', 2, 0, dict(fat=.55), child(.5), 'morena', 'castanho', 'castanho', 'tuft', dict(top='tunic', boots=False), 3),
]
ONE = dict(jaw=.6, nose_long=.6, brow=.6, long=.55)
def one(body, **k): return P('m', 33, 177, body, ONE, 'clara', 'castanho', 'verde', 'short', k.pop('wear', dict(top='tunic')), 1, **dict(dict(beard=.3), **k))
BODIES = [one(dict(fat=0., muscle_arms=.0, muscle_trunk=.0, muscle_legs=.0, frame=.35)), one({}), one(dict(muscle_arms=1., muscle_trunk=1., muscle_legs=1., frame=.7)), one(dict(fat=1., fat_belly=1., muscle_arms=.3))]
HURT = [
    one({}, wear=dict(top='tunic', sleeve=.75), wounds=[dict(part='fore', side='L', state='bandage'), dict(part='head', side='L', state='bandage')]),
    one({}, wounds=[dict(part='face', side='L', state='scar', size=.8)]),
    one({}, wear=dict(top='tunic', sleeve=.75), missing=[dict(limb='arm', side='L', level=1.45)]),
    one({}, missing=[dict(limb='arm', side='R', level=.55)]),
    one({}, missing=[dict(limb='leg', side='L', level=.62, aid='crutch')]),
    one({}, missing=[dict(limb='leg', side='L', level=1.3, aid='peg')]),
]
KIT = dict(top='tunic', colors=dict(top='#6f7f6a', pants='#4f4a40'))
RACES = [
    P('m', 35, 175, dict(muscle_arms=.5), dict(jaw=.6), 'clara', 'castanho', 'castanho', 'short', KIT, beard=.4),
    P('m', 60, 132, dict(muscle_arms=.8, muscle_trunk=.7, frame=.7, fat=.6), dict(nose_wide=.8, brow=.7), 'rosada', 'ruivo', 'mel', 'swept', KIT, beard=.95, species=dict(head=1.22, leg=.84, girth=1.42, shoulders=1.12, arm=1.02, hand=1.35, foot=1.35)),
    P('m', 30, 201, dict(fat=.22, muscle_arms=.3, frame=.35), dict(jaw=.3, cheek=.8, long=.7), 'clara', 'loiro', 'verde', 'long', KIT, species=dict(head=.96, leg=1.06, girth=.86, arm=1.06, neck=1.02, ear_point=1.0, eye_tilt=.5)),
    P('m', 34, 252, dict(muscle_arms=1., muscle_trunk=.9, frame=.9, fat=.6), dict(jaw=1., brow=1., nose_wide=.9), 'clara', 'preto', 'mel', 'crop', KIT, species=dict(head=1.0, leg=.95, girth=1.16, shoulders=1.18, arm=1.12, hand=1.18, foot=1.12, jaw=.4, brow=.5)),
]
RACES[3]['skin'] = '#8d9a78'


def sheet(name, w, h, cells, **k): return dict(dict(name=name, w=w, h=h, cells=cells, cols=len(cells)), **k)
def full(L, **k): return [dict(dict(data=d), **k) for d in L]
SHEETS = [
    sheet('seis_corpo', 330, 640, full(SIX), frame=2.05),
    sheet('seis_rosto', 330, 400, full(SIX), view='face', zoom=1.75, cam=.45),
    sheet('doze', 300, 640, full(TWELVE), frame=2.12, cols=12),
    sheet('doze_sombra', 300, 640, full(TWELVE), frame=2.12, cols=12, shape=True, cam=0.),
    sheet('doze_rosto', 330, 400, full(TWELVE), view='face', zoom=1.8, cols=6),
    sheet('idades', 280, 640, full([grow(a) for a in (.6, 3, 7, 12, 17, 30, 52, 78)]), frame=1.95),
    sheet('idades_rosto', 280, 340, full([grow(a) for a in (.6, 3, 7, 12, 17, 30, 52, 78)]), view='face', zoom=1.75, cam=.35),
    sheet('familia', 1200, 640, [dict(gap=.62, people=full(FAMILY))], frame=2.0, cam=.12),
    sheet('familia_rosto', 330, 400, full(FAMILY), view='face', zoom=1.75, cam=.35),
    sheet('corpos', 380, 640, full(BODIES), frame=2.0),
    sheet('feridos', 380, 640, full(HURT), frame=2.0, cam=.35),
    sheet('racas', 420, 640, [dict(npc=True, data=d, action=2, trade='ferreiro', t=.9 + .1 * i, cam=.4) for i, d in enumerate(RACES)], frame=2.75),
    sheet('racas_rosto', 330, 400, full(RACES), view='face', zoom=1.8),
]
def npc(d, **k): return dict(dict(npc=True, data=d), **k)
SHEETS += [
    sheet('antes_corpo', 330, 640, [npc(d, new=False, trade=t) for d, t in zip(SIX, ['', '', '', 'padeira', 'ferreiro', ''])], frame=2.05),
    sheet('antes_rosto', 330, 400, [npc(d, new=False, trade=t) for d, t in zip(SIX, ['', '', '', 'padeira', 'ferreiro', ''])], view='face', zoom=3.3, cam=.45),
    sheet('velha_corpo', 330, 640, [dict(old_a=i, data=d) for i, d in enumerate(SIX)], frame=2.05),
    sheet('velha_rosto', 330, 400, [dict(old_a=i, data=d) for i, d in enumerate(SIX)], view='face', zoom=1.75, cam=.45),
    sheet('poses', 420, 600, [
        npc(SIX[1], speed=.95, t=1.45, cam=1.0), npc(SIX[2], speed=2.6, running=True, t=2.7, cam=1.0), npc(TWELVE[8], use='sit', cam=.7),
        npc(SIX[2], held=dict(quantity=3, resource_id=1, name='trigo'), carried=[dict(name='trigo', quantity=6, resource_id=1)], speed=.8, t=2.9, cam=.7),
        npc(SIX[4], action=2, trade='ferreiro', t=1.05, cam=.8), npc(TWELVE[5], action=2, trade='lavrador', t=1.2, cam=.8)], frame=2.05),
    sheet('pele', 700, 700, [dict(data=SIX[0]), dict(data=TWELVE[1])], view='face', zoom=1.7, cam=-1.0, glow=False),
    sheet('pele_luz', 700, 700, [dict(data=SIX[0]), dict(data=TWELVE[1])], view='face', zoom=1.7, cam=-1.0, glow=True),
    sheet('andar', 640, 400, [dict(people=[npc(d, speed=.8, t=2. + k / 15, yaw=1.1) for d in (SIX[1], TWELVE[2], TWELVE[4])], gap=1.25) for k in range(32)], frame=2.6, cols=6, cam=.0),
    sheet('chapeus', 330, 400, [dict(data=dict(d, cut=c, wear=dict(d['wear'], hat=h)), cam=k) for d, c, h, k in ((SIX[1], 'wavy', 'straw', .5), (SIX[1], 'curls', 'straw', 2.6), (TWELVE[3], 'afro', 'straw', .5), (SIX[2], 'messy', 'felt', 1.4), (SIX[1], 'long', 'felt', 2.6), (TWELVE[4], 'short', 'straw', 3.1))], view='face', zoom=2.0),
    sheet('longe', 300, 640, [dict(data=d, level=l) for d in (TWELVE[0], TWELVE[3], TWELVE[7], TWELVE[8]) for l in (0, 1)], frame=2.12),
    sheet('caras', 330, 400, [npc(d, feel=f) for d, f in ((SIX[1], 'joy'), (SIX[1], 'anger'), (SIX[1], 'grief'), (SIX[2], 'joy'), (SIX[4], 'anger'), (SIX[5], 'grief'))], view='face', zoom=1.7, cam=.3),
]
if __name__ == '__main__':
    want = sys.argv[2].split(',') if len(sys.argv) > 2 else None
    json.dump(dict(sheets=[s for s in SHEETS if not want or s['name'] in want]), open(sys.argv[1], 'w'))
