extends RefCounted
## #689: relevo e nuvens sorteados pela semente do corpo, no formato da grade lida. É a aparência de um mundo com água líquida enquanto o
## servidor não tem `/planet/{id}/surface` e `/planet/{id}/weather`: sem ela, um planeta com mares seria desenhado como uma lua cinza. Só
## desenho: nada daqui volta ao motor, e a rota, quando existe, manda sozinha. O exemplo dos passos usa o mesmo sorteio.

const M := preload("res://Scenes/cosmos/cosmos_math.gd")
const LIQUID_K := Vector2(250.0, 335.0) ## média em que há mar em alguma latitude
const LIQUID_ATM := 0.05 ## com menos ar que isto a água ferve ou congela
const SEAS := 0.66 ## parte coberta de mar
const MEAN_C := 14.5 ## média do perfil de temperatura abaixo


## Mundo com água líquida possível, pelo que o motor diz do ar e da temperatura (nunca pelo nome).
static func wet(b: Dictionary) -> bool:
	return not b.is_star and b.kind in ["rocky", "moon", "dwarf"] and float(b.air.get("pressure", 0.0)) >= LIQUID_ATM and b.temp_k >= LIQUID_K.x and b.temp_k <= LIQUID_K.y


static func seeds_of(id: String) -> Vector3i:
	return Vector3i(int(M.seed01(id, 21) * 1e6), int(M.seed01(id, 22) * 1e6), int(M.seed01(id, 23) * 1e6))


static func _noise(noise_seed: int, octaves: int, frequency: float) -> FastNoiseLite:
	var noise := FastNoiseLite.new()
	noise.seed = noise_seed
	noise.noise_type = FastNoiseLite.TYPE_SIMPLEX_SMOOTH
	noise.fractal_octaves = octaves
	noise.frequency = frequency
	return noise


## Direção do centro de uma célula da grade (norte primeiro, −180° à esquerda).
static func _way(x: int, y: int, w: int, h: int) -> Vector3:
	var lat := (0.5 - (y + 0.5) / h) * PI
	var lon := ((x + 0.5) / w - 0.5) * TAU
	return Vector3(cos(lat) * cos(lon), sin(lat), -cos(lat) * sin(lon))


## {w, h, height (km), temp (°C), rain (0..1), water (0/1)}. `site` (lat, lon em rad): um lugar que tem de ser terra firme. `seas`: parte da
## esfera coberta de mar (0 = a que o ruído der).
static func surface(seeds: Vector3i, mean_c := MEAN_C, site: Variant = null, seas := 0.0, w := 512, h := 256) -> Dictionary:
	var land := _noise(seeds.x, 6, 0.62)
	land.fractal_gain = 0.47
	land.domain_warp_enabled = true
	land.domain_warp_amplitude = 0.28
	land.domain_warp_frequency = 1.3
	var ridge := _noise(seeds.y, 5, 1.15)
	ridge.fractal_type = FastNoiseLite.FRACTAL_RIDGED
	var damp := _noise(seeds.z, 4, 1.6)
	var height := PackedFloat32Array()
	var temp := PackedFloat32Array()
	var rain := PackedFloat32Array()
	var water := PackedFloat32Array()
	for a in [height, temp, rain, water]:
		a.resize(w * h)
	var firm := Vector3.ZERO if site == null else Vector3(cos(site.x) * cos(site.y), sin(site.x), -cos(site.x) * sin(site.y))
	var sea := 0.03
	if seas > 0.0:
		var levels := PackedFloat32Array()
		for i in 2000: # pontos espalhados por igual na esfera (espiral áurea)
			var up := 1.0 - (i + 0.5) / 1000.0
			var turn := i * 2.399963
			levels.append(land.get_noise_3dv(Vector3(cos(turn) * sqrt(1.0 - up * up), up, sin(turn) * sqrt(1.0 - up * up))))
		levels.sort()
		sea = levels[int(clampf(seas, 0.0, 0.999) * levels.size())]
	for y in h:
		var lat := (0.5 - (y + 0.5) / h) * PI
		for x in w:
			var d := _way(x, y, w, h)
			var base := land.get_noise_3dv(d) - sea
			if site != null:
				var close := exp(-pow(d.distance_to(firm) / 0.42, 2.0))
				base += 0.20 * close
				if seas > 0.0: # num mar fundo a elevação não basta: o fundo vira costa, com as mesmas enseadas
					base = lerpf(base, absf(base) * 0.6 + 0.05, smoothstep(0.25, 0.75, close))
			var up := base * 7200.0
			if base > 0.0:
				var chain := maxf(ridge.get_noise_3dv(d) - 0.12, 0.0)
				up = base * 2300.0 + chain * chain * 9500.0 * smoothstep(0.02, 0.22, base)
			var i := y * w + x
			var wetness := 0.50 + 0.42 * exp(-pow(lat / 0.20, 2.0)) - 0.42 * exp(-pow((absf(lat) - 0.46) / 0.17, 2.0)) + 0.14 * exp(-pow((absf(lat) - 0.95) / 0.20, 2.0)) + damp.get_noise_3dv(d) * 0.55
			height[i] = clampf(up, -11000.0, 9000.0) * 0.001
			temp[i] = mean_c - MEAN_C + 29.0 - 53.0 * pow(absf(sin(lat)), 2.2) - maxf(up, 0.0) * 0.0052 + damp.get_noise_3dv(d * 2.0) * 4.0
			rain[i] = clampf(wetness - smoothstep(0.08, 0.40, base) * 0.20, 0.02, 1.0)
			water[i] = 1.0 if up <= 0.0 else 0.0
	return {"w": w, "h": h, "version": "", "height": height, "temp": temp, "rain": rain, "water": water}


## {w, h, cloud (0..1), east, north (m/s), storms}: faixas de nuvem pela latitude; tempestade nenhuma, que isso só o motor sabe.
static func weather(noise_seed: int, w := 64, h := 32) -> Dictionary:
	var noise := FastNoiseLite.new()
	noise.seed = noise_seed
	noise.fractal_octaves = 3
	noise.frequency = 1.5
	var cloud := PackedFloat32Array()
	var east := PackedFloat32Array()
	var north := PackedFloat32Array()
	for y in h:
		var lat := (0.5 - (y + 0.5) / h) * PI
		for x in w:
			var d := _way(x, y, w, h)
			var c := 0.42 + 0.20 * exp(-pow(lat / 0.14, 2.0)) - 0.20 * exp(-pow((absf(lat) - 0.42) / 0.16, 2.0)) + 0.18 * exp(-pow((absf(lat) - 1.0) / 0.22, 2.0)) + noise.get_noise_3dv(d) * 0.55
			cloud.append(clampf(c * 1.5, 0.0, 1.0)) # a fração do céu tapada, na média e nos extremos do motor (dois terços)
			east.append(clampf(-9.0 * cos(lat * 3.0) + noise.get_noise_3dv(d * 1.3 + Vector3.ONE) * 14.0, -60.0, 60.0))
			north.append(clampf(noise.get_noise_3dv(d * 1.3 - Vector3.ONE) * 14.0, -60.0, 60.0))
	return {"w": w, "h": h, "cloud": cloud, "east": east, "north": north, "storms": []}
