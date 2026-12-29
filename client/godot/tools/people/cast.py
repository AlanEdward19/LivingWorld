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
    P('m', 27, 188, dict(fat=.12, muscle_arms=.2, muscle_trunk=.2, frame=.35), dict(long=1., wide=.05, jaw=.2, chin_long=.9, chin_wide=.3, nose_long=.95, nose_out=.95, nose_wide=.15, nose_hump=.75, nose_up=.2, eye_deep=.8, eye_apart=.3, eye_big=.35, lid=.7, ear=1., lips=.25, mouth=.45, brow=.6, brow_tilt=.2, brow_high=.6, crooked=.8, rest_smile=.55, rest_lid=.65), 'clara', 'claro', 'azul', 'messy', dict(top='tunic'), 0),
    P('f', 31, 158, dict(fat=.80, fat_hips=.85), dict(long=.05, wide=.9, jaw=.4, chin_long=.15, chin_wide=.25, cheek=.7, nose_long=.1, nose_out=.35, nose_wide=.5, nose_up=1., nose_tip=.7, eye_big=.95, eye_open=.8, eye_apart=.65, lips=.6, mouth=.35, brow=.2, brow_high=.85, forehead=.8, rest_smile=.95, rest_brow=.75, crooked=.4), 'rosada', 'ruivo', 'verde', 'bun', dict(top='dress'), 1, freckles=.6),
    P('m', 35, 178, dict(muscle_arms=1., muscle_trunk=1., muscle_legs=.8, frame=.85, fat=.42), dict(long=.35, wide=.8, jaw=1., chin=.9, chin_wide=1., chin_long=.6, brow=1., brow_high=.1, brow_tilt=.35, nose_wide=.95, nose_out=.45, nose_low=.7, nose_tip=.7, eye_big=.15, eye_deep=.85, eye_open=.3, lips=.8, mouth=.95, ear=.3, crooked=.25, rest_smile=.3, rest_frown=.8, rest_lid=.6), 'escura', 'preto', 'preto', 'crop', dict(top='tee', boots=True), 2, beard=.35),
    P('f', 23, 174, dict(fat=.25, muscle_arms=.4), dict(long=.75, wide=.3, cheek=1., jaw=.05, chin_wide=0., chin_long=.55, nose_long=.35, nose_wide=.7, nose_low=.75, nose_out=.4, eye_tilt=1., eye_big=.8, eye_apart=.8, lips=1., mouth=.6, brow=.25, brow_high=.8, brow_tilt=.95, forehead=.85, ear=.2, rest_smile=.65, rest_lid=.7), 'negra', 'preto', 'preto', 'afro', dict(top='dress'), 6),
    P('m', 48, 169, dict(fat=.95, fat_belly=1., frame=.6, muscle_arms=.4), dict(long=.3, wide=1., jaw=.75, chin_wide=.8, chin=.3, nose_wide=.9, nose_tip=1., nose_out=.8, nose_long=.6, nose_up=.6, eye_big=.05, eye_apart=.1, eye_open=.35, lips=.35, mouth=.55, brow=.7, brow_high=.55, ear=.8, skull=.7, crooked=.65, rest_smile=.8, rest_brow=.6), 'rosada', 'castanho', 'castanho', 'ring', dict(top='shirt'), 8, beard=.7, bald=1.),
    P('f', 45, 163, dict(fat=.45, muscle_arms=.75, muscle_trunk=.6, frame=.75), dict(long=.2, wide=.75, jaw=.95, chin_wide=.75, chin=.65, cheek=.9, nose_low=1., nose_wide=.75, nose_out=.25, nose_long=.45, eye_apart=1., eye_tilt=.8, lid=1., eye_open=.25, eye_big=.4, lips=.65, mouth=.8, brow=.45, brow_tilt=.7, forehead=.3, crooked=.35, rest_smile=.35, rest_frown=.65), 'morena', 'preto', 'castanho', 'braid', dict(top='smock', sleeve=1.0), 9),
    P('m', 22, 164, dict(fat=.30, muscle_arms=.45, frame=.25), dict(long=.25, wide=.35, jaw=.15, chin=.2, chin_wide=.3, chin_long=.2, cheek=.6, nose_wide=1., nose_low=.9, nose_long=.15, nose_out=.35, nose_tip=.6, nose_up=.7, eye_big=1., eye_open=.9, lips=.95, mouth=.7, ear=.95, brow=.35, brow_high=1., rest_smile=.85, rest_brow=.85, crooked=.6), 'escura', 'preto', 'preto', 'curly', dict(top='shirt', boots=False), 6),
    P('f', 29, 169, dict(fat=.35), dict(long=.6, wide=.3, middle=.75, jaw=.45, chin=.85, chin_long=.7, nose_hump=1., nose_out=.85, nose_wide=.2, nose_long=.7, nose_low=.2, eye_tilt=.05, eye_big=.65, lid=.75, lips=.3, mouth=.5, brow=.3, brow_tilt=.15, forehead=.6, rest_smile=.6, rest_frown=.2, crooked=.7), 'clara', 'loiro', 'azul', 'wavy', dict(top='dress'), 7, pregnancy=.9),
    P('m', 70, 171, dict(fat=.25, stoop=.85, frame=.45), dict(long=.85, wide=.2, jaw=.35, chin=.8, chin_long=.75, chin_wide=.4, cheek=.85, nose_long=1., nose_out=.75, nose_tip=.85, nose_up=.05, nose_wide=.5, eye_deep=1., eye_big=.3, lid=.9, eye_tilt=.2, ear=1., lips=.1, mouth=.65, brow=.85, brow_high=.3, forehead=.7, crooked=.3, rest_smile=.5, rest_frown=.3), 'clara', 'castanho', 'mel', 'ring', dict(top='tunic'), 11, beard=.9, bald=.9),
    P('f', 38, 181, dict(fat=.55, frame=.8, muscle_arms=.6, muscle_legs=.7), dict(long=.7, wide=.5, middle=.2, jaw=.8, chin=.7, chin_wide=.9, chin_long=.4, cheek=.45, nose_out=.55, nose_long=.3, nose_wide=.35, nose_low=.1, eye_apart=.75, eye_big=.7, eye_tilt=.55, eye_open=.7, lips=.75, mouth=1., brow=.8, brow_high=.4, brow_tilt=.55, forehead=.15, rest_smile=.7, crooked=.55), 'media', 'castanho', 'mel', 'tail', dict(top='tunic'), 3),
    P('m', 40, 173, dict(fat=.62, frame=.5, fat_hips=.6, muscle_arms=.35), dict(long=.45, wide=.6, jaw=.55, chin=.15, chin_wide=.55, chin_long=.1, middle=.9, cheek=.2, nose_long=.85, nose_out=.7, nose_wide=.6, nose_hump=.85, nose_up=.35, eye_tilt=.3, eye_open=.1, eye_big=.45, eye_apart=.25, lips=.15, mouth=.3, brow=.95, brow_high=.25, brow_tilt=.1, crooked=.95, rest_smile=.25, rest_brow=.3), 'media', 'preto', 'castanho', 'swept', dict(top='tunic', hat='straw'), 5, beard=.6),
    P('f', 62, 154, dict(fat=.70, fat_belly=.75, stoop=.55), dict(long=.1, wide=.85, cheek=.95, jaw=.5, chin=.45, chin_wide=.2, nose_wide=.85, nose_low=.8, nose_out=.3, nose_long=.35, nose_tip=.6, eye_tilt=.75, eye_big=.5, lid=.8, eye_apart=.6, lips=.5, mouth=.65, brow=.3, brow_high=.7, ear=.7, forehead=.6, rest_smile=.9, crooked=.2), 'morena', 'preto', 'castanho', 'bob', dict(top='dress', apron=True), 10),
]
G = dict(jaw=.35, wide=.4, cheek=.8, nose_out=.65, nose_long=.6, nose_hump=.65, eye_tilt=.75, eye_big=.6, lips=.7, chin=.6, chin_wide=.3, ear=.6, brow_tilt=.65, rest_smile=.65)
AGES = (.6, 3, 7, 12, 17, 30, 52, 78)
def grow(age, **k):
    tone = {.6: 3, 3: 5, 7: 1, 12: 6, 17: 2, 30: 7, 52: 9, 78: 8}[age]
    w = dict(top='tunic' if age < 5 else 'dress', boots=False)
    if age < 1: w.update(belt=False, colors=dict(shoe='#b7a184', pants='#a08c70'))
    return P('f', age, 0, dict(fat=.55 if age < 5 else .45), G, 'media', 'castanho', 'verde', dict_cut(age), w, tone, **k)
