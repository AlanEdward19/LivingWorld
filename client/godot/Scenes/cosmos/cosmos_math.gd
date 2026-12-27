extends RefCounted
## #689: as contas do cosmos em precisão dupla. `Vector3` guarda 32 bits: a 1 UA do Sol o erro seria de quilômetros e a câmera tremeria.
## Aqui um ponto é um `PackedFloat64Array` [x, y, z] em metros; só o que já foi trazido para perto da câmera (origem flutuante) vira
## `Vector3`. Eixos: Y é o polo da eclíptica; longitude cresce no sentido anti-horário visto de +Y (como `Basis` gira em volta de Y).

const AU := 1.495978707e11
const LIGHT_YEAR := 9.4607304725808e15
const SUN_RADIUS := 6.957e8
const EARTH_RADIUS := 6.371e6


static func vec(x: float, y: float, z: float) -> PackedFloat64Array:
	return PackedFloat64Array([x, y, z])


static func from3(v: Vector3, k := 1.0) -> PackedFloat64Array:
	return PackedFloat64Array([v.x * k, v.y * k, v.z * k])


static func to3(a: PackedFloat64Array, k := 1.0) -> Vector3:
	return Vector3(a[0] * k, a[1] * k, a[2] * k)


static func add(a: PackedFloat64Array, b: PackedFloat64Array, k := 1.0) -> PackedFloat64Array:
	return PackedFloat64Array([a[0] + b[0] * k, a[1] + b[1] * k, a[2] + b[2] * k])


static func mul(a: PackedFloat64Array, k: float) -> PackedFloat64Array:
	return PackedFloat64Array([a[0] * k, a[1] * k, a[2] * k])


static func length(a: PackedFloat64Array) -> float:
	return sqrt(a[0] * a[0] + a[1] * a[1] + a[2] * a[2])


## Anomalia excêntrica pela equação de Kepler (Newton): M e E em radianos.
static func eccentric_anomaly(mean: float, e: float) -> float:
	var m := wrapf(mean, -PI, PI)
	var x := m if e < 0.8 else (PI if m >= 0.0 else -PI)
	for _i in 12:
		var step := (x - e * sin(x) - m) / (1.0 - e * cos(x))
		x -= step
		if absf(step) < 1e-13:
			break
	return x


## Volta (rad) já feita de um período `p_ms`; 0 = parado, negativo = ao contrário.
static func turn(t_ms: float, p_ms: float) -> float:
	return TAU * fmod(t_ms, p_ms) / p_ms if p_ms != 0.0 else 0.0


## Os elementos da órbita no instante `t_ms` com a precessão do nodo e do periastro (`docs/domain/cosmos-api.md`): {a, e, i, node, peri, mean}.
static func elements(o: Dictionary, t_ms: float) -> Dictionary:
	var node := float(o.node) + turn(t_ms, o.node_ms)
	var apsis := float(o.node) + float(o.peri) + turn(t_ms, o.apsis_ms)
	var longitude := float(o.node) + float(o.peri) + float(o.m0) + turn(t_ms, o.period_ms)
	return {"a": o.a, "e": o.e, "i": o.i, "node": node, "peri": apsis - node, "mean": longitude - apsis}


## Posição (m, do pai) na órbita `o` no instante `t_ms`: função pura do tempo, a mesma conta do motor (`KeplerOrbit`).
static func orbit_position(o: Dictionary, t_ms: float) -> PackedFloat64Array:
	var now := elements(o, t_ms)
	return point_at(now, eccentric_anomaly(now.mean, now.e))


## O eixo do corpo na eclíptica: Y = polo norte, X = o nodo do equador (de onde a rotação é medida).
static func axis_basis(b: Dictionary, t_ms: float) -> Basis:
	var az := float(b.azimuth) + turn(t_ms, b.azimuth_ms)
	var tilt := float(b.tilt)
	var north := Vector3(sin(tilt) * cos(az), cos(tilt), -sin(tilt) * sin(az))
	var node := Vector3(cos(az - PI / 2.0), 0.0, -sin(az - PI / 2.0))
	return Basis(node, north, node.cross(north))


## Ponto da órbita na anomalia excêntrica `x` (também desenha a linha da órbita).
static func point_at(o: Dictionary, x: float) -> PackedFloat64Array:
	var a: float = o.a
	var e: float = o.e
	var px := a * (cos(x) - e)
	var py := a * sqrt(maxf(1.0 - e * e, 0.0)) * sin(x)
	var cw := cos(float(o.peri))
	var sw := sin(float(o.peri))
	var co := cos(float(o.node))
	var so := sin(float(o.node))
	var ci := cos(float(o.i))
	var si := sin(float(o.i))
	var qx := px * cw - py * sw
	var qy := px * sw + py * cw
	# eclíptica com z para cima -> (x, z, -y)
	return PackedFloat64Array([qx * co - qy * so * ci, qy * si, -(qx * so + qy * co * ci)])


## Direção (unitária) do ponto de latitude e longitude no referencial do corpo (Y = polo norte).
static func surface_dir(lat: float, lon: float) -> PackedFloat64Array:
	return PackedFloat64Array([cos(lat) * cos(lon), sin(lat), -cos(lat) * sin(lon)])


## Latitude e longitude (rad) da direção `d` no referencial do corpo.
static func lat_lon(d: Vector3) -> Vector2:
	var n := d.normalized()
	return Vector2(asin(clampf(n.y, -1.0, 1.0)), atan2(-n.z, n.x))


## Referencial do chão no ponto: X leste, Y para cima, Z sul (o mesmo do mapa: x cresce para leste, z para sul).
static func ground_basis(lat: float, lon: float) -> Basis:
	var up := to3(surface_dir(lat, lon))
	var east := Vector3(-sin(lon), 0.0, -cos(lon))
	return Basis(east, up, east.cross(up))


## Cor (linear, pico em 1) de um corpo negro a `kelvin`: ajuste de Tanner Helland, convertido para linear.
static func star_color(kelvin: float) -> Color:
	var t := clampf(kelvin, 1000.0, 40000.0) / 100.0
	var r := 1.0 if t <= 66.0 else clampf(1.292936 * pow(t - 60.0, -0.1332047592), 0.0, 1.0)
	var g := clampf(0.39008157 * log(t) - 0.63184144, 0.0, 1.0) if t <= 66.0 else clampf(1.12989086 * pow(t - 60.0, -0.0755148492), 0.0, 1.0)
	var b := 1.0 if t >= 66.0 else (0.0 if t <= 19.0 else clampf(0.54320679 * log(t - 10.0) - 1.19625409, 0.0, 1.0))
	return Color(r, g, b).srgb_to_linear()


## A mesma cor como a tela a mostra: um pouco mais quente que a real, porque o branco quase puro de uma estrela como o sol não diz nada ao olho.
static func star_tint(kelvin: float) -> Color:
	var c := star_color(kelvin * 0.86)
	var warm := clampf((7500.0 - kelvin) / 2500.0, 0.0, 1.0)
	return Color(c.r, c.g, c.b * lerpf(1.0, 0.80, warm))


## Número 0..1 determinístico de um texto (id do servidor) e um sal: nada do desenho é sorteado sem semente.
static func seed01(id: Variant, salt := 0) -> float:
	# o hash de texto dá números vizinhos a nomes vizinhos (corpo1, corpo2): o sorteio com semente os espalha
	return float(rand_from_seed(hash("%s|%d" % [str(id), salt]))[0]) / 4294967296.0
