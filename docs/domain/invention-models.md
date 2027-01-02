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
cabe nos braços, a capacidade calculada com a crença sobre os materiais e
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
bash scripts/observe-transport-models.sh 15 12 1
bash scripts/observe-transport-models.sh 15 24 13
LW_MEASURE_SCALE_ONLY=1 LW_MEASURE_POP=1000 bash scripts/compare-simulation-cost.sh ../LivingWorld
LW_MEASURE_SCALE_ONLY=1 LW_MEASURE_POP=1000 LW_MEASURE_MODELS=off \
  LW_AFTER_ENV=LW_MEASURE_MODELS=on bash scripts/compare-simulation-cost.sh .
```

## Resultados iniciais

Um piloto de 10 anos em oito sementes, restrito a comparar dois veículos,
não gerou maquetes. Na versão que também considera a viagem a pé, o ensaio
de 15 anos em 12 sementes encontrou uma na seed 4. Ela adiou a fabricação.
O controle da seed 4 inventou três veículos e fez 129 viagens; o mundo com
maquetes não chegou a fazer viagens em veículo nessa seed.

Com a opção desligada, os seis mundos de 1.000 NPCs tiveram o mesmo hash
e 14.748 bytes de snapshot por vivo. Em três pares, o tempo mediano por NPC
por tick foi 0,997 para 0,995 µs com 34.056 bytes alocados por tick.
Com matérias físicas na mesma árvore, ativá-la mudou de 1,009 para 1,014 µs
e manteve 34.561 bytes por tick. A amostra de escala cobre 30 dias.

## Sementes inéditas

Nas seeds 13–36 durante 15 anos, houve nove maquetes concluídas em três mundos
e três escolhas alteradas. A seed 28 fez sete maquetes, alterou três escolhas
e fez 700 viagens em veículo, contra 96 no par de controle. Somando os 24
mundos, os totais foram 1.307 contra 1.710 viagens e seis contra nove veículos
inventados. As diferenças não estabelecem uma vantagem geral de bem-estar.

Nos 24 pares, a mediana da razão ligada/desligada foi 0,943 para o tempo e
0,999 para alocações por NPC-tick. Esse ensaio rodou mundos em paralelo,
estima NPC-ticks pelo total de vivos no início do dia e inclui os efeitos
de decisões que mudam o mundo. O custo variou por vila. Na seed 21, por
exemplo, as alocações por NPC-tick subiram de 1.165 para 1.537 enquanto a
população final passou de 99 para 109. A medida de escala acima controla
o tamanho inicial, o horizonte e a ordem das rodadas.