def dict_cut(a): return 'tuft' if a < 2 else 'fringe' if a < 5 else 'bob' if a < 9 else 'tail' if a < 15 else 'wavy' if a < 25 else 'bob' if a < 40 else 'braid' if a < 60 else 'bun'
FATHER = dict(long=.9, wide=.3, jaw=.8, chin=.8, chin_wide=.8, chin_long=.7, nose_out=.95, nose_long=.85, nose_hump=.95, nose_wide=.3, nose_low=.2, brow=.85, brow_tilt=.2, ear=.9, lips=.2, mouth=.65, eye_apart=.3, eye_big=.3, eye_deep=.8, eye_tilt=.25, crooked=.7, rest_smile=.55)
MOTHER = dict(long=.25, wide=.8, jaw=.3, chin=.4, chin_wide=.15, chin_long=.3, nose_out=.35, nose_long=.3, nose_hump=.4, nose_wide=.85, nose_low=.8, cheek=.95, lips=.95, mouth=.7, eye_apart=.75, eye_big=.95, eye_tilt=.9, brow=.3, brow_high=.8, brow_tilt=.85, crooked=.4, rest_smile=.8)
def child(of_mother):
    """o filho puxa cada traço mais de um dos dois: `of_mother` diz quais vêm da mãe"""
    return {k: round(FATHER.get(k, .5) + (MOTHER.get(k, .5) - FATHER.get(k, .5)) * (.88 if any(k.startswith(o) for o in of_mother) else .12), 3) for k in {**FATHER, **MOTHER}}
