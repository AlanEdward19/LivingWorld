# Conteúdo do criador: planta desenhada, poder próprio, tipo de prédio e modelos (#46)

O que o jogador monta no Novo mundo é **dado de cenário**: o cliente só escreve o texto, o servidor valida e o motor abre o mundo. Sem os
blocos abaixo, o mundo (e o hash) é o de sempre. Decisões: [ADR-0080](../adr/ADR-0080-conteudo-do-criador-de-mundo.md). Criação ao vivo de família e local: [live-world-creation.md](live-world-creation.md).

## Veículo da casa (`Vehicle`)

Em `AuthoredHouseholds[]`, opcional: o id de um modelo da frota do mundo (`Home.haul.fleet`), como `"Vehicle": "sedan"`. Sem ele, a casa escolhe o seu. `"car"`, o nome de antes, vale em qualquer mundo.

## Planta desenhada (`Plan`)

Em `Workplaces[]` e em `AuthoredHouseholds[]` (cenário e rotas ao vivo), opcional:

```json
{"Floors":[{"Rows":["aaabbb","aaabbb","aaabbb"],"Rooms":{"a":"sala","b":"quarto"},"Walls":[[0,1,0,2]],"Doors":[[2,1,3,1]]}],
 "Door":[1,2],"Stair":[5,0],"Furniture":[{"Id":"bed","Floor":0,"X":5,"Y":1,"Facing":90}]}
```

- Células de 1,5 m, de 3 a 16 de lado, até 3 andares; `.` é fora do prédio e o contorno é o mesmo em todos os andares. Letra = cômodo; entre
  letras diferentes há parede; `Walls`/`Doors` são arestas entre duas células vizinhas. `Rooms` usa os tipos de `Rooms.kinds` do lugar.
- `Door` é a célula da entrada (borda do térreo); `Stair` só com mais de um andar. `Furniture` usa o catálogo de objetos do mundo.
- O desenho gira inteiro com o lote e vira o prédio de verdade: paredes, cômodos, leitos, postos de trabalho e pontos de uso saem dele
  (`DrawnPlanRules.CountsOf`). `MaxVacancies` fica opcional: vale o número de postos; pedir mais que isso é recusado.
