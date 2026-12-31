extends RefCounted
## #689: o nível de detalhe do espaço nas opções de vídeo. Só o que pesa na placa muda: a resolução da vista e quantas contas cada pixel faz.
## O que se vê (corpos, tempestades, estrelas do servidor) é o mesmo em todos.

const NAMES: Array[String] = ["Leve", "Média", "Alta"]
const HIGH := 2
## `scale`: resolução da vista (vezes a escala da imagem 3D); `octaves`: detalhe do relevo; `air_steps`: passos da luz no ar; `soft_foot`:
## finura (raios) da sombra das nuvens; `hole_steps`: passos da luz em volta do buraco negro; `nebulae` e `loose`: nebulosas e estrelas de
## enfeite; `atlas`: lado (pixels) da textura em que as nebulosas são assadas.
const LEVELS: Array[Dictionary] = [
	{"scale": 0.6, "octaves": 5, "air_steps": 5, "soft_foot": 0.005, "hole_steps": 44, "nebulae": 7, "loose": 9000, "atlas": 1024},
	{"scale": 0.8, "octaves": 6, "air_steps": 7, "soft_foot": 0.005, "hole_steps": 64, "nebulae": 11, "loose": 16000, "atlas": 1024},
	{"scale": 1.0, "octaves": 8, "air_steps": 9, "soft_foot": 0.0012, "hole_steps": 96, "nebulae": 16, "loose": 26000, "atlas": 1824}]


static func level(index: int) -> Dictionary:
	return LEVELS[clampi(index, 0, HIGH)]
