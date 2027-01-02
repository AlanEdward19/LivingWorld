# Verificação independente das maquetes de carga (#1556)

## Contraprova do patch de correção

- **PASS na verificação focalizada e no sensor M2.** A validação final da revisão depende do novo gate e da medição.
- Escopo do sensor. Base `a249573ed` com patch congelado de `InventionLedger.cs`, `TransportModels.cs` e `TransportModelWorldTests.cs` (SHA-256 `69f054a0b865e1be663d0e6700472b263c7ea734d4af985209dc7ee3997123cf`). A documentação e o coletor do novo relatório ficaram fora da execução focalizada.
- A abertura usa a força e a capacidade física do inventor na estimativa dos dois veículos (`TransportModels.cs:42–50`). A capacidade de levar a pé segue o limite do cenário usado pela compra em `InventionMarket.cs:36,105`.
- `TransportModelWorldTests.cs:117–142` verifica a recusa da maquete sem insumo, depois abre com insumo, confere o débito e mede capacidade maior do que a sonda de referência. A revisão posterior do fixture fixa a força antes de ambas as tentativas para isolar o estoque. Essa revisão não faz parte do patch congelado.
- `TransportModelWorldTests.cs:67–87` confirma autoria e casa no registro, vínculo entre abertura, conclusão e protótipo, e contagem do adiamento a pé. `146–178` parte de uma compra cortada, passa pela busca normal com até oito seeds e verifica que o controle produz o líder da maquete. A mudança da escolha na conclusão é exercitada separadamente com entradas controladas em `74–87`.
- Comando focalizado repetido de forma independente com `DOTNET_PROCESSOR_COUNT=4` e o mesmo filtro do primeiro ensaio. Resultado de referência 12 aprovados, 0 falhas, 0 pulados.
- Sensor M2 sobre a correção. Detectado. Trocar `ReferenceEquals(best, leadingHaul)` por `ReferenceEquals(best, alternateHaul)` em `CarryInvention.cs:181` fez falhar apenas `A_cut_purchase_can_lead_to_a_model_through_the_real_invention_search`. O teste registrou que nenhum dos oito inventores abriu a maquete. 11 aprovados, 1 falha, 0 pulados.
- O gate final, o custo e os resultados multiseed desta revisão dependem de novas execuções. Os resultados abaixo pertencem ao diff anterior.

---

## Histórico do diff inicial

- Data 2027-01-02. Diff `091a87e83..a249573ed`.
- Escopo [especificação](spec.md) e [resultados publicados](../../../docs/domain/invention-models.md).
- Veredito **FAIL** para o diff auditado. A previsão ignora a força individual e há lacunas na cobertura da abertura natural, da comparação pareada e da escassez.

## Critérios de aceite

| Critério | Evidência | Resultado |
| --- | --- | --- |
| 1. Maquete surge da invenção normal com desenho gerado | `CarryInvention.cs:156–184` gera variantes e tenta abrir a maquete. `TransportModelReport.cs:28–30` verifica cenário sem desenhos e sem maquetes. O relatório encontrou conclusões nas seeds 4, 14, 21 e 28. `TransportModelWorldTests.cs:39–45` injeta a prova e abre a bancada diretamente. | Observado em execução. Falta uma asserção de regressão para a abertura natural. |
| 2. Mesmos desenhos podem gerar outra escolha e os passos são limitados | `TripModelTests.cs:14–15,24–25,34–36,54–57` confere contagem, saldo, custo e preferência. `TransportModelWorldTests.cs:67–80` confere o efeito da previsão sobre o desenho ou o adiamento. O controle com a opção desligada não verifica a escolha para a mesma sequência. | Parcial. Limite e consumo passam. |
| 3. Materiais, interrupção, autoria e causalidade | `TransportModelWorldTests.cs:44–46,58–59,78–80,104–106` confere débito, bancada fechada, vínculo conclusão → protótipo e descarte. `TransportModels.cs:63–67` barra material insuficiente. `PrototypeBench.cs:162,295–297,370–373` registra o inventor no payload e vincula a abertura à conclusão. | Parcial. Sem asserção da escassez ao abrir, do autor dos eventos ou do vínculo abertura → conclusão. |
| 4. Replay e save preservam a escolha, e abandono descarta | `TransportModelWorldTests.cs:48–82` retoma a mesma bancada após ler o snapshot, demonstra a escolha e compara o hash canônico. `104–106` verifica que a bancada desaparece sem item e registra `largou`. | PASS no ciclo ensaiado. |
| 5. Repetir seeds e medir CPU, alocações e hash com a opção ligada e desligada | Dois lotes pareados somam 36 seeds de 15 anos. As condições, resultados e limitações estão em `docs/domain/invention-models.md`. Registros de escala incluem CPU, alocações e hashes por execução. | PASS para observação e custo. |
| Entrada exigida no comportamento. Força individual | `TransportModels.cs:41,64` usa `FootCarryKg` de `InventionRules` para a capacidade a pé e para estimar a carga. `PrototypeBench.cs:246` usa força para o ritmo de trabalho, fora da previsão de viagens. | FAIL. A previsão a pé fica igual para NPCs de forças diferentes com as demais entradas iguais. |

