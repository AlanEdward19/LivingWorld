extends RefCounted
## #689: dados de exemplo NO FORMATO DO CONTRATO (#687), como se a rota tivesse respondido: servem aos testes e às capturas enquanto a
## API do cosmos não existe no servidor aberto. O jogo normal nunca usa isto: sem a rota, a visão some em silêncio.
## Unidades das rotas (`docs/domain/cosmos-api.md`): anos-luz com z para o norte, km, kg, graus, kPa, K, ms do mundo; estrela em Sóis.
## A grade do planeta e as tempestades ainda não têm rota: o formato delas aqui é o que o leitor aceita (`cosmos_read.gd`).

const AU := 1.495978707e11
const AU_KM := AU / 1000.0
const DAY_MS := 86400000.0
const HOME_SYSTEM := "home"
const HOME_BODY := "home_p3"
const SITE := {"lat": 0.66, "lon": 0.35} ## onde o mapa do mundo fica no planeta de exemplo (rad)
const HOME_LY := [26660.0, 10.0, 55.0]


static func universe(time_ms := 0.0) -> Dictionary:
	return {"universeId": "solara", "seed": 7, "timeMs": time_ms,
		"galaxy": {"kind": "spiral", "name": "Espiral Mansa", "radiusLy": 52850.0, "diskScaleLy": 8500.0, "diskHeightLy": 980.0, "bulgeRadiusLy": 7500.0, "arms": 4, "armPitchDeg": 14.0,
			"armContrast": 0.8, "referenceRadiusLy": 26660.0, "sectorLy": 20.0, "maxQueryRadius": 4, "stars": 1.0e11, "coreId": "core"},
		"home": {"systemId": HOME_SYSTEM, "bodyId": HOME_BODY, "pos": HOME_LY, "lat": rad_to_deg(SITE.lat), "lon": rad_to_deg(SITE.lon)}}


## Estrelas em volta, em anos-luz do centro da galáxia (a maioria é anã fria).
static func systems(count := 900, radius := 90.0) -> Dictionary:
	var rng := RandomNumberGenerator.new()
	rng.seed = 689
	var list: Array = [_star(HOME_SYSTEM, "Solara", [0.0, 0.0, 0.0], "G", 5772.0, 1.0, 1.0, "star"),
		_star("s-hole", "Olho Fundo", [21.0, 15.0, 6.0], "BH", 0.0, 4.24e-5, 0.4, "blackHole", 10.0),
		_star("s-pulse", "Metrônomo", [-17.0, 20.0, -5.0], "NS", 600000.0, 1.72e-5, 0.1, "neutron", 1.4),
		_star("s-ember", "Brasa Velha", [-24.0, -13.0, 9.0], "M", 3400.0, 60.0, 900.0, "star", 1.2),
		_star("s-white", "Vela Fria", [11.0, -18.0, -8.0], "DA", 14000.0, 0.0099, 0.01, "whiteDwarf", 0.6),
		_star("s-blue", "Farol", [33.0, -24.0, 14.0], "B", 21000.0, 6.6, 9000.0, "star", 9.0)]
	for i in count:
		var d := Vector3(rng.randfn(), rng.randfn() * 0.75, rng.randfn()).normalized() * pow(rng.randf(), 0.42) * radius
		var roll := rng.randf()
		var temp := lerpf(2700.0, 3900.0, rng.randf())
		var size := 0.35
		var lum := 0.03
		var letter := "M"
		if roll > 0.70:
			temp = lerpf(3900.0, 5300.0, rng.randf()); size = 0.75; lum = 0.3; letter = "K"
		if roll > 0.84:
			temp = lerpf(5300.0, 6400.0, rng.randf()); size = 1.05; lum = 1.4; letter = "G"
		if roll > 0.92:
			temp = lerpf(6400.0, 9800.0, rng.randf()); size = 1.7; lum = 14.0; letter = "A"
		if roll > 0.975:
			temp = lerpf(3300.0, 4700.0, rng.randf()); size = 22.0; lum = 180.0; letter = "K"
		if roll > 0.992:
			temp = lerpf(11000.0, 26000.0, rng.randf()); size = 4.5; lum = 2500.0; letter = "B"
		list.append(_star("s-%d" % (i + 1), "", [d.x, -d.z, d.y], letter, temp, size, lum, "star"))
	return {"sector": [1333, 0, 2], "r": 4, "sectorLy": 20.0, "truncated": false, "systems": list}