FAMILY = [
    P('m', 38, 182, dict(muscle_arms=.6, frame=.6, fat=.45), FATHER, 'media', 'castanho', 'mel', 'swept', dict(top='tunic'), 4, beard=.6),
    P('f', 35, 164, dict(fat=.55, fat_hips=.6), MOTHER, 'escura', 'preto', 'castanho', 'curls', dict(top='dress'), 2),
    P('m', 14, 0, dict(fat=.35), child(('eye', 'brow')), 'morena', 'castanho', 'mel', 'messy', dict(top='tunic'), 9),
    P('f', 8, 0, dict(fat=.45), child(('eye', 'lips', 'mouth', 'cheek', 'wide', 'long', 'chin')), 'morena', 'preto', 'castanho', 'curls', dict(top='dress', boots=False), 6),
    P('m', 2, 0, dict(fat=.55), child(('nose', 'cheek', 'lips', 'wide')), 'morena', 'castanho', 'castanho', 'tuft', dict(top='tunic', boots=False), 3),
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
    P('m', 60, 132, dict(muscle_arms=.8, muscle_trunk=.7, frame=.7, fat=.6), dict(nose_wide=.8, brow=.7), 'rosada', 'ruivo', 'mel', 'swept', KIT, beard=.95, grey=.3, species=dict(head=1.22, leg=.84, girth=1.42, shoulders=1.12, arm=1.02, hand=1.35, foot=1.35)),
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
    sheet('idades', 280, 640, [dict(data=grow(a), pose='baby_sit' if a < 1 else 'stand') for a in AGES], frame=1.95),
    sheet('idades_rosto', 280, 340, [dict(data=grow(a), pose='baby_sit' if a < 1 else 'stand') for a in AGES], view='face', zoom=1.75, cam=.35),
    sheet('bebe', 420, 340, [dict(data=grow(.6), pose=p, cam=k) for p, k in (('baby_sit', .5), ('baby_lie', 1.1), ('crawl', 1.2))], frame=.85),
    sheet('familia', 1200, 640, [dict(gap=.62, people=full(FAMILY))], frame=2.0, cam=.12),
    sheet('familia_rosto', 330, 400, full(FAMILY), view='face', zoom=1.75, cam=.35),
    sheet('corpos', 380, 640, full(BODIES), frame=2.0),
    sheet('feridos', 380, 640, full(HURT), frame=2.0, cam=.35),
    sheet('racas', 420, 640, [dict(npc=True, data=d, action=2, trade='ferreiro', t=.9 + .1 * i, cam=.4) for i, d in enumerate(RACES)], frame=2.75),
    sheet('racas_rosto', 330, 400, full(RACES), view='face', zoom=1.8),
]
def bare(d): return dict(d, cut='none', beard=0, bald=1., wear={k: v for k, v in d['wear'].items() if k != 'hat'})
SHEETS += [sheet('doze_careca', 330, 400, full([bare(d) for d in TWELVE]), view='face', zoom=1.45, cols=6, cam=.42),
           sheet('doze_frente', 330, 400, full([bare(d) for d in TWELVE]), view='face', zoom=1.45, cols=6, cam=0.)]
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
    sheet('niveis', 300, 640, [dict(data=d, level=l) for d in (TWELVE[0], TWELVE[7], TWELVE[8]) for l in (0, 1, 2, 3)], frame=2.12),
    sheet('caras', 330, 400, [npc(d, feel=f) for d, f in ((SIX[1], 'joy'), (SIX[1], 'anger'), (SIX[1], 'grief'), (SIX[2], 'joy'), (SIX[4], 'anger'), (SIX[5], 'grief'))], view='face', zoom=1.7, cam=.3),
]
CUTS = [('short', 0), ('messy', 0), ('crop', 2), ('swept', 10), ('curly', 6), ('ring', 8), ('tuft', 4), ('afro', 3), ('fringe', 9), ('bob', 11), ('long', 7), ('wavy', 7), ('curls', 5), ('bun', 1), ('tail', 9), ('braid', 5)]
def styled(cut, i): return dict(TWELVE[i], cut=cut, bald=.95 if cut == 'ring' else 0, wear={k: v for k, v in TWELVE[i]['wear'].items() if k != 'hat'})
SHEETS += [sheet('cabelos', 330, 400, full([styled(*c) for c in CUTS]), view='face', zoom=1.9, cols=8, cam=.55), sheet('cabelos_tras', 330, 400, full([styled(*c) for c in CUTS]), view='face', zoom=1.9, cols=8, cam=2.6)]
SHEETS += [sheet('gola', 330, 400, [dict(data=TWELVE[i], cam=k) for i, k in ((8, .9), (8, 1.6), (8, 2.6), (11, 1.6), (2, 1.2), (2, 2.6))], view='face', zoom=2.4)]
SHEETS += [sheet('perto', 640, 700, [dict(data=grow(.6), pose='baby_sit', cam=.3), dict(data=grow(3), cam=.3), dict(data=HURT[1], cam=.7)], view='face', zoom=1.5)]
LOADS = {
    'balde': dict(id=9201, materials=[dict(id=1, color='#6d4d33'), dict(id=2, color='#4d4f52')], parts=[dict(shape='cylinder', size=[.14, .26], offset=[0, .13, 0], axis='y', material=1),
        dict(shape='cylinder', size=[.145, .02], offset=[0, .22, 0], axis='y', material=2), dict(shape='box', size=[.012, .13, .012], offset=[.11, .30, 0], axis='', material=2), dict(shape='box', size=[.012, .13, .012], offset=[-.11, .30, 0], axis='', material=2),
        dict(shape='cylinder', size=[.012, .23], offset=[0, .365, 0], axis='x', material=2)]),
    'caixa': dict(id=9202, materials=[dict(id=1, color='#7d6347')], parts=[dict(shape='box', size=[.28, .24, .38], offset=[0, .12, 0], axis='', material=1)]),
    'tocha': dict(id=9203, materials=[dict(id=1, color='#6b4a2b'), dict(id=2, color='#2b211a')], parts=[dict(shape='cylinder', size=[.017, .42], offset=[0, .21, 0], axis='y', material=1), dict(shape='cylinder', size=[.03, .10], offset=[0, .46, 0], axis='y', material=2)]),
}
for load in LOADS.values(): load['usePoints'] = [dict(name='hold', offset=[-.6, 0, 0], facing=90., pose='walk')]
def grabs(d, tool='', load='', **k):
    return npc(d, action=2 if tool else 0, **dict(dict(tool=tool) if tool else dict(held=dict(item_id=4, design_id=LOADS[load]['id'], pose='hold'), design=LOADS[load]), **k))
