extends RefCounted
## Hora do mundo contínua para quem anda pela rota (AD-181): o tick do último delta (`store.last_tick`) e o do relógio
## (`/simulation/status`) a ancoram; entre eles avança `ticksPerSecond` por segundo, nunca mais de um tick à frente do
## servidor (o motor publica um delta por tick). Pausado não anda; o passo manual chega pelo delta e salta para ele.
## #596 (AD-404): o delta diz só a hora cheia (o motor guarda horas na rota); o instante do motor (`atMs` do status, com a fração)
## é a verdade. A cada leitura do status (a barra do relógio relê a cada 1 s) o relógio volta a ele nos dois sentidos: perto (até `lead`, ~2 s de tempo real no ritmo)
## converge sem salto, mudando o passo (`SLEW_S`); longe (o fim do pulo, outro degrau, outro mundo) vai direto para ele. Entre as
## leituras anda no ritmo que o motor MOSTROU entre as duas últimas (o declarado é só o começo: na máquina carregada o motor anda
## menos, e o relógio extrapolado ia dezenas de segundos à frente). Sem isto o pulo deixava o relógio 1 h à frente (o mundo parava
## para quem olha até o motor alcançar) ou 50 min atrás.

const LEAD_S := 2.0 ## segundos reais de mundo, no ritmo, que o relógio pode estar longe do motor sem ir direto para ele
const SLEW_S := 2.0 ## o erro menor some em ~SLEW_S segundos (o passo fica entre SLEW_MIN e SLEW_MAX do ritmo: nada que pareça salto)
const SLEW_MIN := 0.8
const SLEW_MAX := 1.2
const LEAP_S := 0.3 ## #782: segundos de mundo que o relógio pula sem que se veja (meio metro de caminhada)
const LEAP_REAL_S := 0.1 ## …ou, no ritmo acelerado, tantos segundos reais de mundo
const MEASURE_S := 0.5 ## segundos andando entre duas leituras para medir o ritmo do motor
const MEASURE_MAX := 3.0 ## o ritmo medido não passa de tantas vezes o declarado (leitura fora de ordem não dispara o relógio)

var tick := 0.0
var rate := 1.0 ## ticks por segundo com que o relógio anda: o do motor medido, ou o declarado até medir
var nominal := 1.0 ## ticks por segundo que o motor declara (`app.hours_per_second`)
var told := false ## #782: o motor já disse o ritmo; antes disso `rate` é só um padrão, e não um pulo
var paused := false
var server_tick := -1
var server_at := -1.0 ## o instante do motor (horas, com a fração) na última leitura do status; -1 sem leitura
var lead := 0.0 ## quanto o relógio pode ficar longe de `server_at` (horas): o maior entre um tick do motor e LEAD_S no ritmo
var leapt := false ## #782: a hora pulou mais que LEAP_S desde a última vez que o desenho olhou (ele apaga): quem anda não atravessa a rua com ela
var _since := 0.0 ## segundos andando desde a última leitura do status


## Tick que o servidor disse (delta ou status): o relógio nunca fica atrás dele. Com o instante do motor já lido (#596), a hora
## cheia do delta só solta o teto; o relógio pouco atrás (até `lead`) alcança pelo passo, sem o salto na virada da hora.
func observe(server: int) -> void:
	if server < 0:
		return
	if server > server_tick:
		server_tick = server
	var behind := float(server_tick) - tick
	if behind > 0.0 and (server_at < 0.0 or behind > lead):
		_leap(float(server_tick))


## O status do motor: `server` é o instante em horas (com a fração; < 0 = não veio), `step_hours` o Δ do tick em vigor.
func set_status(server: float, ticks_per_second: float, is_paused: bool, step_hours: float = 0.0) -> void:
	told = true
	var declared := maxf(ticks_per_second, 0.0)
	var same_pace := absf(declared - nominal) <= declared * 0.01 and not paused and not is_paused
	if same_pace and server >= server_at and server_at >= 0.0 and _since >= MEASURE_S:
		rate = lerpf(rate, minf((server - server_at) / _since, declared * MEASURE_MAX), 0.5) # o que o motor andou de fato
	elif not same_pace:
		rate = declared
	nominal = declared
	paused = is_paused
	lead = maxf(step_hours, declared * LEAD_S)
	if server < 0.0:
		return
	if server < server_at - lead: # outro mundo (ou o motor voltou): a hora de antes não vale mais
		server_tick = -1
	server_at = server
	_since = 0.0
	observe(floori(server))
	if paused or absf(tick - server) > lead: # parado não converge andando: fica onde o motor está
		_leap(server)


func _leap(to: float) -> void:
	leapt = leapt or (tick > 0.0 and absf(to - tick) > maxf(LEAP_S / 3600.0, rate * LEAP_REAL_S)) # a primeira hora lida não é pulo
	tick = to


## O instante do motor agora, pela última leitura e pelo ritmo (sem leitura, o próprio relógio).
func engine_now() -> float:
	return server_at + _since * rate if server_at >= 0.0 else tick


func advance(seconds: float) -> void:
	if paused or server_tick < 0:
		return
	var step := seconds * rate
	if server_at >= 0.0:
		_since += seconds
		if rate > 0.0: # à frente anda menos, atrás anda mais
			step *= clampf(1.0 - (tick - engine_now()) / (rate * SLEW_S), SLEW_MIN, SLEW_MAX)
	tick = minf(tick + step, float(server_tick) + 1.0)