- Prédio desenhado sobe antes dos outros: um local sem planta não toma o lugar do desenho.
- Em mundo com relevo (#308) o chão da planta é nivelado como o de todo lote. Se o local cava (`Mine` na receita), o prédio vai para junto do veio, desenhado ou não.

**Recusas, com o campo e o motivo**: colide com o prédio N · há água em (x, y) · encosta íngreme demais · mina ou gruta · sai do mapa · cai no largo da praça (AD-421) · a porta não dá para fora / não alcança a rua ·
escada solta, faltando ou em cima da porta · cômodo sem porta que leve à rua ou à escada · móvel fora do catálogo, fora do piso, sobre outro
ou bloqueando a passagem · tipo de cômodo que o lugar não tem.

## Tipo de prédio próprio

Um tipo novo é um número (em `LocationTypeIds`, se a lista não for vazia: vazia quer dizer "qualquer tipo") com o que o cenário já sabia dizer:
`Furnishings["100"]` (móveis), `Rooms.plans["100"]` (cômodos), `Recipes["100"]` (o que produz) e `LocationTypeByProfession` (quem trabalha ali).
Sem produzir nada o lugar não dá renda, e as pessoas escolhem outro emprego. O **nome** vai onde todo período diz os seus, em
`Descriptors.LocationType` (`{"Id":100,"Name":"Casa de chá"}`; a tela usa de 100 para cima): aparece na ficha e nos textos, fica no mundo salvo (#732) e não
entra no hash.

## Poder próprio

Um item de `Extraordinary.Descriptors` ([powers.md](powers.md)). O editor não tem lista de mecânicas: lê `GET /authoring/extraordinary/primitives`
(efeitos, custos, formato do token e os campos da genética, [powers-genetics.md](powers-genetics.md)) e monta o token pelo formato. Token que
nenhuma mecânica aceita é recusado no servidor. Modos: `Active` (a pessoa usa) e `Passive` (age de hora em hora, com `ManifestationCondition`
opcional: à noite, dormindo…); `Triggered` é recusado, porque nada no mundo o dispara. Sem poder nenhum o bloco não é escrito: `Enabled: false`
brigaria com um pacote que traz poderes. Poder citado em `Extraordinary.Origins` é do próprio mundo: a tela diz que ele existe e não deixa mexer,
porque sem ele a origem apontaria para o vazio e o mundo não abriria.

**Criador visual (#1440)**. `GET /creator/power-maker` dá os cartões, as matérias, as moedas do preço (dado em `scenarios/catalog/power-maker.json`)
e os poderes prontos para copiar; `POST /creator/power-maker/weigh` (`{block}`) diz, com as regras do motor, o que o poder faz, quanto deveria
custar, quantas vezes seguidas se usa e, na recusa, o campo (`errorAt`). O teste monta cada cartão nas duas pontas de cada deslizante: cartão que
o motor recusa não passa. O poder leva a própria aparência em `Look` (`effects` e `runs`, no formato de `Presentation`), somada à do mundo na
carga: o mesmo id conta uma vez e vale o do mundo. `socket` no efeito (`hands`, `eyes`, `chest`) diz de onde ele sai; sem ele, é o de sempre.

## Modelos

| Rota | O que faz |
|---|---|
| `GET /creator/templates[?kind=]` | os modelos: `{id, kind, name, block, savedAtUtc}`; `kind` é `family`, `plan`, `power`, `building` ou `magic` |
| `POST /creator/templates` | `{kind, name, block}`: guarda; **400** com o motivo, **409** se o nome já existe naquele tipo |
| `DELETE /creator/templates/{id}` | apaga; **404** se já não existe |
| `POST /creator/check` | `{kind, block, scenarioJson?}`: `{error, beds, workPosts, usePoints}`, sem guardar nada |
| `GET /creator/magic` | o que se pode mudar no mundo mágico, com exemplos e limites ([power-arcana.md](power-arcana.md)) |

- `block` é o **texto** do bloco, guardado e devolvido sem mudar um byte: usar o modelo dá o mesmo mundo de montar à mão.
- Um arquivo por modelo em `<pasta dos mundos>/templates`; até 64 KB cada, 500 no total. Família e tipo de prédio passam pelos leitores do
  cenário. Arquivo estragado ou grande demais não derruba a API: aparece com `error` (o motivo) e só dá para apagar.
- Modelo não é estado de mundo: o mundo guarda a cópia que recebeu ao nascer; apagar o modelo não muda mundo nenhum.
- Num servidor que outra máquina alcança (ou com `PLAYER_AUTH=required`), guardar e apagar pedem `X-Admin-Token`: **401** sem ele, **403** com o
  errado. Só na própria máquina, não pedem; nenhuma dessas rotas muda um mundo.

## Cartões e matérias novos, por pacote (#1440)

O bloco `PowerMaker` de um pacote soma ao criador de poderes. O modelo é `scenarios/catalog/power-maker.json`, com os mesmos campos:

- `Cards[]`: um "o que ele faz". `Effects` são os tokens do motor, com `{materia}` e `{id do deslizante}` no lugar dos números; `Controls`, os deslizantes.
- `Matters[]`: nome, tipo de dano, três cores e som. `Sources[]`: frases de "de onde veio".

Cada cartão é provado no motor com os deslizantes no começo, na partida e no fim. O que ele não executa, o id repetido e o campo desconhecido são recusados
com o lugar do defeito. Cada campo do efeito é um número escrito ou um deslizante só; dois cartões não têm o mesmo nome nem os mesmos efeitos.
Limites por pacote: 60 cartões, 40 matérias, 60 origens; por cartão, 6 efeitos e 10 deslizantes. `Scale` leva o número da tela ao do motor (o raio de
`area:radius` é em células de 1,5 m: `Scale` 0,667). Um poder soma até 4 cartões, e só os que o motor faz sair juntos (`PowerBlend`): a tela mostra os
outros apagados, com o motivo. O preço de um poder com efeito que nenhum cartão conhece fica como veio. O cartão vale para quem tem o pacote no servidor; o poder feito com ele é um poder comum e funciona sem o pacote.

## Cliente

"Personalizar" do Novo mundo: **Planta…** em cada local de trabalho, **Seus tipos de prédio**, **Criar poderes…**, **Mudar o mundo mágico…** (só com a magia escolhida); em "Criar famílias",
**Desenhar a casa…**. Cada editor confere no servidor quando a mão para e só conclui o que serve. Telas em `client/godot/Scenes/creator/`,
lidas só ao abrir. Teclado na planta: setas, Enter e Esc. Passos de captura: `creator-*` (`Scenes/dev/creator_steps.gd`).