HANDS = [grabs(SIX[2], 'hoe', t=1.9), grabs(TWELVE[5], 'axe', t=1.5), grabs(TWELVE[2], 'pick', t=1.9), grabs(TWELVE[4], 'hammer', t=1.6), grabs(SIX[3], 'peel', t=1.7), grabs(TWELVE[6], 'rod', t=1.6),
    grabs(TWELVE[9], 'spear', t=1.5), grabs(TWELVE[8], 'staff', t=1.5), grabs(TWELVE[1], 'scale', t=1.5), grabs(TWELVE[11], 'needle', t=1.5), grabs(TWELVE[10], load='balde', t=1.5), grabs(TWELVE[3], load='caixa', t=1.5)]
SHEETS += [sheet('maos_corpo', 420, 600, [dict(h, cam=.75) for h in HANDS], frame=2.35, cols=6), sheet('maos_perto', 420, 420, [dict(h, cam=.75, view='hand') for h in HANDS], zoom=.62, cols=6),
    sheet('maos_media', 420, 420, [dict(h, cam=.75, view='hand', level=1) for h in HANDS], zoom=.62, cols=6),
    sheet('maos_hoje', 420, 600, [dict(h, cam=.75, new=False) for h in HANDS], frame=2.35, cols=6)]
STREET = [npc(dict(sex='Female' if i % 2 else 'Male', age=20 + i * 7 % 50, height_cm=0), street=True, id=2100 + i * 37) for i in range(18)]
SHEETS += [sheet('rua_rosto', 330, 400, STREET, view='face', zoom=1.75, cam=.45, cols=9), sheet('rua', 330, 640, STREET, frame=2.05, cols=9)]
SHEETS += [sheet('golpe', 330, 500, [dict(grabs(d, k, t=1.2 + i * .45, yaw=y), new=False) for d in (TWELVE[5], SIX[2]) for k in ('hoe', 'axe') for i, y in enumerate((0, 1.6, 3.1, -1.6, 2.4, -2.4))], frame=2.2, cols=12)]
NAPE = [dict(data=dict(TWELVE[i], cut=c, wear=dict(TWELVE[i]['wear'], hat=h)), cam=k) for i, c, h, k in ((0, 'short', 'straw', 2.2), (0, 'short', 'straw', 3.1), (2, 'crop', 'straw', 2.4), (10, 'messy', 'straw', 2.4), (4, 'swept', 'straw', 2.4),
    (6, 'curly', 'straw', 2.4), (4, 'tuft', 'straw', 2.4), (9, 'bob', 'straw', 2.4), (1, 'bun', 'straw', 2.4), (0, 'short', 'felt', 2.4), (10, 'messy', 'felt', 3.1), (2, 'crop', 'felt', 1.6))]
