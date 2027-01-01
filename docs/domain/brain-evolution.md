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

Rode `bash scripts/evolve-brain.sh 360 5` para cinco gerações avaliadas por 360 dias.
O arquivo `artifacts/brain-evolution.json` traz o candidato e o bloco `Rules.Brain`
para mesclar às regras de um novo cenário. O jogo não lê o relatório automaticamente.

O cérebro existente já ajusta o peso de cada motivo pela surpresa da ação concluída.
Necessidades, humor, sustento, idade e convivência entram nesse processo. O sandbox
cruza dois pais e cria três descendentes por rodada, com mutação semeada de taxa de
aprendizado, janela de expectativa, influência dos cuidadores e taxa mínima adulta.
Reutiliza avaliações iguais e preserva o vencedor em caso de empate. Cada avaliação
começa numa vila nova. Transfere parâmetros de aprendizado, sem copiar memórias.

A pontuação soma as quatro necessidades e o humor deslocado para 0 a 200 ao fim
de cada dia da coorte inicial. Mortos deixam de somar. É uma hipótese de bem-estar
que privilegia sobrevivência e satisfação. Não mede realismo ou diversidade cultural.
Nenhuma ação específica recebe prêmio. Seleção nas seeds 42 e 43, validação na 44.
Só há troca do bloco sugerido quando ambas as comparações melhoram estritamente.

No ensaio de 360 dias o treino passou de 27.751.573 para 27.842.302 e a validação
empatou em 14.383.281. O bloco recomendado permaneceu o original. Uma única seed
reservada não dá evidência suficiente para generalizar ou ajustar o padrão do jogo.

## Ativar o ensino em casa

No bloco `Rules.Brain` do cenário, use `"LearnFromCaregivers": true`. A opção exige
o cérebro, o ensino de habilidades e a criação ativos. Desligada por padrão, é
omitida ao salvar. Ligada, continua ativa depois de salvar e reabrir o mundo.

Na rotina diária de ensino, crianças acordadas em casa podem formar uma expectativa
para a atividade atual dos adultos da casa presentes. A média ignora desconhecimento,
preserva expectativas anteriores e permite que o próprio resultado depois contrarie
o ensinamento. A presença é uma aproximação da comunicação entre os dois.
O braço separado do sandbox usa essa mesma opção na seed 44. Em 360 dias houve
32 expectativas novas e empate na pontuação, por isso a ativação segue opcional.

Com `LW_AFTER_ENV=LW_MEASURE_BRAIN=caregivers` contra a mesma base e três pares
por população, os tempos medianos em µs/NPC-tick foram de 1,094 para 1,111
com 500 (+1,6%) e de 1,080 para 1,102 com 1.000 (+2,0%). Ambos dentro dos 3%
do comparador. As alocações por tick caíram de 21.701 para 21.167 e de 35.390
para 34.350 bytes. O teto de 1.000 no teste de custo com JIT sem camadas
e opção desligada caiu de 16.831,1 para 15.810,2 bytes por tick.
