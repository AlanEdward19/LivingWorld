extends RefCounted
## #904: as contas do que cai e do que risca o céu, vistas do chão. Puro: o lugar, a hora, o rumo e a taxa são os do motor
## (`GET /cosmos/events`); aqui só se decide como isso ocupa a tela e os segundos. Nada sorteia: o que varia sai do `id` do acontecimento.
## Unidades da cena: x leste, y para cima, z sul (a linha de cima do mapa é o norte), uma célula por unidade.

const CosmosMath := preload("res://Scenes/cosmos/cosmos_math.gd")
const Model := preload("res://Scenes/cosmos/cosmos_model.gd")
const HOUR_MS := 3.6e6
const LEAD_S := 7.0 ## segundos de tela da descida, com o mundo devagar
const LEAD_MIN_S := 1.7
const SLOW := 60.0 ## até 1 minuto do mundo por segundo a descida dura o tempo todo; mais rápido, encolhe
const START_M := 62000.0 ## de onde o ar a acende
const LAST_MPS := 95.0 ## perto do chão, na tela
const SOUND_MPS := 343.0
const SOUND_MAX_S := 45.0
const HEARD_M := 60000.0 ## além disso nem se ouve
const STREAK_MIN_S := 0.28
const STREAK_MAX_S := 0.95


## Para onde se olha para ver quem vem do azimute (graus a partir do norte, no sentido do relógio) e da altura ditos.
static func entry_dir(azimuth_deg: float, altitude_deg: float) -> Vector3:
	var a := deg_to_rad(azimuth_deg)
	var h := deg_to_rad(altitude_deg)
	return Vector3(sin(a) * cos(h), sin(h), -cos(a) * cos(h))


## Segundos de tela da descida para um mundo que anda `scale` segundos por segundo.
static func lead_s(scale: float) -> float:
	return clampf(LEAD_S * pow(SLOW / maxf(scale, SLOW), 0.35), LEAD_MIN_S, LEAD_S)


## A que distância do chão (m) está a `left` segundos de tela do toque: vem de fora do ar, freia nele e chega.
static func gone_m(left: float, lead := LEAD_S) -> float:
	var t := maxf(left, 0.0)
	return LAST_MPS * t + START_M * pow(t / lead, 3.0)


## Brilho 0..1 da bola de fogo: acende no alto, e o auge é o fim.
static func blaze(left: float, lead := LEAD_S) -> float:
	var k := clampf(1.0 - left / lead, 0.0, 1.0)
	return smoothstep(0.0, 0.10, k) * lerpf(0.30, 1.0, k * k)


## Quantos segundos depois do clarão o estrondo chega a quem está a `m` metros; negativo = longe demais para se ouvir.
static func sound_after(m: float) -> float:
	return minf(m / SOUND_MPS, SOUND_MAX_S) if m <= HEARD_M else -1.0


## O volume (dB) a `m` metros do que soltou `energy_mt` (0 = um casco ou uma pedra).
static func loud_db(m: float, energy_mt := 0.0) -> float:
	var near := 120.0 * maxf(pow(maxf(energy_mt, 0.0) / 1e-6, 1.0 / 3.0), 1.0)
	return -13.0 * maxf(log(maxf(m, near) / near) / log(10.0), 0.0)


## Quanto do clarão (0..1) chega a `m` metros.
static func flash_at(m: float, energy_mt := 0.0) -> float:
	var reach := 6000.0 * maxf(pow(maxf(energy_mt, 0.0) / 1e-6, 1.0 / 3.0), 1.0)
	return 1.0 / (1.0 + pow(m / reach, 2.0))


## A direção `ecliptic` (referencial do cosmos do cliente) vista do chão do mapa. `body`: o planeta lido; `at`: onde ele está (da estrela);
## `site`: (lat, lon) do mapa em radianos; `hour`: a hora do mapa.
static func from_ground(ecliptic: Vector3, body: Dictionary, at: PackedFloat64Array, site: Vector2, t_ms: float, hour: float) -> Vector3:
	var axis := CosmosMath.axis_basis(body, t_ms)
	var turned := axis * Basis(Vector3.UP, Model.spin_at(axis, at, site, hour))
	return (CosmosMath.ground_basis(site.x, site.y).inverse() * (turned.inverse() * ecliptic)).normalized()


## 0..1 do que o acontecimento já vale, nas pontas dele (o mesmo degrau do planeta visto do espaço, `cosmos_bodies.under`).
static func edge(e: Dictionary, now_ms: float) -> float:
	if now_ms < e.start_ms or now_ms > e.end_ms:
		return 0.0
	return clampf(minf(now_ms - e.start_ms, e.end_ms - now_ms) / maxf((e.end_ms - e.start_ms) * 0.08, 1.0), 0.15, 1.0)


static func luck(id: String, n: int, salt: int) -> float:
	return CosmosMath.seed01("%s|%d" % [id, n], salt)


## Os riscos que começam em [from_ms, to_ms): a taxa é a do motor (meteoros por hora com o radiante a pino), cortada pela altura dele; o
## enésimo tem sempre a mesma hora, o mesmo lugar no céu e o mesmo brilho. `up`: seno da altura do radiante. Devolve [{n, dir, end, bright, seconds}].
static func streaks(e: Dictionary, radiant: Vector3, from_ms: float, to_ms: float, most := 10) -> Array:
	var out: Array = []
	if e.magnitude <= 0.0 or radiant.y <= 0.0 or to_ms <= from_ms:
		return out
	var each: float = HOUR_MS / e.magnitude
	var share := radiant.y * edge(e, from_ms)
	var first := int(floor((from_ms - e.start_ms) / each)) - 1
	var last := int(floor((to_ms - e.start_ms) / each))
	for n in range(maxi(first, last - most * 4), last + 1): # num salto do relógio só valem os últimos
		var at: float = e.start_ms + (n + luck(e.id, n, 1)) * each
		if at < from_ms or at >= to_ms or luck(e.id, n, 2) > share:
			continue
		var streak := streak(e.id, n, radiant)
		if not streak.is_empty():
			out.append(streak)
	return out.slice(-most)


## O enésimo risco: foge do radiante; perto dele é curto, longe é comprido.
static func streak(id: String, n: int, radiant: Vector3) -> Dictionary:
	var side := radiant.cross(Vector3.UP if absf(radiant.y) < 0.98 else Vector3.RIGHT).normalized()
	var over := side.cross(radiant)
	var turn := TAU * luck(id, n, 3)
	var away := side * cos(turn) + over * sin(turn)
	var from := acos(lerpf(cos(deg_to_rad(6.0)), cos(deg_to_rad(95.0)), luck(id, n, 4)))
	var long := lerpf(0.14, 0.48, luck(id, n, 5)) * maxf(sin(from), 0.25)
	var dir := radiant * cos(from) + away * sin(from)
	if dir.y < 0.05:
		return {} # abaixo do horizonte
	var bright := pow(luck(id, n, 6), 3.0) # muitos fracos, poucos fortes
	return {"n": n, "dir": dir, "end": radiant * cos(from + long) + away * sin(from + long), "bright": lerpf(0.25, 1.0, bright), "seconds": lerpf(STREAK_MIN_S, STREAK_MAX_S, luck(id, n, 7) * 0.5 + bright * 0.5)}
