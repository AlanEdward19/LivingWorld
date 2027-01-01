# Validação independente de autonomia dos NPCs (#1554)

Em 2027-01-01, revisão de `781aeae30..1c4798da5` por agente independente.
Critérios da issue e de `docs/domain/{brain-evolution,npc-autonomy}.md`.
**PASS para o experimento opcional. Manter a política padrão.**

## Evidências por critério

- Aprendizagem individual — `AdaptiveExpectationTests.cs:31–40,53–57`.
  `Assert.Equal(adaptive, Updated(true))` exige ±16 após reversão de ±32,
  contra ±28 no controle. A previsão permanece positiva após uma perda
  e muda de sinal após perdas repetidas, junto com o ganho do motivo.
- Memória e compatibilidade — `AdaptiveExpectationTests.cs:64–76,90–91`.
  A chave ausente no padrão reaparece quando ativa. `Assert.Null(copy.ForecastProbe)`
  e igualdade dos hashes após outras 72 horas verificam a retomada.
  Os 65.536 valores de participação preservam bits e peso decodificado.
  `SkillSetTests.cs:17–22` exige níveis máximos de 20, 17 e 22 nas três versões.
- Inovação — `AutonomyReport.cs:36–39` exige `Assert.Empty(world.Invention!.Designs)`
  e `Assert.Null(world.Trades)`. Recontagem de `artifacts/autonomy.json` em 16 vilas
  por 15 anos encontrou 51 invenções de transporte manual, 17 de veículos de carga,
  21.212 viagens, 534 pessoas com a habilidade e 283 praticantes.
  São observações agregadas. Não houve fundação ou linhagem nova registrada.
- Generalização — `BrainEvolutionReport.cs:134,158–162,191–194` exige ganhos
  nas duas amostras, maioria estrita, pares válidos, sobrevivência preservada
  e erro sem aumento. `Assert.Throws<ArgumentException>` cobre seeds repetidas.
  Recalculei as métricas por seed e o erro ponderado nos dois relatórios.
  O vencedor do piloto venceu 7/10 e depois 7/16. O vencedor do novo treino
  perdeu sobreviventes nas seeds 324 e 332. O segundo relatório rejeitou a troca.
  Só a revisão adaptativa venceu 3/10 e 12/16, com menos sobreviventes na seed 117.
  O erro subiu de 25,481 para 26,048 e de 25,163 para 25,360.
- Custo — `desempenho-por-pr-4.md:44–45` e registros locais de três pares.
  Com 1.000 NPCs, 0,934 → 0,911 µs/NPC-tick e 34.350 → 33.955 bytes/tick.
  Com revisão, 0,928 → 0,924 e 34.350 → 33.933. Em stress:500, 214,4 → 210,2 FPS
  (−2,0%, dentro de 3%). Alocação por tick não mede memória residente.

## Sensor e verificações

- Em worktree separado, limitei a 1 o fator em `BrainMechanic.cs:176`.
  Rodei `DOTNET_PROCESSOR_COUNT=4 bash scripts/test.sh --filter AdaptiveExpectationTests`.
  Mutação detectada em ambas as reversões, com ±28 em lugar de ±16 na linha 40.
  Houve 2 falhas em 7 casos. Após restaurar o código, 7/7 passaram com saída 0.
- Logs fornecidos — `lw1554-v2` termina em `verify: OK`, 13.886 passaram,
  zero falhas e três ignorados. O resumo não identifica os motivos dos três.
  `lw1554-aff` reprovou por seleção incompleta, com 0/21 mundos alterados.
  As sete classes rodadas separadamente passaram em 21 casos (`lw1554-seven`).
  O recorte de integração passou em dois casos (`lw1554-city`).
- Limites — os totais de inovação são observacionais, sem asserção de mínimo.
  Os relatórios não isolam uma causa para as invenções nem demonstram melhora
  geral de inteligência ou retenção indefinida. A opção continua experimental.
