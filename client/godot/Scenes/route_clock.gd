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
## #653 (AD-418): pouco à frente do motor (o ritmo caiu, ou o motor segura o mundo), anda mais devagar até ele alcançar (AHEAD_MIN do
## ritmo), por no máximo SLOW_S segundos reais. Mais que isso (de 60× para 1× com o aviso atrasado), vai para o motor de uma vez e diz
## quanto em `jumped`: o renderizador deixa quem está à vista no lugar e no passo dele, e acerta quem está fora. O fim do pulo (à frente
## mais que FAR_S segundos reais no ritmo) e outro mundo levam todos direto para o motor. Na troca de ritmo o passo medido do motor segue, na proporção
## (o motor segurado continua segurado), em vez de voltar ao declarado e correr à frente.

const LEAD_S := 2.0 ## segundos reais de mundo, no ritmo, que o relógio pode estar longe do motor sem ir direto para ele
const SLEW_S := 2.0 ## o erro menor some em ~SLEW_S segundos (o passo fica entre SLEW_MIN e SLEW_MAX do ritmo: nada que pareça salto)
const SLEW_MIN := 0.8
const SLEW_MAX := 1.2
const LEAP_S := 0.3 ## #782: segundos de mundo que o relógio pula sem que se veja (meio metro de caminhada)
const LEAP_REAL_S := 0.1 ## …ou, no ritmo acelerado, tantos segundos reais de mundo
const MEASURE_S := 0.5 ## segundos andando entre duas leituras para medir o ritmo do motor
const MEASURE_MAX := 3.0 ## o ritmo medido não passa de tantas vezes o declarado (leitura fora de ordem não dispara o relógio)
const AHEAD_MIN := 0.5 ## #653: à frente do motor mais que `lead`, o relógio anda a esta fração do ritmo até ele alcançar
const SLOW_S := 4.0 ## #653: por no máximo tantos segundos reais: com meio minuto à frente, a rua inteira andava a meio passo por um minuto
const SkipVeil := preload("res://Scenes/skip_veil.gd") ## `SKIP_RATE`: a partir de quando é o pulo, não uma velocidade
const FAR_S := 30.0 ## #653: à frente mais que tantos segundos reais no ritmo (o fim do pulo, horas de mundo) vai direto para o motor

var tick := 0.0
var rate := 1.0 ## ticks por segundo com que o relógio anda: o do motor medido, ou o declarado até medir
var nominal := 1.0 ## ticks por segundo que o motor declara (`app.hours_per_second`)
var told := false ## #782: o motor já disse o ritmo; antes disso `rate` é só um padrão, e não um pulo
var paused := false
var server_tick := -1
var server_at := -1.0 ## o instante do motor (horas, com a fração) na última leitura do status; -1 sem leitura
var lead := 0.0 ## quanto o relógio pode ficar longe de `server_at` (horas): o maior entre um tick do motor e LEAD_S no ritmo
var jumped := 0.0 ## #653: horas que o relógio andou de uma vez no mesmo mundo (negativo = voltou; -INF = outro mundo ou o fim do pulo, todos vão com ele) desde que o renderizador leu e zerou
var leapt := false ## #782: a hora pulou mais que LEAP_S desde a última vez que o desenho olhou (ele apaga): quem anda não atravessa a rua com ela
var _since := 0.0 ## segundos andando desde a última leitura do status
var _skipped := false ## #615: o mundo vinha no pulo e o relógio ainda não se juntou ao motor
var _pace_ref := 0.0 ## #653: a medida de "longe" do FAR_S: o maior ritmo declarado desde que o relógio esteve junto do motor (a pausa declara 0 e não conta; o pulo não passa dele)


## #653: antes da primeira leitura do motor, o relógio do jogo anda a 1×. No ritmo de fábrica (uma hora por segundo), a cidade que chegava
## antes do status corria pela rua até ele vir.
func start_real_time() -> void:
	rate = 1.0 / 3600.0
	nominal = rate


## Tick que o servidor disse (delta ou status): o relógio nunca fica atrás dele. Com o instante do motor já lido (#596), a hora
## cheia do delta só solta o teto; o relógio pouco atrás (até `lead`) alcança pelo passo, sem o salto na virada da hora.
func observe(server: int) -> void:
	if server < 0:
		return
	if server > server_tick:
		server_tick = server
	var behind := float(server_tick) - tick
	if behind > 0.0 and (server_at < 0.0 or behind > lead):
		jumped += behind
		_leap(float(server_tick))


## O status do motor: `server` é o instante em horas (com a fração; < 0 = não veio), `step_hours` o Δ do tick em vigor.
func set_status(server: float, ticks_per_second: float, is_paused: bool, step_hours: float = 0.0) -> void:
	_skipped = _skipped or (told and nominal > SkipVeil.SKIP_RATE)
	told = true
	var declared := maxf(ticks_per_second, 0.0)
	var same_pace := absf(declared - nominal) <= declared * 0.01 and not paused and not is_paused
	if same_pace and server >= server_at and server_at >= 0.0 and _since >= MEASURE_S:
		rate = lerpf(rate, minf((server - server_at) / _since, declared * MEASURE_MAX), 0.5) # o que o motor andou de fato
	elif not same_pace: # #653: o passo medido do motor segue na proporção (sem medida, pausado antes ou agora: o declarado)
		rate = declared if paused or is_paused or nominal <= 0.0 or server_at < 0.0 else clampf(rate * declared / nominal, 0.0, declared * MEASURE_MAX)
	nominal = declared
	paused = is_paused
	if declared > 0.0: # de 60× para 1×, o aviso meio segundo atrasado deixa o relógio 30 s à frente: a distância é a do ritmo de antes
		_pace_ref = maxf(declared, _pace_ref if _pace_ref < SkipVeil.SKIP_RATE else 0.0)
	var was_lead := lead
	lead = maxf(step_hours, declared * LEAD_S)
	if server < 0.0:
		return
	var other := server < server_at - maxf(lead, was_lead) # outro mundo (ou o motor voltou): a hora de antes não vale mais
	if other:
		server_tick = -1
	server_at = server
	_since = 0.0
	observe(floori(server))
	var ahead := tick - server
	var landed := _skipped and declared <= SkipVeil.SKIP_RATE # #615: o pulo acabou agora, com o véu ainda na tela
	if other or ahead > maxf(lead, _pace_ref * FAR_S) or (landed and absf(ahead) > lead): # outro mundo, ou o fim do pulo: todos para onde o motor diz
		_leap(server)
		jumped = -INF
	elif ahead < -lead or (paused and ahead < 0.0) or ahead > lead + declared * (1.0 - AHEAD_MIN) * SLOW_S: # longe, no mesmo mundo
		_leap(server)
		jumped -= ahead
	_skipped = _skipped and not landed
	if declared > 0.0 and tick - server <= lead: # junto do motor de novo: a distância passa a ser a do ritmo de agora
		_pace_ref = declared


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
		if rate > 0.0: # à frente anda menos, atrás anda mais; #653: muito à frente, menos ainda (espera o motor sem voltar)
			var error := tick - engine_now()
			step *= clampf(1.0 - error / (rate * SLEW_S), SLEW_MIN if error <= lead else AHEAD_MIN, SLEW_MAX)
	tick = minf(tick + step, float(server_tick) + 1.0)
