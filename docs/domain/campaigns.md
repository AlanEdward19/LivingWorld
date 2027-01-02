# Modo carreira: o formato de uma campanha (#1435)

Uma campanha é a **vida de alguém num mundo**, sem roteiro: o dado diz onde e quem, e a simulação faz o resto. É um período comum
(`scenarios/periods/<id>.json`) com três coisas a mais. Nenhum código conhece campanha pelo nome: o arquivo novo aparece sozinho no menu.

## O que escrever
```json
{
  "Packs": ["guarda-da-mare"],
  "Presentation": {
    "Menu": "career",
    "Name": "Inês, a guarda da maré",
    "Era": "Dias de hoje",
    "Description": "Você é Inês, 19 anos. A água obedece a você, e quem mora longe do mar ainda não sabe.",
    "Technology": "Uma concha, de onde vem o seu poder.",
    "Lives": [
      { "Id": "ines", "Person": "Inês", "Phase": "19 anos, com poderes",
        "Text": "Você pesca com o seu pai.", "Secret": "a concha fala com você.",
        "Dilemmas": ["Salvar o barco do vizinho, e ser vista?"] },
      { "Id": "ines-menina", "Person": "Inês", "Phase": "9 anos, antes da concha",
        "Text": "Você ainda está na escola.",
        "Members": { "Inês": { "AgeYears": 9, "ProfessionId": null }, "Tadeu": { "AgeYears": 38 } } },
      { "Id": "tadeu", "Person": "Tadeu", "Phase": "48 anos, o pai", "Text": "Você não tem poderes." }
    ]
  },
  "AuthoredHouseholds": [ { "Settlement": "vila", "Members": [ { "Name": "Inês", "AgeYears": 19 }, { "Name": "Tadeu", "AgeYears": 48 } ] } ]
}
```

| Campo | O que é |
|---|---|
| `Menu` | `career`: Modo carreira. `hidden`: fora do menu, mas abre. Sem o campo: Mundo livre. Outra palavra: Mundo livre, com aviso no log |
| `Name`, `Description` | o cartão: quem você é e o que dá para fazer, em uma ou duas frases, sem números |
| `Era`, `Technology` | época e o que já existe; aparecem como dado, fora da frase |
| `Lives` | as vidas que se pode escolher; a primeira é a de quem só aperta Jogar. Sem o bloco: a primeira pessoa da primeira família |
| `Lives[].Id` | sem repetir; é o que vai no pedido (`lifeId`) |
| `Lives[].Person` | o `Name` de **um só** membro de `AuthoredHouseholds`; repetido ou ausente, a criação é recusada e diz o campo. Um morador sorteado pode ter o mesmo nome: quem se joga é sempre o da família declarada |
| `Lives[].Phase`, `Text`, `Secret`, `Dilemmas` | o que a tela mostra antes de jogar |
| `Lives[].Members` | o que muda nos membros nesta fase, pelo nome: idade, ofício, habilidades, `Powers`… `null` tira o campo. Nome e casamento não mudam |

A foto do cartão é `client/godot/Scenes/menu/places/<id do período>.webp`; sem ela, um desenho feito por código.

## Regras
- `Secret` e `Dilemmas` são só texto: têm de ser verdade **no mundo**. O segredo existe porque o poder, o objeto ou o parentesco está no dado, e o dilema
  porque a cidade reage (`CulturalResponses`), alguém caça (`Origins`) ou a família depende da pessoa. O que o motor não faz não se promete.
- Nada de missão escrita à mão. O que fazer sai das metas do motor ([player-goals.md](player-goals.md)).
- O poder vem do pacote ([hero-packs.md](hero-packs.md)). O objeto que o dá vai para a primeira pessoa da **primeira família**, seja qual for a vida escolhida.
  Para outra pessoa, ou para uma fase já com poder, use `Powers` no membro (o mundo precisa ter o poder).
- `Holds` no membro põe na mão dele um objeto de `Origins.Artifacts` (o poder vai com ele). `Persona: {"Side": "outlaw" | "vigilant", "Name"}` dá a
  ele uma segunda vida ([double-life.md](double-life.md)); com `"Spares": true`, prometeu não matar: para cedo e segura o golpe que mataria. Um id com `?` no fim (`"frasco-do-raio?"`) só vale se algum pacote do mundo o traz: o mapa abre com e sem ele.
- Outra fase com outro mapa ou outra gente é outro período; a mesma casa em outra idade é uma vida a mais neste.
- Quem joga pode largar o papel e virar outra pessoa a qualquer hora. Ninguém tem proteção.
- Todos os sistemas ligados: nenhum bloco com `Enabled: false` (`MenuScenarioTests` recusa). Nomes próprios, sem marca de terceiros.

## O que acontece ao jogar
1. `GET /periods` traz o cartão com `menu` e `lives`.
2. `POST /worlds/create/async` com `scenarioJson`, `periodId` e `lifeId`: o servidor confere o bloco, aplica `Members`, junta os pacotes e roda a
   primeira hora, na qual o objeto dá o poder.
3. A resposta diz `startNpcId`, e o jogo entra nesse corpo. O mundo salvo guarda a vida (`lifeId` em `GET /worlds`): o
   menu diz de quem ele é e oferece continuar ou começar do zero com a vida escolhida.

## Conferir
- Teste: `WorldMenuEndpointsTests.Each_life_of_a_career_world_starts_in_its_own_body_and_phase`.
- No jogo, por roteiro: `--steps "menu;career:<período>;quick:<período>,<vida>"`.
- Exemplo pronto: `scenarios/periods/campina-do-poente.json`.