static func _star(id: String, name: String, from_home: Array, letter: String, temp: float, radius: float, lum: float, kind: String, mass := 1.0) -> Dictionary:
	return {"id": id, "name": name if name != "" else null, "pos": [HOME_LY[0] + from_home[0], HOME_LY[1] + from_home[1], HOME_LY[2] + from_home[2]], "class": letter, "tempK": temp, "radius": radius,
		"luminosity": lum, "mass": mass, "giant": radius > 10.0, "kind": kind}


## Um corpo no formato da rota; os argumentos vêm em metros, radianos e dias, como nas tabelas.
static func _body(id: String, name: String, kind: String, radius: float, mass: float, a: float, e: float, inc: float, period_days: float, extra := {}) -> Dictionary:
	var h := float(posmod(hash(id), 6283)) / 1000.0
	var x := {"rotationMs": DAY_MS, "tilt": 0.1, "az": h, "node": h, "peri": fmod(h * 2.7, TAU), "m0": fmod(h * 5.1, TAU), "parentId": null, "tempK": 278.0 / sqrt(maxf(a / AU, 0.01)), "air": {}, "rings": null}
	x.merge(extra, true)
	var air: Variant = null
	if not x.air.is_empty():
		air = {"pressure": x.air.atm * 101.325, "surfaceTempK": x.air.get("tempK", x.tempK), "scaleHeightKm": 8.5, "composition": [{"gas": "N2", "share": 1.0}], "colors": x.air.colors, "layers": x.air.get("layers", [])}
	return {"id": id, "parentId": x.parentId, "kind": kind, "name": name if name != "" else null, "a": a / 1000.0, "e": e, "i": rad_to_deg(inc), "node": rad_to_deg(x.node), "peri": rad_to_deg(x.peri),
		"m0": rad_to_deg(x.m0), "periodMs": period_days * DAY_MS, "nodePeriodMs": 0, "apsisPeriodMs": 0, "radiusKm": radius / 1000.0, "massKg": mass, "gravity": 6.674e-11 * mass / (radius * radius),
		"insolation": pow(AU / a, 2.0), "equilibriumTempK": x.tempK, "habitable": x.tempK > 230.0 and x.tempK < 300.0, "rotationMs": x.rotationMs, "rotation0Deg": 0.0, "axialTiltDeg": rad_to_deg(x.tilt),
		"axisAzimuthDeg": rad_to_deg(x.az), "axisPeriodMs": 0, "absoluteMagnitude": 5.5 if kind == "comet" else null, "atmosphere": air, "rings": x.rings}


static func _layers(list: Array) -> Array:
	return list.map(func(l: Array) -> Dictionary: return {"id": l[0], "fromKm": l[1], "toKm": l[2], "tempK": l[3]})


static func _wrap(star: Dictionary, bodies: Array, belts := [], hole: Variant = null) -> Dictionary:
	return {"id": star.id, "name": star.name, "star": star, "ageGyr": 4.6, "blackHole": hole, "habitableZone": {"innerKm": 0.95 * AU_KM, "outerKm": 1.67 * AU_KM}, "bodies": bodies, "belts": belts}


