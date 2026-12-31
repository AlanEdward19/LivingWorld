# Cliente Godot: viajar no tempo (#695)

> Parte do [README](../README.md). O motor: [linhas do tempo](../../../docs/domain/timelines.md).

## Para quem joga

1. Em **Novo mundo**, no resumo, marque **Linhas do tempo** (ou escolha o pacote **Fio das Horas**, que também traz gente que nasce com o
   poder de voltar). Sem isso, o jogo é o de sempre e nada aparece.
2. **Pelo meio** (#1453): use o poder que volta no tempo (**segure a tecla dos poderes e escolha**), ou **E → Concentrar-se em …** com o objeto nas
   mãos; **Tab** › Viajar no tempo e a pausa abrem a mesma escolha para quem tem um poder assim. O tempo para e a tela mostra três passos: **quando**
   (atalhos como *Ontem* e *O dia em que você nasceu*, ou a linha do tempo), **o risco e o preço** e **ir**. Na primeira vez, três frases explicam.
   Num mundo com um dia só, a tela diz isso e o que fazer (durma: amanhã haverá mais um).
3. **Um toque basta** em *Ir*: a janela some e o corpo se concentra no mundo. O anel em volta dele enche por etapas, com a chance de agora, quem reage
   e a tecla que desiste, com o que isso custa. Nada precisa ser segurado: são uns 14 s, e o motor não pede tecla apertada.
4. **Esc desiste** e devolve o corpo na hora. Andar também, enquanto ele só se concentra; com o caminho a abrir-se já custa saúde, e uma tecla esbarrada
   não pode cobrar. Depois que se atravessa já não há volta.
5. **A travessia** não tem tela de texto: gente e carros andam para trás, o sol e a lua correm e o que ainda não fora construído se desfaz em volta do
   corpo; depois ele caminha (ou corre, se tem poder de correr) pelo tempo enquanto o outro mundo é montado. Para a frente, tudo ao contrário. Espaço pula.
6. Do outro lado uma linha diz que dia é, o que mudou e como se volta, e some. Se ele não sabe a data, o relógio diz **Que dia é hoje?** até ele ler um
   jornal, conversar ou viver um dia ali. Sem poder que viaje, o menu abre o diário: o que ele sabe de cada lugar no tempo, e de lá não se vai.
7. **Colisão** (#691): outro mundo cresce no céu, e um aviso diz cada etapa. **Quem joga rasga e costura no mundo**: com o poder (a tecla dos poderes)
   ou com o que leva nas mãos (**E → Rasgar a fronteira com … / Fechar a fenda com …**). Se o mundo acaba, a passagem cobre a troca e o jogo segue no refúgio.

## Para quem administra o mundo

Sem conduzir ninguém, **F8 → Linhas do tempo** (ou **Tab** › Tempo) abre a tela inteira: qualquer dia gravado, sem custo e sem risco, com pergunta e nome para a linha
nova (sem nome, ela se chama «Isgard, 1ª mudança», contando da primeira); a árvore das linhas, a comparação no último dia que as duas viveram, **Ir para esta linha** e **Apagar esta linha**. Chega olhando para o mesmo lugar.
A aba **Colisão** mostra etapas, prazo, causa e desfecho provável (uma faixa sob a barra conta os dias), e tem **Fazer colidir** e **Fechar a fenda de vez**.

## Peças (`Scenes/multiverse/`)

| Arquivo | O que faz |
| --- | --- |
| `multiverse_gate.gd` | a porta: abre, manda, acompanha, chega ou fica. Com a tela fechada não há `_process`; a colisão ela ouve do céu (`incursion_sky.gd`), que já pergunta ao motor |
| `multiverse_data.gd` | as rotas `/multiverse/*`; a prévia de um instante fica guardada (o passado não muda) |
| `time_screen.gd`, `timeline_ruler.gd`, `risk_bar.gd` | a tela, a régua e as quatro chances |
| `means_screen.gd`, `cost_icon.gd`, `diary_screen.gd` | a escolha de quem joga, pelo meio que tem (#1167, #1453), o desenho de cada preço, e o diário |
| `crossing_stage.gd`, `passage_ring.gd` | o preparo e a chegada: corpo, luz, câmera, som, e o anel com risco e etapa. Só existe enquanto acontece; `GET /multiverse/crossing` a cada 0,25 s |
| `lines_panel.gd`, `line_tree.gd` | a aba das linhas: a árvore, a comparação (`GET /multiverse/diff`) e as ações |
| `incursion_panel.gd`, `incursion_track.gd`, `incursion_text.gd` | a aba da colisão: as etapas, a causa, o desfecho provável e os botões de quem administra (`/multiverse/incursions`); só existe se o servidor conhece a rota |
| `portal_door.gd` | a passagem na rua: desenho da #692, lugar alcançável a pé; só existe (e só tem `_process`) enquanto aberta |
| `multiverse_text.gd` | as frases (tempo, custo, gente), puras e testadas |
| `portals_open.gd` | os portais abertos que o corpo vê, onde o motor os põe; ouve o motor enquanto há algum e percebe quando ele passa |
| `world_rewind.gd` | o mundo de onde se sai a correr no tempo, pelo tempo que for preciso: troca o relógio que o desenho lê, prende o céu e desfaz os prédios de `unbuilt`; à noite veste a estação e o tempo de lá; `settle` para na hora de lá; `restore` devolve tudo |
| `two_worlds.gd` | a troca: o App de cá segue à vista enquanto o de lá é montado escondido; depois um dá lugar ao outro e o antigo sai aos poucos |
| `passage.gd`, `passage.gdshader`, `passage_sound.gd` | a travessia: mora no `Boot`, acima dos dois mundos: a cor, as barras de cinema, a espera e a última imagem do mundo de cá; som por síntese, numa tarefa |
| `arrival_line.gd` | a linha da chegada (`greet`) |
| `dismantle.gd` | tira o mundo antigo em fatias (3 ms por quadro), já fora da vista |

**A travessia**: `travel` põe o mundo a correr → `POST /multiverse/jump` ou `/enter` → (simulação longa: `GET /multiverse/jobs/{id}`) →
`app.crossed` → o `Boot` monta o App novo escondido e espera `app.on_stage()` (3 s ao menos; `Espaço` pula) → `two_worlds.turn()` → `passage.clear()`. Recusa ou desistência
põe o mundo de antes no lugar, com o motivo num aviso; 10 s sem ouvir o servidor, também (e resposta perdida não perde a chegada). O cliente não calcula chance, custo nem chegada: só repassa o que o motor diz.

**A passagem de quem joga**: `begin` cria a cena → `POST` com `powerId` (`preparing`) → o motor conta as etapas → com `Portal` no dado, o corpo fica livre e o portal espera por ele no mundo (`portals`) → em `pass`, o mundo corre (`film`) → quando
`universeId` muda, `app.crossed` → o corpo cai quando o lugar aparece (`land`), e o motor fica parado até aí. Tremor, clarão e câmera seguem as Opções.

Sem `Portal` no dado, a passagem procura lugar uma vez, ao abrir (`passage_glow.spot`): 2,2 m à frente; com parede ou barranco, mais perto ou para outro lado; num corredor, menor.
A prévia traz o preço da travessia **inteira** no corpo e a chance de morrer (`price`, #1158), e o pedido leva o risco lido: se subiu, o motor recusa.
Com o tempo parado a barra para e diz isso. Quem está perto vê, ouve ou sente a passagem dos outros (`passage_watch.gd`), com a mesma luz.

**Rotas que nasceram para esta tela**: `GET /multiverse/preview?toMs=|universeId=&playerId=` (quem se acha lá, custo e chances; não
grava nada; `full` diz que já não cabe outra linha; `unbuilt`, os prédios que ainda não existiam) e `asPlayer` em `jump`/`enter` (o criador vai com o meio do próprio corpo: paga e arrisca).

## Capturas e medida (`--steps`)

`mvmeans[:object]` (abre a escolha do poder, ou do objeto) · `mvnext` (o passo seguinte) · `mvto:N` (o N-ésimo lugar que conhece) · `mvhold[:segundos]` (vai até chegar, ou até o portal abrir, ou desiste antes; mede como o `mvgo`) · `mvcross[:rótulo]` (anda até o portal, entra e mede) · `mvdiary` · `mvplace:wall|slope` (leva o corpo à parede mais perto, ou à ladeira mais forte, e diz a que distância a passagem se abriria) · `mvother:poder` (a passagem de quem está perto) · `mvopen` · `mvpick:N` (instante; negativo conta do fim) · `mvfact:N` · `mvask` · `mvhome` · `mvback` · `mvclose` · `mvinfo` ·
`mvphoto:pasta` (a próxima travessia grava uma foto por etapa; estraga a medida) · `mvcancel` (a próxima desiste assim que der) · `mvgo[:rótulo]` (atravessa, imprime os piores quadros
com a etapa e a memória, e segue o roteiro no mundo de chegada) · `mvname:nome` · `mvtab:0|1` · `mvline:N` · `mvpin` · `mventer` ·
`mvdelete` · `mvyes` · `mvdoor` (abre na rua) · `mvwalk[:rótulo]` (abre na rua, anda até lá e mede como o `mvgo`) · `mvcollide[:N]` · `mvmend` · `mvswept[:rótulo]` (espera o mundo acabar e mede). No menu: `timelines` marca a opção.

```bash
bash scripts/godot-dev.sh --path client/godot -- --steps "menu;new;period:vila-pequena;pack:fio-das-horas;step:4;createplay;wait:5;mvopen;mvinfo;quit"
```

**O que segura o quadro**: o mundo antigo sai em fatias (`dismantle.gd`); gente e prédios que chegam no primeiro delta entram pelas filas
que já existiam (`npc_renderer._be_born`, `building_renderer.redraw`), não dentro do delta. Fio principal, sem placa (`--headless`), vila
com 40 pessoas, pior quadro de cada travessia: antes até 173 ms; depois 46 a 80 ms (média 7 ms). Com placa: a medir com `mvgo`.
