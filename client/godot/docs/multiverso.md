# Cliente Godot: viajar no tempo (#695)

> Parte do [README](../README.md). O motor: [linhas do tempo](../../../docs/domain/timelines.md).

## Para quem joga

1. Em **Novo mundo**, no resumo, marque **Linhas do tempo** (ou escolha o pacote **Fio das Horas**, que também traz gente que nasce com o
   poder de voltar). Sem isso, o jogo é o de sempre e nada aparece.
2. **F6**, o botão **Tempo ⟲** da barra ou **Viajar no tempo** na pausa abrem a régua: os dias gravados são os riscos, os fatos marcantes
   são os losangos, os ramos lilás são linhas que já saíram dali. Clicar num fato escolhe o dia gravado **antes** dele.
3. O cartão da esquerda diz quem se acha lá: quem ainda vivia e quem ainda não tinha nascido. O da direita, o custo e o risco.
4. **Voltar para este dia** pergunta de novo, com o risco à vista, e abre uma **linha nova**. A de onde se saiu não muda e espera.
5. **◀ Voltar para casa** leva de volta. Se passou tempo, o mundo vive a ausência antes (anel de andamento e **Desistir e ficar**).
6. Na confirmação dá para **dar nome** à linha nova e, com um corpo, **Abrir à minha frente**: a passagem se abre na rua, a 4 m, e
   atravessa-se andando. Ela se fecha a 18 m de distância. O preço e a sorte são do passo para dentro, não de abrir.
7. A aba **As linhas do tempo** mostra a árvore (traço cheio: já vivido; pontilhado: falta viver) e compara duas linhas no último dia que
   as duas viveram: "Aqui Ana não morreu", "Só aqui nasceu Rui", e o primeiro fato só de cada lado. **Fixar para comparar** troca o lado
   esquerdo; **Ir para esta linha** atravessa; **Apagar esta linha** (só quem criou o mundo) pergunta antes e diz o que a segura.
8. **Colisão** (#691): quando outro universo vem na direção deste, um aviso diz a etapa, a faixa sob a barra conta os dias e a tela já abre nesta aba:
   as etapas, o prazo, quem causou, como acaba se nada mudar e como impedir. **Remendar a fenda** usa o poder ou o remédio de quem se
   conduz; quem criou o mundo também pode **Fechar a fenda de vez** ou **Fazer colidir** com o universo que escolher; **Rasgar a
   fronteira** é de quem tem com que. Se o mundo acaba, a passagem cobre a troca e o jogo segue no refúgio.

Quem criou o mundo (`LW_ADMIN_TOKEN`; o lançador já define) vai sem custo e sem risco, e pode ligar "Ir com o próprio poder" se o corpo
que conduz tem um. Quem só assiste leva a câmera, e chega olhando para o mesmo lugar.

## Peças (`Scenes/multiverse/`)

| Arquivo | O que faz |
| --- | --- |
| `multiverse_gate.gd` | a porta: abre, manda, acompanha, chega ou fica. Com a tela fechada não há `_process`; onde há colisões, um relógio pergunta a cada 10 s (2 s com uma a caminho) |
| `multiverse_data.gd` | as rotas `/multiverse/*`; a prévia de um instante fica guardada (o passado não muda) |
| `time_screen.gd`, `timeline_ruler.gd`, `risk_bar.gd` | a tela, a régua e as quatro chances |
| `lines_panel.gd`, `line_tree.gd` | a aba das linhas: a árvore, a comparação (`GET /multiverse/diff`) e as ações |
| `incursion_panel.gd`, `incursion_track.gd`, `incursion_text.gd` | a aba da colisão: as etapas, a causa, o desfecho provável e os pedidos (`/multiverse/incursions`); só existe se o servidor conhece a rota |
| `portal_door.gd` | a passagem na rua: desenho da #692, lugar alcançável a pé; só existe (e só tem `_process`) enquanto aberta |
| `multiverse_text.gd` | as frases (tempo, custo, gente), puras e testadas |
| `passage.gd`, `passage.gdshader`, `passage_sound.gd` | a transição: mora no `Boot`, acima dos dois mundos; som por síntese, numa tarefa |
| `dismantle.gd` | tira o mundo antigo em fatias de 6 ms |

**A travessia**: `travel` cobre a tela → `POST /multiverse/jump` ou `/enter` → (simulação longa: `GET /multiverse/jobs/{id}`) →
`app.crossed` → o `Boot` desmonta o App antigo, monta o novo e espera `app.on_stage()` → `passage.remake()`. Recusa ou desistência
refaz o mundo de antes, com o motivo num aviso; 10 s sem ouvir o servidor, também (e resposta perdida não perde a chegada). O cliente não calcula chance, custo nem chegada: só repassa o que o motor diz.

**Rotas que nasceram para esta tela**: `GET /multiverse/preview?toMs=|universeId=&playerId=` (quem se acha lá, custo e chances; não
grava nada; `full` diz que já não cabe outra linha) e `asPlayer` em `jump`/`enter` (o criador vai com o meio do próprio corpo: paga e arrisca).

## Capturas e medida (`--steps`)

`mvopen` · `mvpick:N` (instante; negativo conta do fim) · `mvfact:N` · `mvask` · `mvhome` · `mvback` · `mvclose` · `mvinfo` ·
`mvphoto:pasta` (a próxima travessia grava uma foto por etapa; estraga a medida) · `mvcancel` (a próxima desiste assim que der) · `mvgo[:rótulo]` (atravessa, imprime os piores quadros
com a etapa e a memória, e segue o roteiro no mundo de chegada) · `mvname:nome` · `mvtab:0|1` · `mvline:N` · `mvpin` · `mventer` ·
`mvdelete` · `mvyes` · `mvdoor` (abre na rua) · `mvwalk[:rótulo]` (abre na rua, anda até lá e mede como o `mvgo`) · `mvcollide[:N]` · `mvmend[:tudo]` · `mvswept[:rótulo]` (espera o mundo acabar e mede). No menu: `timelines` marca a opção.

```bash
bash scripts/godot-dev.sh --path client/godot -- --steps "menu;new;period:vila-pequena;pack:fio-das-horas;step:4;createplay;wait:5;mvopen;mvinfo;quit"
```

**O que segura o quadro**: o mundo antigo sai em fatias (`dismantle.gd`); gente e prédios que chegam no primeiro delta entram pelas filas
que já existiam (`npc_renderer._be_born`, `building_renderer.redraw`), não dentro do delta. Fio principal, sem placa (`--headless`), vila
com 40 pessoas, pior quadro de cada travessia: antes até 173 ms; depois 46 a 80 ms (média 7 ms). Com placa: a medir com `mvgo`.
