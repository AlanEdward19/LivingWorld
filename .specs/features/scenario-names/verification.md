# Verificação independente: nomes do cenário (issue #732)

**Veredito: PASS do código** em `24772de3` (commit local); **CI pendente**: `verify.sh`, integração inteira e cliente inteiro rodam ao publicar.
Histórico: `099853f9` FAIL pelo F1; `4c9546a1` PASS. Cópia isolada; o verificador não escreveu o código. Cada rodada confere só o que mudou.

## Terceira rodada (`4c9546a1` → `24772de3`)

| Correção | Resultado | Prova e mutações |
|---|---|---|
| 1. Universo próprio guarda os nomes | PASS | `A_universe_of_its_own…` cria, entra e lê `/world/info`. Morrem: criar sem `names` (A1) e cache que ignora o mundo (W1, antes viva) |
| 2. `CatalogName` | PASS | 7/7. Morrem: tirar a checagem de descritor, ofício, feminino ou habilidade; limite 59 ou 61; sem controle; sem U+2028 |
| 3. Volta ao lugar puro no assistente | PASS | `test_world_names_732` 5, `test_menu_packs_106` 13. Morrem: sem a volta, volta com o mesmo pacote, sem o `return`, ignorar o pacote à mão |
| 4. Bloco binário anterior ao campo | PASS | mesmo hash gravado e sem nomes. Morre: inventar nomes quando o campo falta (D1) |

- **Outros caminhos da API que criam mundo do jogo**: nenhum sem `names`. A prévia e `POST /worlds/start` montam um mundo e o descartam; o mundo
  inicial do servidor vem do código, sem cenário. Fora da API, só sensores de linha de comando.
- **Sobrevivem** (não reprovam): universo próprio comparado com período vazio (A2: guardaria todos os nomes, não só a diferença); cache que ignora
  a troca de período (W3); resposta atrasada (K9); limpar o texto ou o `wardrobe` numa recusa; pacote recusado mantém os nomes do pacote anterior.
- **Gates por filtro, build limpo**: `DeclaredNames` 10/10, `Multiverse` 92/92 (integração, saída 0). As de `CatalogName` rodaram no build das mutações desligadas.
- **Observação**: período já cadastrado por um operador com nome acima de 60 caracteres ou com quebra de linha deixa de validar: o catálogo dá 400
  e o mundo dele abre sem os nomes do período. Por leitura de `PresentationNameResolver.Load`; os períodos e pacotes prontos cabem.

## Segunda rodada (`099853f9` → `4c9546a1`)

- **F1 corrigido.** Antes: trocar para um lugar que recusa o pacote marcado à mão deixava "Carregando…" para sempre e os ofícios do lugar
  anterior. Agora `select_period` (`new_world_wizard.gd:331`) relê o catálogo do lugar sem o pacote. Minha sonda da primeira rodada, igual, dá
  `Ofícios deste lugar: Oleiro` no lugar de `Carregando…`; com recusa nas duas leituras, o texto fica vazio, como na `main`.
- **Teste novo** `test_a_pack_refused_by_the_new_place_leaves_the_names_of_that_place`. Mutações que ele derruba: tirar a segunda leitura,
  devolver sempre `true`, repetir com o mesmo pacote, ignorar o pacote à mão (K10, que antes sobrevivia).
- **Junção com a `main`** (`b0ecfdd2`): as linhas da entrega em `src/`, `docs/` e `tests/contracts/` são as mesmas da primeira rodada. No
  assistente, a época do fundo 3D (`wardrobe`) da `main` foi mantida; em `WorldCreation.cs`, o 409 da #690 também.
- **Cliente, por filtro, saída 0**: `test_world_names_732` 4, `test_menu_packs_106` 13, `test_menu_wizard_539` 10, `test_menu_backdrop_575` 33.
- **Rotas (R1 a R12)**: `Every_screen_asks_for_the_names_of_the_world…` lê o texto do código e proíbe `.For(…PeriodId)`. Conferi que a expressão casa
  as três formas que usei nas mutações; não rodei o teste.
- **Sobrevivem agora, no cliente** (não reprovam): resposta atrasada (K9); texto apagado ao marcar pacote recusado (K13); `wardrobe` trocado por
  uma recusa; segunda leitura mesmo sem pacote à mão (só um pedido a mais).

## Critérios

