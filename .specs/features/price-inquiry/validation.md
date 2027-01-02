# Verificação independente da investigação de preços (#1555)

**Veredito para o commit inicial** — FAIL.
**Intervalo revisado** — `81d8cc2c9..8d789f8f3`.
**Spec** — [investigação de preço em disputa](spec.md).
**Verificação** — agente independente da implementação. Numeração abaixo segue os critérios da spec.

## Critérios

| Critério | Resultado esperado e evidência | Resultado |
| --- | --- | --- |
| 1. Coexistência e limite | Dois relatos simultâneos de fontes distintas coexistem. `BiasTests.cs:220` usa `Assert.Equal(2, …Count(…))`. Em `BiasMechanic.cs:269`, a rejeição antes de examinar a disputa impede que um relato de uma hora atrás, ouvido em segundo lugar, coexistisse com o mais novo. Os testes novos usam o mesmo tick e não exercitam a capacidade sob saturação. | FAIL |
| 2. Primeira versão, conflito, custo e confiança | A primeira versão leva à banca distante (`BiasTests.cs:215`, `Assert.Same(t.Cheap, Goes(t))`). O conflito, a confiança e a fome alteram a banca nas combinações da teoria (`:226`, `Assert.Same(travels ? t.Cheap : t.Dear, Goes(t))`). O mesmo desacordo deixa de compensar com o custo alto (`:265`, mesma asserção). | PASS |
| 3. Mudança fora de vista | O preço sobe de 60 para 90 e a banca selecionada permanece a mesma antes de `SawPrice` (`BiasTests.cs:239–241`, `Assert.Same(travels ? t.Cheap : t.Dear, Goes(t))`). | PASS |
| 4. Observação e conversa | A observação deixa uma só cotação, de 90, e muda a escolha em casos com viagem (`BiasTests.cs:242–244`, `Assert.Single`, `Assert.Equal(90, observed.Price)`, `Assert.Same(t.Dear, Goes(t))`). A conversa transmite o novo valor à vizinha (`:245–246`, `Assert.True(TellPrice(...))` e `Assert.Contains(... p.Price > 60)`). | PASS |
| 5. Persistência | Após serializar e carregar, o ID da banca coincide com o esperado para as mesmas condições (`BiasTests.cs:228–232`, `Assert.Equal(..., BiasMechanic.MarketOf(...)!.Id)`). | PASS |
| 6. Custo e mundos | `lw1555-cost.log` mostra medianas de 1,022 e 1,010 µs por NPC por tick na vila de 1.000 NPCs, com 34.052 bytes/tick em ambos. `lw1555-affected` mostra 0 de 21 mundos alterados. A medição cobre uma vila padrão. | PASS |

Os testes dirigidos chamam a seleção, a observação e a conversa separadamente.
Falta evidência no diff de um cenário que execute a ação de compra até a observação
e verifique o tempo consumido na viagem. A prova de distância temporal também não
exercita a expiração independente das duas versões.

## Sensor de discriminação

Foram usadas duas mutações independentes em worktree temporária, com
`DOTNET_PROCESSOR_COUNT=4 bash scripts/test.sh --filter <filtro>`.
O filtro seleciona as teorias novas `BiasTests.A_disputed_price` e
`BiasTests.The_same_conflict`. Foram restaurados os arquivos da cópia temporária.

| Mutação | Resultado |
| --- | --- |
| M1 — trocar a média ponderada pela média simples em `BiasMechanic.cs:229` | Detectada. Saída 1, 2 falhas e 5 sucessos. Seeds 7 e 91 divergiram em `BiasTests.cs:226`. |
| M2 — remover a janela de um dia em `BiasMechanic.cs:309` | Sobreviveu. Saída 0, 7 sucessos. As observações conflitantes das duas teorias ocorrem no mesmo tick. |

O controle independente sem mutação executou `FullyQualifiedName~BiasTests`
e passou 33 testes. Logs em `%TEMP%/lw1555-verifier-{baseline,trust,recency}.log`.

## Gate e encaminhamento

- `lw1555-verify` registra `verify: OK`, com 14.055 testes passando, 3 pulados e
  zero falhas. O log resumido não identifica os três testes pulados.
- `lw1555-affected` registra 440 testes passando, um pulado e execução incompleta.
  `lw1555-company` registra a execução separada da classe omitida, com um sucesso.
- Verificar a coexistência quando a ordem de chegada difere da ordem das
  observações e a rejeição de uma segunda versão na fronteira de um dia.
- Para memória de relatos, cobrir ordem invertida, fronteira temporal, repetição
  da mesma fonte e expulsão com a capacidade saturada. O repositório não fornece
  `scripts/lessons.py`, então a lição fica registrada aqui.

## Revalidação da correção

**Veredito dos critérios** — PASS nos seis critérios dirigidos. O gate completo
da revisão corrigida ainda estava em execução ao fechar esta verificação.
A revisão testada aplica a `8d789f8f3` os blobs `6d27102a7` (motor) e
`47a6422c1` (teste). Os critérios 2 a 5 conservam a evidência acima.

- O cenário de 1 hora aceita o relato mais antigo recebido em segundo lugar.
  O de 24 horas rejeita a segunda versão. Ambos testam a repetição do relato e
  verificam a identidade e a ordem das fontes e os ticks das observações
  (`BiasTests.cs:282–288`, `Assert.Equal(conflicts, TellPrice(...))`,
  `Assert.False(TellPrice(...))` e `Assert.Equal(expected, sources)`).
- Alterar `WithinDay` de `<` para `<=` em `BiasMechanic.cs:315` produziu
  saída 1. O caso de 24 horas falhou em `BiasTests.cs:282`, com esperado
  `false` e obtido `true`. O caso de 1 hora passou.
- O controle limpo passou os nove casos dirigidos, com saída 0. Logs em
  `%TEMP%/lw1555-verifier-final-mutant.log` e `lw1555-verifier-final-control.log`.
- `lw1555-cost-final.log` registra 1,068 → 1,004 µs por NPC por tick e
  34.052 → 34.052 bytes/tick. O documento de domínio registra igualdade
  dos hashes e tamanhos nas seis medições.
- Permanecem oportunidades de cobertura para expulsão sob saturação,
  envelhecimento independente e compra completa com tempo de trajeto.
