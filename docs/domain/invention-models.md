# Maquetes para prever viagens de carga (#1556)

Use `"TransportModels": true` em `Rules.Invention`. A opção vem desligada.
A bancada presencial, os veículos de terra e os materiais físicos de carga
precisam estar ligados. O modelo aparece quando quem sabe fabricar sente
falta de capacidade de carga e já imaginou um veículo plausível. A comparação
usa outro desenho ou a alternativa de continuar levando a carga a pé.

O inventor pode montar um tabuleiro com um material do próprio desenho.
A receita cobra o material do estoque, do mercado ou da natureza e requer
pelo menos duas horas de montagem, mais coleta e viagens quando necessárias.
As mesmas interrupções de qualquer protótipo valem aqui. Material insuficiente
ou abandono impedem a conclusão.

Em cada rodada, um contador representa o transportador que pega na banca o
que cabe e descarrega em casa. A maquete compara as duas propostas em até
oito viagens por desenho. Usa a carga que faltou, uma estimativa de quanto
cabe nos braços, a capacidade calculada com a força de quem puxa e a crença sobre os materiais e
um custo de viagem aproximado a partir do tempo perdido. Compara o trabalho
de fabricar com as viagens estimadas de quatro compras parecidas. Quando
continuar levando a pé custa menos, a pessoa pode adiar a fabricação.

Uma alternativa pode ganhar ao exigir menos viagens ou custar menos horas
de fabricação para o mesmo número de viagens. Quando as duas extrapolam
a escala da maquete, vale o desenho que o inventor preferia antes.
O escolhido passa pela bancada e pela física do protótipo em tamanho real.
A capacidade estimada pode estar errada. O log liga a tentativa real ao
evento de conclusão da maquete.

A obra em andamento usa a mesma fila que outros protótipos. A maquete só
entra no acervo depois de construída. O acervo guarda até 64 conclusões e
dura dois meses, com descarte também por morte. Durante esse tempo, a
pessoa usa o fluxo de fabricação comum sem abrir outra maquete.

O modelo representa uma tarefa do próprio NPC e sua casa. As quantidades,
as peças dos veículos e a escolha emergem do estado do mundo. As operações
da maquete são carregar, viajar e descarregar. A execução é limitada a
esses contadores, sem rodar código de NPC ou instanciar um mundo dentro dele.

## Como repetir

```bash
bash scripts/observe-transport-models.sh 15 36 1
LW_MEASURE_SCALE_ONLY=1 LW_MEASURE_POP=1000 bash scripts/compare-simulation-cost.sh ../LivingWorld
LW_MEASURE_SCALE_ONLY=1 LW_MEASURE_POP=1000 LW_MEASURE_MODELS=off \
  LW_AFTER_ENV=LW_MEASURE_MODELS=on bash scripts/compare-simulation-cost.sh .
```

## Resultados

Um piloto de 10 anos em oito sementes, restrito a comparar dois veículos,
não gerou maquetes. O desenho final também considera continuar a pé e ajusta
a tração à capacidade física. Em 36 pares de mundos regionais por 15 anos,
os NPCs construíram dez maquetes em quatro sementes. Quatro decisões mudaram.
Na seed 4, a maquete levou o inventor a continuar a pé. Na seed 28, houve
sete maquetes, três mudanças de desenho e 700 viagens em veículo, contra 96
no controle. No total, foram 1.321 contra 1.853 viagens e seis contra doze
veículos inventados. As diferenças não estabelecem uma vantagem de bem-estar.

Com a opção desligada, os seis mundos de 1.000 NPCs tiveram o mesmo hash
e 14.748 bytes de snapshot por vivo. Em três pares, o tempo mediano por NPC
por tick foi 0,997 para 0,995 µs com 34.056 bytes alocados por tick.
Com matérias físicas na mesma árvore, ativá-la mudou de 1,009 para 1,014 µs
e manteve 34.561 bytes por tick. A amostra de escala cobre 30 dias.

Nos 36 pares de longa duração com a força individual, a mediana da razão
ligada/desligada foi 1,000 para o tempo e para a alocação por NPC-tick.
Essa medição paralela captura o efeito das mudanças de comportamento e
estima NPC-ticks pelo número de vivos no início de cada dia. Há variação
por vila. O ensaio de escala controla população inicial e ordem das rodadas.
