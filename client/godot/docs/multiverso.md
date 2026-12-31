# Cliente Godot: viajar no tempo (#695)

> Parte do [README](../README.md). O motor: [linhas do tempo](../../../docs/domain/timelines.md).

## Para quem joga

1. Em **Novo mundo**, no resumo, marque **Linhas do tempo** (ou escolha o pacote **Fio das Horas**, que também traz gente que nasce com o
   poder de voltar). Sem isso, o jogo é o de sempre e nada aparece.
2. **Pelo meio**: use o poder que volta no tempo ou muda de linha (**segure a tecla dos poderes e escolha**), ou **E → Concentrar-se em …** com o objeto
   nas mãos. O tempo para e abre a régua com só o que esse meio alcança, e com só o que o personagem sabe da história; ou as linhas que ele conhece.
3. O custo, o risco e quanto dura cada etapa estão sempre à vista. **Segure** o botão, Enter ou a tecla dos poderes: a janela some e o corpo se concentra no
   mundo, sem pergunta. O risco é refeito a cada resposta do motor, com o que soltar agora faria e quem está reagindo em volta.
4. **Soltar desiste** e devolve o corpo na hora; o aviso diz o que isso custou. Depois que o mundo começa a se desfazer já não há volta.
5. Do outro lado ele cai e se levanta tonto. Se mudou de tempo, o relógio diz **Que dia é hoje?** até ele ler um jornal, conversar ou viver um dia ali.
6. **Tab** › Viajar no tempo e a pausa abrem o diário: o que ele sabe de cada linha. Dali não se vai a lugar nenhum.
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
| `means_screen.gd`, `diary_screen.gd` | a régua de quem joga, pelo meio que tem (#1167), e o diário |
| `crossing_stage.gd` | o preparo e a chegada: corpo, luz, câmera, som, risco e etapa. Só existe enquanto acontece; `GET /multiverse/crossing` a cada 0,25 s |
| `lines_panel.gd`, `line_tree.gd` | a aba das linhas: a árvore, a comparação (`GET /multiverse/diff`) e as ações |
| `incursion_panel.gd`, `incursion_track.gd`, `incursion_text.gd` | a aba da colisão: as etapas, a causa, o desfecho provável e os botões de quem administra (`/multiverse/incursions`); só existe se o servidor conhece a rota |
| `portal_door.gd` | a passagem na rua: desenho da #692, lugar alcançável a pé; só existe (e só tem `_process`) enquanto aberta |
| `multiverse_text.gd` | as frases (tempo, custo, gente), puras e testadas |
| `passage.gd`, `passage.gdshader`, `passage_sound.gd` | a transição: mora no `Boot`, acima dos dois mundos; som por síntese, numa tarefa |
| `dismantle.gd` | tira o mundo antigo em fatias de 6 ms |

**A travessia**: `travel` cobre a tela → `POST /multiverse/jump` ou `/enter` → (simulação longa: `GET /multiverse/jobs/{id}`) →
`app.crossed` → o `Boot` desmonta o App antigo, monta o novo e espera `app.on_stage()` → `passage.remake()`. Recusa ou desistência
refaz o mundo de antes, com o motivo num aviso; 10 s sem ouvir o servidor, também (e resposta perdida não perde a chegada). O cliente não calcula chance, custo nem chegada: só repassa o que o motor diz.

**A passagem de quem joga**: `begin` cria a cena → `POST` com `powerId` (`preparing`) → o motor conta as etapas → em `pass`, a tela se cobre → quando
`universeId` muda, `app.crossed` → o corpo cai com o mundo pela metade (`land`), e o motor fica parado até aí. Tremor, clarão e câmera seguem as Opções.

O portal procura lugar uma vez, ao abrir (`passage_glow.spot`): 2,2 m à frente; com parede ou barranco, mais perto ou para outro lado; num corredor, menor.
A prévia traz o preço da travessia **inteira** no corpo e a chance de morrer (`price`, #1158), e o pedido leva o risco lido: se subiu, o motor recusa.
Com o tempo parado a barra para e diz isso. Quem está perto vê, ouve ou sente a passagem dos outros (`passage_watch.gd`), com a mesma luz.

**Rotas que nasceram para esta tela**: `GET /multiverse/preview?toMs=|universeId=&playerId=` (quem se acha lá, custo e chances; não
grava nada; `full` diz que já não cabe outra linha) e `asPlayer` em `jump`/`enter` (o criador vai com o meio do próprio corpo: paga e arrisca).

## Capturas e medida (`--steps`)

`mvmeans[:object]` (abre a régua do poder, ou do objeto) · `mvhold[:segundos]` (segura até chegar, ou solta antes; mede como o `mvgo`) · `mvdiary` · `mvplace:wall|slope` (leva o corpo à parede mais perto, ou à ladeira mais forte, e diz a que distância a passagem se abriria) · `mvother:poder` (a passagem de quem está perto) · `mvopen` · `mvpick:N` (instante; negativo conta do fim) · `mvfact:N` · `mvask` · `mvhome` · `mvback` · `mvclose` · `mvinfo` ·
`mvphoto:pasta` (a próxima travessia grava uma foto por etapa; estraga a medida) · `mvcancel` (a próxima desiste assim que der) · `mvgo[:rótulo]` (atravessa, imprime os piores quadros
com a etapa e a memória, e segue o roteiro no mundo de chegada) · `mvname:nome` · `mvtab:0|1` · `mvline:N` · `mvpin` · `mventer` ·
`mvdelete` · `mvyes` · `mvdoor` (abre na rua) · `mvwalk[:rótulo]` (abre na rua, anda até lá e mede como o `mvgo`) · `mvcollide[:N]` · `mvmend` · `mvswept[:rótulo]` (espera o mundo acabar e mede). No menu: `timelines` marca a opção.

```bash
bash scripts/godot-dev.sh --path client/godot -- --steps "menu;new;period:vila-pequena;pack:fio-das-horas;step:4;createplay;wait:5;mvopen;mvinfo;quit"
```

**O que segura o quadro**: o mundo antigo sai em fatias (`dismantle.gd`); gente e prédios que chegam no primeiro delta entram pelas filas
que já existiam (`npc_renderer._be_born`, `building_renderer.redraw`), não dentro do delta. Fio principal, sem placa (`--headless`), vila
com 40 pessoas, pior quadro de cada travessia: antes até 173 ms; depois 46 a 80 ms (média 7 ms). Com placa: a medir com `mvgo`.
