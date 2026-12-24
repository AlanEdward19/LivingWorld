# ADR-0087: A função do prédio vem do uso (nenhum tipo de estabelecimento declarado)

- **Status**: aceito
- **Data**: 2026-12-24
- **Decisores**: sessão de orquestração (registro na PR #804, "por delegação do dono", reversível); agente da #186

## Contexto
O que um prédio é vinha de tipos escritos no cenário. Uma casa não virava taverna, e a cidade antiga não ganhava função nova sem prédio novo.

## Decisão
- **A função é derivada do que rende no prédio.** Há três verbos do motor (mesa, venda e cama) e os ofícios que já existem. O nome sai do
  verbo que mais rendeu no ano, na língua da cultura de quem atende.
- **Abrir, crescer e fechar são decisões pagas de quem mora nele**, pela falta que as pessoas de agora têm e com obra feita por gente.
- **Ninguém atende sem poder.** Quem foi preso ou depende de cuidado passa a casa a outro da família; sem outro, ela fecha. Quem largou o
  trabalho pesado segue atendendo se está só, porque servir a mesa de casa é leve.
- **Regra ausente (`StreetRules.OpenHouses` nulo) = o mundo e o hash de antes.** Mundo salvo antes dela reabre igual.

## Alternativas consideradas
- Lista de estabelecimentos com requisitos: é a lista que a #186 quer tirar, e cada época pediria a dela.
- Prédio novo por função: a cidade antiga não mudaria e o prédio vazio continuaria vazio.

## Consequências
- **Positivas**: casa com mesa, casa com cama, casa com ofício e prédio de vários ofícios saem da mesma regra, sem código por nome.
- **Negativas / trade-offs**: o prédio ganha estado novo (`Open`, no hash) e há quatro eventos novos; a API só cresce.
- **Follow-ups**: quem reforma precisa ser dono ou inquilino com licença quando a posse (#770) entrar. Regras e números em
  `docs/domain/open-houses.md`.