SHEETS += [sheet('nuca', 330, 400, NAPE, view='face', zoom=1.9, cols=6), sheet('ruivos', 330, 400, [dict(data=dict(TWELVE[i], hair=h, grey=g, beard=.45 if i in (0, 10) else 0)) for i, h, g in
    ((0, '#c8502a', 0), (7, '#e0582c', 0), (10, '#a83a20', .2), (9, '#c8502a', .4), (10, '#d8552c', .6), (11, '#c8502a', .8))], view='face', zoom=1.8, cam=.45)]
SHEETS += [sheet('escura', 330, 400, [dict(data=dict(d, skin=c, wear=dict(d['wear'], hat='straw')), cam=k) for c in ('#4e2f1f', '#7a4b30') for d, k in ((TWELVE[3], -1.1), (TWELVE[6], -1.1), (TWELVE[2], .45))], view='face', zoom=1.8, cols=6)]
ARMPIT = [npc(dict(d, wear=dict(d['wear'], top=w, apron=False)), gesture=g, t=t, cam=k) for d, w in ((SIX[5], 'dress'), (TWELVE[11], 'dress'), (TWELVE[8], 'tunic')) for g, t in (('hug', 1.6), ('give', 1.2)) for k in (2.2, -1.7)]
SHEETS += [sheet('axila', 480, 480, ARMPIT, frame=1.5, cols=6)]
if __name__ == '__main__':
    want = sys.argv[2].split(',') if len(sys.argv) > 2 else None
    json.dump(dict(sheets=[s for s in SHEETS if not want or s['name'] in want]), open(sys.argv[1], 'w'))