## Gate e sensor de mutação

- Execução independente do `bash scripts/test.sh --filter 'FullyQualifiedName~TripModelTests|FullyQualifiedName~TransportModelWorldTests'` com `DOTNET_PROCESSOR_COUNT=4` em worktree descartável. 10 passaram e 0 falharam.
- `lw1556-verify` registrou `verify: OK`, lint verde e 14.519 testes Unit aprovados, 0 falhas, 3 pulados preexistentes de registro e medição manual. O log é do modo padrão de `verify.sh`, que executa lint e Unit.
- `lw1556-affected` registrou 809 testes aprovados e 21 hashes preservados contra `091a87e83`.
- O diff acrescenta as duas classes de testes e preserva os testes preexistentes. A previsão é consumida pela bancada real ou pelo adiamento, e nenhum RNG novo foi introduzido.

| Mutação | Resultado |
| --- | --- |
| M1. `TripModel.cs:8`, reduzir o limite de 8 para 7 | Detectada por `TripModelTests.cs:34,54`. Dois testes falharam com 7 viagens onde se esperavam 8. |
| M2. `CarryInvention.cs:181`, trocar o desenho líder pela alternativa no gatilho de abertura | Sobreviveu. Os 10 testes passaram mesmo com o fluxo normal incapaz de abrir uma maquete. |

## Observações e custo

- Seeds 13–36, 15 anos. `artifacts/transport-models.json` confirma nove conclusões nas seeds 14, 21 e 28 (1, 1 e 7), com três escolhas alteradas na 28. Na seed 28, foram 700 viagens com a opção ligada e 96 desligada. No conjunto foram 1.307 ↔ 1.710 viagens e 6 ↔ 9 veículos (ligada ↔ desligada).
- Nas seeds 1–12, o JSON no diretório temporário confirma uma conclusão e uma escolha alterada na seed 4, com 0 ↔ 3 veículos inventados e 0 ↔ 129 viagens. O JSON agrega mudanças de escolha e não distingue troca de desenho de adiamento. O piloto de oito seeds em 10 anos confirma zero conclusões. O horizonte diferente limita a comparação do piloto com o segundo ensaio.
- Nos 24 pares inéditos, recalculei a mediana das razões ligada/desligada. Duração de relógio de 0,942627 e alocação de 0,998797 por NPC-tick estimado sob execução concorrente. Na seed 21, 1.165 → 1.537 bytes por NPC-tick e 99 → 109 vivos ao ligar. Esses valores não atribuem o custo ao mecanismo em isolamento.
- Na escala de 1.000 NPCs por 30 dias, a mediana da duração foi 0,997 → 0,995 µs/NPC-tick contra a base com a opção desligada e 1,009 → 1,014 µs/NPC-tick ao ligar na mesma árvore com carga física. Alocações de 34.056 e 34.561 bytes/tick constantes em cada comparação. A CPU de processo nos registros individuais teve medianas de 1,584 → 1,541 e 1,606 → 1,584 µs/NPC-tick, respectivamente. Os seis hashes coincidem contra a base desligada. Ao alternar a opção, o hash inclui a mudança de configuração.
- `lw1556-fps` em `stress:500` mediu mediana de 144,8 → 145,6 FPS (+0,6%), p1 de 27,7 → 31,2 FPS e 259 chamadas de desenho. Um dos três pares caiu, e o script concluiu dentro da tolerância.

## Lacunas a corrigir

1. Usar a capacidade individual em função da força ao estimar o transporte a pé. Cobrir dois NPCs que difiram em força com a mesma situação de carga.
2. Exercitar a tentativa normal com os mesmos candidatos nos dois braços e verificar a previsão, o veículo escolhido e a abertura da maquete com a opção ligada.
3. Testar a recusa por falta de material nesse mesmo fluxo e verificar o autor e os dois vínculos da cadeia de eventos.
