extends RefCounted
## #528: resumo do tempo de quadro de uma medida (passos `fps` e `stress`, lidos por `scripts/client-stress.sh`). A média sozinha
## esconde a travada: o veredito também olha o p1 (FPS no percentil 99 do tempo de quadro) e o p5 (percentil 95), o pior quadro e
## quantos quadros passaram de 33, 50 e 100 ms. Puro: o passo coleta os ms de cada quadro, isto resume (tests/test_frame_stats.gd).

const HITCH_MS := [33.0, 50.0, 100.0]


## Tempo de quadro no percentil `p` (0..1) por posto mais próximo: com 100 quadros, o p99 é o 2º pior.
static func percentile_ms(sorted_ms: Array, p: float) -> float:
	if sorted_ms.is_empty():
		return 0.0
	var index := clampi(ceili(p * sorted_ms.size()) - 1, 0, sorted_ms.size() - 1)
	return float(sorted_ms[index])


## `frame_ms`: a duração de cada quadro medido, em ms. Devolve quadros, FPS médio (quadros / tempo), p1 e p5 em FPS, p99 e p95
## em ms, pior quadro e as travadas acima de cada limite de `HITCH_MS`.
static func summarize(frame_ms: Array) -> Dictionary:
	var stats := {"frames": frame_ms.size(), "fps": 0.0, "p1_fps": 0.0, "p5_fps": 0.0, "p99_ms": 0.0, "p95_ms": 0.0,
		"worst_ms": 0.0, "hitch33": 0, "hitch50": 0, "hitch100": 0}
	if frame_ms.is_empty():
		return stats
	var sorted := frame_ms.duplicate()
	sorted.sort()
	var total := 0.0
	for ms in frame_ms:
		total += float(ms)
		for limit in HITCH_MS:
			if float(ms) > limit:
				stats["hitch%d" % int(limit)] += 1
	stats.fps = frame_ms.size() / (total / 1000.0) if total > 0.0 else 0.0
	stats.p99_ms = percentile_ms(sorted, 0.99)
	stats.p95_ms = percentile_ms(sorted, 0.95)
	stats.p1_fps = 1000.0 / stats.p99_ms if stats.p99_ms > 0.0 else 0.0
	stats.p5_fps = 1000.0 / stats.p95_ms if stats.p95_ms > 0.0 else 0.0
	stats.worst_ms = float(sorted[sorted.size() - 1])
	return stats


## Os campos que o `client-stress.sh` lê, depois do FPS médio de cada passo: `p1_fps=… p5_fps=… travadas_33=… draws=…`.
## `draws`: média de chamadas de desenho por quadro; `mem_mb` e `vmem_mb`: memória estática e de vídeo no fim da medida.
static func fields(stats: Dictionary, draws: float, mem_mb: float, vmem_mb: float) -> String:
	return "pior_quadro_ms=%.1f p1_fps=%.1f p5_fps=%.1f p99_ms=%.1f p95_ms=%.1f travadas_33=%d travadas_50=%d travadas_100=%d draws=%d mem_mb=%d vmem_mb=%d quadros=%d" % [
		stats.worst_ms, stats.p1_fps, stats.p5_fps, stats.p99_ms, stats.p95_ms, stats.hitch33, stats.hitch50, stats.hitch100,
		roundi(draws), roundi(mem_mb), roundi(vmem_mb), stats.frames]