static func system(id: String) -> Dictionary:
	var star := {}
	for one in systems().systems:
		if one.id == id:
			star = one
	match id:
		HOME_SYSTEM:
			return _home(star)
		"s-hole":
			return _wrap(star, [_body(id + "_p1", "Resto", "rocky", 5.1e6, 3.0e24, 0.9 * AU, 0.12, 0.10, 98.0)], [],
				{"horizonKm": 29.5, "photonSphereKm": 44.3, "shadowKm": 76.7, "lensDeflectionDegAt10Horizons": 11.5, "disk": {"innerKm": 88.5, "outerKm": 324.5, "peakTempK": 9000.0}})
		"s-pulse":
			return _wrap(star, [_body(id + "_p1", "Casca", "dwarf", 2.0e6, 6.0e22, 9.0 * AU, 0.02, 0.03, 9000.0)])
	if star.is_empty():
		return {}
	var rng := RandomNumberGenerator.new()
	rng.seed = hash(id)
	var bodies: Array = []
	var a := AU * rng.randf_range(0.18, 0.5) + float(star.radius) * 6.957e8 * 3.0
	for i in rng.randi_range(2, 7):
		var kinds := ["rocky", "rocky", "dwarf"] if i < 3 else ["gasGiant", "iceGiant", "dwarf"]
		var kind: String = kinds[rng.randi() % 3]
		var radius: float = {"rocky": 6.0e6, "dwarf": 1.2e6, "gasGiant": 6.6e7, "iceGiant": 2.5e7}[kind] * rng.randf_range(0.6, 1.4)
		var density: float = {"rocky": 5200.0, "dwarf": 2000.0, "gasGiant": 1200.0, "iceGiant": 1500.0}[kind]
		bodies.append(_body("%s_p%d" % [id, i + 1], "", kind, radius, density * 4.18879 * pow(radius, 3.0), a, rng.randf_range(0.0, 0.12), rng.randf_range(0.0, 0.08), 365.25 * pow(a / AU, 1.5)))
		a *= rng.randf_range(1.45, 1.95)
	return _wrap(star, bodies)


