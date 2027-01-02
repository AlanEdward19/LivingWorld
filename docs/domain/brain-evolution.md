# Cérebro em sandbox e custo dos NPCs (#1546)

## 1. Custo de preservar o mesmo mundo

A vila de escala com 500 NPCs (seed 42) terminou a amostra curta com 254 pessoas
com uma habilidade, 206 com duas e 40 sem habilidades. O conjunto imutável guarda
dois valores no próprio objeto e só aloca outro vetor para os níveis excedentes.
Continua aceitando ids abertos e aplicando ganhos em ordem, inclusive perdas e limites.

Os caches por thread de decisão e rotina guardavam o mundo, inclusive indiretamente
pelo cônjuge no plano diário. Agora comparam uma chave local por instância e consultam
o cônjuge pelo id. O teste WorldLifetimeTests descarta a vila após um dia e verifica
uma referência fraca sem trocar de thread. Antes falhava e agora passa.

- Rode `LW_MEASURE_SCALE_ONLY=1 LW_MEASURE_POP=500 bash scripts/compare-simulation-cost.sh ../LivingWorld` com a base em outro checkout.
- Três pares contra f72d89985 no Windows. Medianas de 1,211 para 1,137 µs por NPC-tick
  e de 21.701 para 21.166 bytes alocados por tick. O tempo variou de 1,062 a 2,259 µs
  na base. O hash foi idêntico nos seis casos, com 15.042 bytes de snapshot por vivo.
- Essas medidas não estimam RAM residente. O teste de coleta cobre uma vila descartada.
- ZIP local Windows com o editor 4.7 em LW_PACKAGE_RUNTIME, mesmos 420 arquivos
  e CRCs, de 163.928.214 para 163.466.623 bytes com DEFLATE 9. A compressão
  custa tempo de empacotamento. O tamanho de release depende do template oficial.

## 2. Seleção de parâmetros e aprendizagem social

Rode `bash scripts/evolve-brain.sh 360 16 10 101` para treinar por 16 gerações.
Cada avaliação começa com uma vila nova por 360 dias. As seeds 101–110 são de
treino e 111–120 ficam reservadas até o fim. Guarde o relatório antes de repetir.

```bash
cp artifacts/brain-evolution.json artifacts/primeiro.json
LW_EVOLVE_FROM=artifacts/primeiro.json bash scripts/evolve-brain.sh 360 32 16 301
```

O candidato aprovado anterior disputa com o padrão. Use intervalos inéditos.
O script detecta sobreposição com o relatório imediatamente anterior. Cada geração
cruza dois pais e cria três filhos, alterando a taxa de aprendizado, a janela da
expectativa, a influência dos cuidadores, o piso adulto e a revisão adaptativa.
Após três gerações sem avanço, um dos filhos explora variações maiores, até 4×.
O sandbox reutiliza avaliações iguais. Só os parâmetros passam entre gerações.

A pontuação soma as quatro necessidades e o humor deslocado para 0 a 200 ao fim
de cada dia da coorte inicial. Mortos deixam de somar. É uma hipótese de bem-estar
que privilegia sobrevivência e satisfação. Nenhuma ação específica recebe prêmio.
Para sugerir um bloco `Rules.Brain`, exigimos ganho total no treino e na validação,
vitória na maioria das vilas reservadas, nenhum par com menos sobreviventes e
erro absoluto médio de previsão igual ou menor nas ações já conhecidas.
O arquivo `artifacts/brain-evolution.json` registra a curva, as amostras e a sugestão.
O jogo não a aplica automaticamente. Veja [resultados e limites](npc-autonomy.md).

## Revisão após surpresa

Com `"AdaptiveExpectations": true`, o NPC revisa a previsão mais depressa quando
o erro supera a magnitude esperada. A escala mínima é MeanStep. O multiplicador
é limitado por 4 e pela janela. O reforço dos motivos usa o erro original.
A primeira experiência segue a regra do cenário. O padrão mantém a opção desligada.

## Ativar o ensino em casa

No bloco `Rules.Brain` do cenário, use `"LearnFromCaregivers": true`. A opção exige
o cérebro, o ensino de habilidades e a criação ativos. Desligada por padrão, é
omitida ao salvar. Ligada, continua ativa depois de salvar e reabrir o mundo.

Na rotina diária de ensino, crianças acordadas em casa podem formar uma expectativa
para a atividade atual dos adultos da casa presentes. A média ignora desconhecimento,
preserva expectativas anteriores e permite que o próprio resultado depois contrarie
o ensinamento. A presença é uma aproximação da comunicação entre os dois.
O ensaio inicial (#1546) usou essa opção na seed 44. Em 360 dias houve
32 expectativas novas e empate na pontuação, por isso a ativação segue opcional.

Com `LW_AFTER_ENV=LW_MEASURE_BRAIN=caregivers` contra a mesma base e três pares
por população, os tempos medianos em µs/NPC-tick foram de 1,094 para 1,111
com 500 (+1,6%) e de 1,080 para 1,102 com 1.000 (+2,0%). Ambos dentro dos 3%
do comparador. As alocações por tick caíram de 21.701 para 21.167 e de 35.390
para 34.350 bytes. O teto de 1.000 no teste de custo com JIT sem camadas
e opção desligada caiu de 16.831,1 para 15.810,2 bytes por tick.
