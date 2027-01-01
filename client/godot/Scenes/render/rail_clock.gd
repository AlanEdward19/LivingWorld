extends RefCounted
## #1505: onde cada trem está a esta hora do mundo. É a mesma conta do motor (`RailTimes`): a ida parada por parada, a volta, e em cada trecho arrancar, correr e frear.

var points: PackedVector2Array ## o trilho, em células
var along: PackedFloat64Array ## a quantos metros do começo está cada ponto
var marks: PackedFloat64Array ## e cada parada
var legs: Array[float] = [] ## ms de cada trecho
var cycle := 1.0
var top: float
var accel: float
var dwell: float
var trains: int


func _init(line: Dictionary, cell_m: float) -> void:
	top = float(line.get("mps", 80.0))
	accel = float(line.get("accel", 1.6))
	dwell = float(line.get("dwellSeconds", 20)) * 1000.0
	trains = int(line.get("trains", 1))
	for p: Array in line.path:
		points.append(Vector2(p[0], p[1]))
	along.append(0.0)
	for i in range(1, points.size()):
		along.append(along[i - 1] + points[i - 1].distance_to(points[i]) * cell_m)
	for stop: Dictionary in line.stops:
		marks.append(_mark(Vector2(stop.at[0] + 0.5, stop.at[1] + 0.5), cell_m))
	var all := 0.0
	for i in marks.size() - 1:
		legs.append(maxf(1.0, ceilf(_seconds(marks[i + 1] - marks[i]) * 1000.0)))
		all += legs[i]
	cycle = 2.0 * (all + legs.size() * dwell)


func long() -> float:
	return along[-1]


func _mark(at: Vector2, cell_m: float) -> float:
	var best := INF
	var out := 0.0
	for i in range(1, points.size()):
		var way := points[i] - points[i - 1]
		var k := 0.0 if way.length_squared() <= 0.0 else clampf((at - points[i - 1]).dot(way) / way.length_squared(), 0.0, 1.0)
		var far := (points[i - 1] + way * k).distance_squared_to(at)
		if far < best:
			best = far
			out = along[i - 1] + way.length() * k * cell_m
	return out


func _seconds(metres: float) -> float:
	return metres / top + top / accel if metres >= top * top / accel else 2.0 * sqrt(maxf(metres, 0.0) / accel)


func _gone(metres: float, s: float) -> float:
	var whole := _seconds(metres)
	if s >= whole:
		return metres
	var rise := minf(top / accel, whole / 2.0)
	if s <= rise:
		return accel * s * s / 2.0
	return accel * rise * rise / 2.0 + accel * rise * (s - rise) if s <= whole - rise else metres - accel * (whole - s) * (whole - s) / 2.0


## O trem `k` em `ms`: {metres, forward, speed (m/s), stop (a parada em que está, ou -1)}.
func where(k: int, ms: float) -> Dictionary:
	var t := fposmod(ms + floorf(cycle * k / trains), cycle)
	var n := legs.size()
	for i in n * 2:
		var forward := i < n
		var from := i if forward else 2 * n - i
		if t < dwell:
			return {"metres": marks[from], "forward": forward, "speed": 0.0, "stop": from}
		t -= dwell
		var leg := legs[from if forward else from - 1]
		if t < leg:
			var far := marks[from + 1] - marks[from] if forward else marks[from] - marks[from - 1]
			var gone := _gone(far, t / 1000.0)
			var speed := (_gone(far, t / 1000.0 + 0.1) - gone) * 10.0
			return {"metres": marks[from] + (gone if forward else -gone), "forward": forward, "speed": speed, "stop": -1}
		t -= leg
	return {"metres": marks[0], "forward": true, "speed": 0.0, "stop": 0}


## O ponto do trilho a tantos metros do começo e para onde ele vai: [Vector2 (células), Vector2]. Fora das pontas segue reto.
func at(metres: float) -> Array:
	var i := clampi(along.bsearch(metres), 1, points.size() - 1)
	var way := points[i] - points[i - 1]
	var k := (metres - along[i - 1]) / maxf(along[i] - along[i - 1], 0.001)
	return [points[i - 1] + way * k, way.normalized()]