static func _home(star: Dictionary) -> Dictionary:
	var p := HOME_SYSTEM + "_"
	return _wrap(star, [
		_body(p + "p1", "Cinza", "rocky", 2.44e6, 3.3e23, 0.387 * AU, 0.2056, 0.122, 87.97, {"rotationMs": 58.6 * DAY_MS, "tilt": 0.0, "m0": 0.6}),
		_body(p + "p2", "Véspera", "rocky", 6.05e6, 4.87e24, 0.723 * AU, 0.0068, 0.059, 224.7, {"rotationMs": -243.0 * DAY_MS, "tilt": 0.046, "m0": 2.5,
			"air": {"atm": 90.8, "tempK": 737.0, "colors": ["#e0b45c", "#f3dc9a", "#c77b3a"], "layers": _layers([["troposphere", 0, 65, 500], ["mesosphere", 65, 120, 200]])}}),
		_body(HOME_BODY, "Lar", "rocky", 6.371e6, 5.97e24, AU, 0.0167, 0.0, 365.25, {"tilt": 0.4091, "az": PI / 2.0, "node": 0.0, "peri": 1.8, "m0": 3.3,
			"air": {"atm": 1.0, "tempK": 288.0, "colors": ["#3a6fd8", "#a9c9f5", "#f2a36b"], "layers": _layers([["troposphere", 0, 12, 288], ["stratosphere", 12, 50, 230], ["mesosphere", 50, 85, 200], ["thermosphere", 85, 600, 1000]])}}),
		_body(HOME_BODY + "_moon", "Nácar", "moon", 1.737e6, 7.35e22, 3.844e8, 0.0549, 0.0898, 27.32, {"parentId": HOME_BODY, "rotationMs": 27.32 * DAY_MS, "tilt": 0.027, "tempK": 250.0, "m0": 1.9}),
		_body(p + "p4", "Ferrugem", "rocky", 3.39e6, 6.42e23, 1.524 * AU, 0.0934, 0.0323, 686.98, {"tilt": 0.4396, "m0": 5.3,
			"air": {"atm": 0.0063, "tempK": 210.0, "colors": ["#c98f62", "#e3b98c", "#7fa6c9"], "layers": _layers([["troposphere", 0, 40, 180]])}}),
		_body(p + "p4_m1", "Lasca", "moon", 1.1e4, 1.06e16, 9.38e6, 0.015, 0.02, 0.32, {"parentId": p + "p4", "tempK": 230.0}),
		_body(p + "p5", "Trovão", "gasGiant", 6.99e7, 1.898e27, 5.203 * AU, 0.0489, 0.0228, 4332.6, {"rotationMs": 0.4135 * DAY_MS, "tilt": 0.0546, "m0": 0.2, "air": {"atm": 1.0, "colors": ["#b5502c", "#dcc6a2", "#9a6238"]}}),
		_body(p + "p5_m1", "Enxofre", "moon", 1.82e6, 8.9e22, 4.22e8, 0.004, 0.001, 1.77, {"parentId": p + "p5", "tempK": 110.0}),
		_body(p + "p5_m2", "Vidro", "moon", 1.56e6, 3.6e22, 6.71e8, 0.009, 0.008, 3.55, {"parentId": p + "p5", "tempK": 102.0}),
		_body(p + "p5_m3", "Colosso", "moon", 2.63e6, 1.48e23, 1.07e9, 0.001, 0.003, 7.15, {"parentId": p + "p5", "tempK": 110.0}),
		_body(p + "p6", "Diadema", "gasGiant", 5.82e7, 5.68e26, 9.537 * AU, 0.0565, 0.0434, 10759.2, {"rotationMs": 0.44 * DAY_MS, "tilt": 0.4665, "m0": 4.4, "air": {"atm": 1.0, "colors": ["#d8b878", "#e6d3a3", "#b8935a"]},
			"rings": {"innerKm": 74500.0, "outerKm": 136700.0, "opacity": 0.95, "color": "#d9c39a", "seed": 3}}),
		_body(p + "p6_m1", "Névoa", "moon", 2.57e6, 1.35e23, 1.222e9, 0.0288, 0.006, 15.95, {"parentId": p + "p6", "tempK": 85.0, "air": {"atm": 1.45, "tempK": 94.0, "colors": ["#d9a24a", "#e0a050", "#8a5a2c"]}}),
		_body(p + "p7", "Boreal", "iceGiant", 2.54e7, 8.68e25, 19.19 * AU, 0.046, 0.0135, 30688.5, {"rotationMs": -0.72 * DAY_MS, "tilt": 1.7064, "m0": 2.2, "air": {"atm": 1.0, "colors": ["#c9eef0", "#a9dfe2", "#7fc0cc"]},
			"rings": {"innerKm": 38000.0, "outerKm": 51000.0, "opacity": 0.16, "color": "#8a9298", "seed": 4}}),
		_body(p + "p8", "Abissal", "iceGiant", 2.46e7, 1.02e26, 30.07 * AU, 0.0087, 0.0309, 60182.0, {"rotationMs": 0.67 * DAY_MS, "tilt": 0.494, "m0": 5.6, "air": {"atm": 1.0, "colors": ["#1d3576", "#5f8fe8", "#2f56b8"]}}),
		_body(p + "c1", "Cauda Longa", "comet", 6.0e3, 1.0e14, 7.5 * AU, 0.86, 0.35, 7502.0, {"m0": 6.15, "node": 2.4, "peri": 1.2})],
		[{"id": p + "main", "kind": "asteroid", "innerKm": 2.15 * AU_KM, "outerKm": 3.25 * AU_KM, "inclinationDeg": 7.0, "count": 4000, "seed": 11},
			{"id": p + "outer", "kind": "ice", "innerKm": 33.0 * AU_KM, "outerKm": 47.0 * AU_KM, "inclinationDeg": 6.0, "count": 3000, "seed": 23}])


