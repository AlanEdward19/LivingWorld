# De um período a outro: o que o viajante sabe e leva (#756)

Ofício, habilidade e recurso são números de catálogo, e cada período usa os seus: o 3 de uma vila medieval pode ser ferro, e o 3
de uma estação, oxigênio. Entre linhas da mesma história (ou mundos do mesmo período) os números valem os mesmos. Entre períodos
diferentes, passa o que os **dois** cenários declararem, pela chave:

```json
{ "Multiverse": { "Words": {
    "Professions": [ { "Id": 1, "Key": "lavoura" }, { "Id": 2, "Key": "forja", "Name": "Ferreiro" } ],
    "Skills":      [ { "Id": 3, "Key": "forja" }, { "Id": 8, "Key": "solda", "Nearest": ["encanamento"] } ],
    "Resources":   [ { "Id": 1, "Key": "comida" }, { "Id": 3, "Key": "ferro", "Name": "Ferro" } ]
} } }
```

| Campo | O que é |
|---|---|
| `Id` | o número neste mundo; ofício e recurso têm de existir no cenário |
| `Key` | a mesma palavra em qualquer mundo: é por ela que os dois se entendem |
| `Name` | como dizer a quem joga (sem ele, a própria chave) |
| `Nearest` | chaves de fora que aqui não existem e viram esta, por ser a mais parecida |

Campo errado é recusado ao abrir o cenário, com o nome dele (`Multiverse.Words.Skills[1].Key: repetida`). Sem `Words` em um dos
lados, nada se traduz: chega sem ofício, sem habilidades e sem carga, como sempre foi, e o mundo fica igual byte a byte.

## O que acontece na chegada

| | Tem par | Só tem parecido (`Nearest`) | Não tem nada |
|---|---|---|---|
| Ofício | é o mesmo aqui | vira o parecido | chega sem ofício |
| Habilidade | vale o mesmo | empresta o que vale ao parecido | não serve aqui, mas **não se esquece** |
| Carga, bolso do poder | entra nas contas daqui | vira o parecido, na mesma quantidade | foi consumida na origem e se perdeu |

- **Nada some calado.** A resposta da travessia diz o que ficou (`detail`: "Não existe aqui e ficou para trás: o ofício (lavoura);
  4 de Ferro."), e o fato da chegada o registra.
- **O que a pessoa sabe e aqui não existe espera com ela** (`MultiverseState.Waiting`), visitante ou de volta em casa, e volta a
  valer onde existir: em casa ou num terceiro mundo que conheça a palavra.
- **Ir e voltar não ensina sozinho.** Do parecido, só conta como aprendido o que cresceu depois da chegada: quem emprestou 50 de
  forja à solda e praticou até 56 volta sabendo 50 de forja e 6 de solda.
- De volta ao próprio corpo, o ofício é o que a pessoa tinha em casa.
- O gosto por um ofício vai junto se o ofício existe; roupa e lembranças não são catálogo e vão como iam.

## Ver também
- [timelines.md](timelines.md) — linhas, universos e as rotas
- [../adr/ADR-0068-linhas-e-universos-no-motor.md](../adr/ADR-0068-linhas-e-universos-no-motor.md) — a decisão