| # | Critério | Resultado | Evidência |
|---|---|---|---|
| I1/P1 | Ofício, habilidade, tipo de local e recurso do pacote na ficha, no criador e na linha do tempo | PASS (Novo mundo: F1 corrigido) | `DeclaredNamesTests` (6/6), `test_world_names_732.gd` (3/3); sonda: `/npcs` e o escopo de cidade dizem "Faroleiro" e "Casa do Faroleiro" |
| I2/P2 | O mesmo direto no cenário, com ou sem período | PASS | os casos `false` do mesmo teste |
| I3/P3 | Sem diferença: snapshot e hash de antes, mesma instância de nomes | PASS | `A_world_that_says_what_its_period_says…`; mutação D3 morre; o hash igual só foi medido no ofício trocado; as linhas de base ficam para o CI |
| P4 | Reaberto sem o pacote mantém os nomes; salvo antigo abre | PASS | sonda: criar, abrir outros mundos, apagar o pacote, `POST /worlds/{id}/load`: `names` igual e ficha "Faroleira"; o campo ausente vira nulo |
| P5 | O nome trocado vale, e o feminino acompanha | PASS | `A_renamed_trade_wins…`; D2 e D6 morrem |
| P6 | Pacote desconhecido dá 400; sem `packs`, a resposta de hoje | PASS | `The_period_catalog_shows…` |
| - | Colisão de ids entre pacotes | PASS | catálogo e criação dão 400: "91 já existe (do pacote 'aa')" |
| - | Nome ausente | PASS (leitura) | "ofício nº 91", "habilidade 41", "Oficina" |
| - | Nada no tick | PASS (leitura) | motor não lê `DeclaredNames`; a API resolve uma vez por quadro, com cache por instância |
| - | Contratos | PASS (leitura; `ApiContractTests` fica para o CI) | `openapi.v2.json` ganha `packs`; `shape.world-info.json` ganha `names?`; só acréscimo |

A linha do tempo só escreve nome de tipo de prédio; ofício e local aparecem na ficha aberta por ela e na biografia.

## Mutações (primeira rodada)

Servidor: 31 (30 por chave de ambiente num só build, mais uma à parte), com `DeclaredNamesTests`; cliente: 14.

- **Mortas**: origens do criador, `GET /npcs/{id}`, `/entities`, `names` do `/world/info`, feminino, só a diferença, precedência, recurso,
  habilidade, comparação com o período, reidratação, `Volatile` (morre em `WorldSnapshotTests`); no cliente, 9 de 14.
- **Sobreviventes, rota volta a ler só o período**: biografia (R1), diretório `/npcs` (R2), corpo do jogador (R4), metas (R5), amostras do
  criador (R6), materializar (R8), escopo por subscribe/SSE/WS (R9 a R11), delta do tick (R12).
- **Sobreviventes, dados**: só o feminino muda (D1); prédio (D4, O1) e povo (D5, O3) no servidor; recurso por cima do período (O2); cache que
  ignora a troca de mundo (W1); habilidade repetida no cenário (P1: sem o `DistinctBy`, criar esse mundo deve lançar; com ele, a sonda criou, 200); `?packs=` vazio num
  período que traz pacotes (C1).
- **Sobreviventes, cliente**: povo (K8), resposta atrasada (K9), pacote à mão ao trocar de lugar (K10), catálogo recusado (K13), escape da vírgula
  (K14, equivalente na prática: o servidor aceita as duas formas).

## Gates (primeira rodada)

- `bash scripts/verify.sh`: **saída 0** (lint; Unit 7482 passaram, 0 falhas, 5 pulados), com o código limpo em `099853f9`.
- `DeclaredNamesTests` (integração): saída 0, 6/6, no build das mutações com todas desligadas (não no build limpo). `client-test.sh --filter` de `test_world_names_732` e `test_menu_packs_106`: saída 0.
- **Não rodados aqui**: `client-test.sh` inteiro, integração inteira e `world-baselines.sh` (a trava da máquina não abriu). O cliente fica pelo job
  `client` do PR e a integração, com as linhas de base, pelo job `integration`.

## Observações (não reprovam)

- O.1 Vale um teste para R6, R9/R12 e R1 (criador, mapa ao vivo, biografia) e para W1: o código está certo, mas nada o segura.
- O.2 Período que já traz o pacote: nada é guardado, por desenho (P3). Se esse pacote for do jogador e sumir da pasta, o mundo perde os nomes
  dele (a leitura cai no período sem o pacote; como na #812, antes deste PR).
- O.3 `"Name": ""` no cenário apaga o nome do ofício na tela, e o feminino fica o do período; antes valia o do período.
- O.4 A janela de "Carregando…" ao marcar pacote recusado durante a carga do lugar foi fechada na terceira rodada, com teste.