## Acontecimentos na janela: um de cada tipo do motor, espalhados em volta de `from_ms`.
static func events(from_ms: float) -> Dictionary:
	return {"events": [
		{"id": "e-storm", "kind": "solarStorm", "bodyId": HOME_SYSTEM, "startMs": from_ms - 3.6e6, "endMs": from_ms + 9.0e7, "lat": 11.46, "lon": 22.92, "magnitude": 0.8, "data": {}},
		{"id": "e-meteor", "kind": "meteorShower", "bodyId": HOME_BODY, "startMs": from_ms - 3.6e6, "endMs": from_ms + 9.0e7, "lat": 17.19, "lon": 57.30, "magnitude": 0.5, "data": {}},
		{"id": "e-nova", "kind": "supernova", "bodyId": "s-blue", "startMs": from_ms - 8.64e7, "endMs": from_ms + 5.0e9, "lat": 0.00, "lon": 0.00, "magnitude": 1.0, "data": {}}]}


static func impact(at_ms: float) -> Dictionary:
	return {"id": "e-impact", "kind": "impact", "bodyId": HOME_BODY, "startMs": at_ms, "endMs": at_ms + 60000.0, "lat": 17.19, "lon": 8.59, "magnitude": 7.0, "data": {"craterM": 90000.0}}


## Grade equiretangular do planeta (norte primeiro, -180° à esquerda): altura em metros (int16), temperatura em décimos de °C (int16),
## chuva em mm/ano (uint16), água e bioma (uint8), tudo little-endian em base64.
static func surface(w := 512, h := 256) -> Dictionary:
	var land := FastNoiseLite.new()
	land.seed = 41
	land.noise_type = FastNoiseLite.TYPE_SIMPLEX_SMOOTH
	land.fractal_octaves = 6
	land.fractal_gain = 0.47
	land.frequency = 0.62
	land.domain_warp_enabled = true
	land.domain_warp_amplitude = 0.28
	land.domain_warp_frequency = 1.3
	var ridge := FastNoiseLite.new()
	ridge.seed = 97
	ridge.noise_type = FastNoiseLite.TYPE_SIMPLEX_SMOOTH
	ridge.fractal_type = FastNoiseLite.FRACTAL_RIDGED
	ridge.fractal_octaves = 5
	ridge.frequency = 1.15
	var damp := FastNoiseLite.new()
	damp.seed = 5
	damp.fractal_octaves = 4
	damp.frequency = 1.6
	var height := PackedByteArray(); height.resize(w * h * 2)
	var temp := PackedByteArray(); temp.resize(w * h * 2)
	var rain := PackedByteArray(); rain.resize(w * h * 2)
	var water := PackedByteArray(); water.resize(w * h)
	var biome := PackedByteArray(); biome.resize(w * h)
	var site := Vector3(cos(SITE.lat) * cos(SITE.lon), sin(SITE.lat), -cos(SITE.lat) * sin(SITE.lon))
	for y in h:
		var lat := (0.5 - (y + 0.5) / h) * PI
		for x in w:
			var lon := ((x + 0.5) / w - 0.5) * TAU
			var d := Vector3(cos(lat) * cos(lon), sin(lat), -cos(lat) * sin(lon))
			var base := land.get_noise_3dv(d * 1.0) + 0.20 * exp(-pow(d.distance_to(site) / 0.42, 2.0)) - 0.03
			var up := base * 7200.0
			if base > 0.0:
				var chain := maxf(ridge.get_noise_3dv(d) - 0.12, 0.0)
				up = base * 2300.0 + chain * chain * 9500.0 * smoothstep(0.02, 0.22, base)
			var i := y * w + x
			var is_water := up <= 0.0
			var t := 29.0 - 53.0 * pow(absf(sin(lat)), 2.2) - maxf(up, 0.0) * 0.0052 + damp.get_noise_3dv(d * 2.0) * 4.0
			var wet := 0.50 + 0.42 * exp(-pow(lat / 0.20, 2.0)) - 0.42 * exp(-pow((absf(lat) - 0.46) / 0.17, 2.0)) + 0.14 * exp(-pow((absf(lat) - 0.95) / 0.20, 2.0)) + damp.get_noise_3dv(d) * 0.55
			wet = clampf(wet - smoothstep(0.08, 0.40, base) * 0.20, 0.02, 1.0)
			height.encode_s16(i * 2, clampi(int(up), -11000, 9000))
			temp.encode_s16(i * 2, int(t * 10.0))
			rain.encode_u16(i * 2, int(wet * 2600.0))
			water[i] = 1 if is_water else 0
			biome[i] = 0 if is_water else (1 if t < -6.0 else (2 if wet < 0.2 else (3 if wet < 0.5 else 4)))
	return {"w": w, "h": h, "version": 1, "height": Marshalls.raw_to_base64(height), "temperature": Marshalls.raw_to_base64(temp),
		"rain": Marshalls.raw_to_base64(rain), "water": Marshalls.raw_to_base64(water), "biome": Marshalls.raw_to_base64(biome)}


static func weather(w := 64, h := 32) -> Dictionary:
	var noise := FastNoiseLite.new()
	noise.seed = 311
	noise.fractal_octaves = 3
	noise.frequency = 1.5
	var cloud := PackedByteArray(); cloud.resize(w * h)
	var east := PackedByteArray(); east.resize(w * h)
	var north := PackedByteArray(); north.resize(w * h)
	for y in h:
		var lat := (0.5 - (y + 0.5) / h) * PI
		for x in w:
			var lon := ((x + 0.5) / w - 0.5) * TAU
			var d := Vector3(cos(lat) * cos(lon), sin(lat), -cos(lat) * sin(lon))
			var c := 0.42 + 0.20 * exp(-pow(lat / 0.14, 2.0)) - 0.20 * exp(-pow((absf(lat) - 0.42) / 0.16, 2.0)) + 0.18 * exp(-pow((absf(lat) - 1.0) / 0.22, 2.0)) + noise.get_noise_3dv(d) * 0.55
			var i := y * w + x
			cloud[i] = int(clampf(c, 0.02, 0.98) * 255.0)
			east.encode_s8(i, int(clampf(-9.0 * cos(lat * 3.0) + noise.get_noise_3dv(d * 1.3 + Vector3.ONE) * 14.0, -60.0, 60.0)))
			north.encode_s8(i, int(clampf(noise.get_noise_3dv(d * 1.3 - Vector3.ONE) * 14.0, -60.0, 60.0)))
	return {"w": w, "h": h, "cloud": Marshalls.raw_to_base64(cloud), "windEast": Marshalls.raw_to_base64(east), "windNorth": Marshalls.raw_to_base64(north),
		"storms": [{"id": "h1", "kind": "hurricane", "lat": 20.63, "lon": 49.27, "radiusKm": 620, "intensity": 1.0, "headingDeg": 300},
			{"id": "h2", "kind": "hurricane", "lat": -17.19, "lon": -20.05, "radiusKm": 480, "intensity": 0.8, "headingDeg": 240},
			{"id": "t1", "kind": "thunderstorm", "lat": 3.44, "lon": -14.32, "radiusKm": 420, "intensity": 0.9, "headingDeg": 90},
			{"id": "t2", "kind": "thunderstorm", "lat": 6.88, "lon": 108.86, "radiusKm": 500, "intensity": 1.0, "headingDeg": 90},
			{"id": "t3", "kind": "thunderstorm", "lat": -8.59, "lon": 154.70, "radiusKm": 380, "intensity": 0.8, "headingDeg": 90}]}


static func universes(now_ms: float) -> Dictionary:
	var year := 365.25 * DAY_MS
	return {"universes": [
		{"id": "u-0", "isCurrent": true, "parentId": null, "kind": "foreign", "name": "Origem", "divergeMs": 0, "nowMs": now_ms, "simulatedToMs": now_ms, "seed": 7, "packIds": [], "anchors": 3, "stability": 0.92, "position": [0.0, 0.0, 0.0]},
		{"id": "u-1", "parentId": "u-0", "kind": "branch", "name": "A ponte que não caiu", "divergeMs": now_ms * 0.4, "nowMs": now_ms + 3.0 * year, "simulatedToMs": now_ms + 3.0 * year, "seed": 7, "packIds": [], "anchors": 1, "stability": 0.8, "position": [1.0, 0.35, -0.45]},
		{"id": "u-2", "parentId": "u-0", "kind": "branch", "name": "Inverno comprido", "divergeMs": now_ms * 0.7, "nowMs": now_ms, "simulatedToMs": now_ms, "seed": 7, "packIds": [], "anchors": 0, "stability": 0.55, "position": [-0.85, 0.55, -0.35]},
		{"id": "u-3", "parentId": "u-1", "kind": "branch", "name": "Duas coroas", "divergeMs": now_ms * 0.9, "nowMs": now_ms + year, "simulatedToMs": now_ms + year, "seed": 7, "packIds": [], "anchors": 0, "stability": 0.7, "position": [1.75, 0.95, -0.15]},
		{"id": "u-4", "parentId": null, "kind": "foreign", "name": "Aço e Neblina", "divergeMs": 0, "nowMs": 80.0 * year, "simulatedToMs": 80.0 * year, "seed": 99, "packIds": ["pacote-industrial"], "anchors": 2, "stability": 0.66, "position": [-1.55, -0.45, 0.65]},
		{"id": "u-5", "parentId": null, "kind": "foreign", "name": "Mar sem Fim", "divergeMs": 0, "nowMs": 12.0 * year, "simulatedToMs": 12.0 * year, "seed": 512, "packIds": ["pacote-oceano"], "anchors": 1, "stability": 0.24, "position": [0.75, -0.75, 0.75]},
		{"id": "u-6", "parentId": "u-4", "kind": "branch", "name": "A última caldeira", "divergeMs": 60.0 * year, "nowMs": 81.0 * year, "simulatedToMs": 81.0 * year, "seed": 99, "packIds": ["pacote-industrial"], "anchors": 0, "stability": 0.45, "position": [-2.35, 0.25, 0.15]}]}


static func incursions(now_ms: float) -> Dictionary:
	return {"incursions": [{"id": "i-1", "universes": ["u-0", "u-5"], "causeId": "maquina-de-mare", "stage": "sharedSky", "progress": 0.45,
		"contact": [{"lat": 25.78, "lon": 11.46}], "startMs": now_ms - 8.64e7, "deadlineMs": now_ms + 6.0 * DAY_MS, "outcomes": ["pushApart", "refugees"]}]}


## O transporte de exemplo: responde às rotas do cosmos com o que está acima.
static func answer(path: String, now_ms: float) -> Variant:
	var route := path.get_slice("?", 0)
	if route == "/cosmos/universe":
		return universe(now_ms)
	if route == "/cosmos/systems":
		return systems()
	if route.begins_with("/cosmos/systems/"):
		var found := system(route.trim_prefix("/cosmos/systems/").uri_decode())
		return found if not found.is_empty() else null
	if route == "/cosmos/events":
		return events(now_ms)
	if route.begins_with("/planet/") and route.ends_with("/surface"):
		return surface() if route.contains(HOME_BODY.uri_encode()) or route.contains(HOME_BODY) else null
	if route.begins_with("/planet/") and route.ends_with("/weather"):
		return weather() if route.contains(HOME_BODY.uri_encode()) or route.contains(HOME_BODY) else null
	if route == "/multiverse/universes":
		return universes(now_ms)
	if route == "/multiverse/incursions":
		return incursions(now_ms)
	return null
