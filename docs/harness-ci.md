# docs/harness-ci.md — a validação de um PR em partes (#1329)

> O que roda em cada etapa, quanto custa e como a CI prova que a divisão não perdeu teste. Tempo do gate local: [harness-speed.md](harness-speed.md).
> Regra curta para quem está trabalhando: [rules/tests.md](../rules/tests.md) ("O que rodar em cada etapa").

## Antes → depois
Runner `ubuntu-latest` (4 núcleos). Antes: [execução 52202204487](https://github.com/AlanEdward19/LivingWorld/actions/runs/52202204487) (faixa: 10 execuções de 27 e
28/12). Depois: [execução 52367808100](https://github.com/AlanEdward19/LivingWorld/actions/runs/52367808100).

| | Antes | Depois |
|---|---|---|
| **PR inteiro, do push ao último veredito** | **34 min** (20–46) | **9 min** |
| `gate` | 34 min: Unit 31 min, com o lint (4,5 min) ao lado | 9 min (5 partes de 6 a 8,5 min; lint 4,5 min) |
| `client` | 11 min (9–14) | 6 min |
| `integration` | 12,5 min (9,5–14) | 7 min |
| PR só de textos | o mesmo de um PR inteiro | ~1 min ([execução](https://github.com/AlanEdward19/LivingWorld/actions/runs/52363566996), sem contar a fila) |
| PR só do cliente | o mesmo de um PR inteiro | ~8 min ([execução](https://github.com/AlanEdward19/LivingWorld/actions/runs/52363587871), sem contar a fila) |

**Vários PRs juntos.** A conta roda 20 jobs ao mesmo tempo e um PR inteiro usa 11, mais três vereditos de 10 s. Quatro PRs abertos no mesmo minuto (dois inteiros, um só do
cliente, um de textos) terminaram em 5 a 17 min. O gasto por PR é quase o de antes (~62 min de runner contra ~58): mais partes só encurtam a espera de quem está
sozinho, e cada parte a mais paga ~2 min de build. Por isso 5, 2 e 2, e não 10.

## Quem faz o quê (`.github/workflows/ci.yml`)
| Job | Faz |
|---|---|
| `scope` | `scripts/ci-scope.sh`: o que a mudança alcança |
| `checks` | `verify.sh --only lint`: docs, testes dos scripts, build da solution, lint inteiro |
| `unit (1..5)`, `integration-tests (1..2)` | `test.sh --part k/N`, cada um compila só o projeto dele |
| `client-tests (1..2)` | `client-test.sh --part k/N` |
| `world-baselines` | os números exatos do mundo (#583) |
| `world-diff` | informa quais mundos padrão mudaram contra a `main` (resumo da execução); nunca reprova. ~2 min |
| **`gate`, `client`, `integration`** | os três vereditos, com os nomes de sempre: `scripts/ci-verdict.sh` |

- **Build em cada runner, não por artefato:** são 75–110 s em paralelo; por artefato, todos esperariam o mesmo build, a subida e a descida.
- **Um teste de minutos** (`CirculationTests.The_common_farm_price…_before_189`: 20 sementes em dois braços × 12 anos) define a parte mais longa: não há corrida igual para compartilhar
  (ADR-0044), e cortar semente ou ano afrouxaria o teste. A mesma prova no mundo de hoje pede 80 sementes e roda só nos cenários da noite (#164). Outros lentos: [harness-speed.md](harness-speed.md).

## Por que nenhum teste some
1. A lista sai do próprio dll, com o filtro da suíte (`test.sh --list`); ninguém registra teste em lugar nenhum.
2. `scripts/test-parts.py` divide as classes pelo peso em `tests/weights/*.tsv`, sempre do mesmo jeito. Classe sem peso entra com a mediana.
3. Cada parte confere que rodou exatamente os métodos dela: no `dotnet test`, filtro que não acha teste sai 0.
4. O veredito soma as partes: a união tem de ser a lista inteira, sem buraco nem repetição. No cliente, a lista são os `func test_*` dos fontes.
5. Parte vermelha, cancelada, ausente ou pulada sem motivo reprova. `scripts/test-ci-parts.sh` prova cada caso, no `verify.sh`.

Pesos velhos só desequilibram o tempo. Para refazer, baixe os artefatos `ci-unit-*` de uma execução e rode `python3 scripts/test-parts.py weigh tests/weights/unit.tsv <pasta>`.

## O que um PR pode pular
A lista é a de `scripts/ci-scope.sh`; caminho fora dela roda tudo, e a `main`, a noite e o disparo manual também.
- **PR empilhada** (base que não é a `main`) roda tudo: o verde dela continua valendo se a base virar `main`.
- **Só textos** (`docs/`, `rules/`, `site/`, `.md` da raiz): `check-docs` e os testes dos scripts da CI. Os três `.md` que testes leem rodam tudo.
- **Só o cliente** (`client/godot/`): build, lint, cliente inteiro e as seis classes do Unit que leem arquivos do cliente. Um teste novo do .NET que leia `client/` ou
  `docs/` sem entrar na lista reprova o `test-ci-parts.sh`.

## Prova pesada sob pedido
`gh workflow run ci.yml --ref <ramo> -f suites=pesadas` roda no ramo cenários (em 7 partes), química, corridas longas, século e sensor, um runner para cada, sem a referência de 300
anos. `-f suites=century,heavy-timing` roda só essas; `-f suites=tudo`, a noite inteira. Fora da `main` nunca mexe na issue `nightly-red`; na `main`, só com `tudo`.

**`mind-century`: só pelo nome.** `-f suites=mind-century` roda a vila com as necessidades (#147), as vontades (#148) e a rotina do ano (#149), 20 sementes × 100 anos, um runner
por regra (52, 33 e 52 min); o resumo traz uma linha por semente. Não está na noite, em `tudo` nem em `pesadas`. **Rode ao mudar uma dessas regras** (o `scope` da PR avisa) e ponha o resultado na PR. A noite
guarda uma versão curta de cada uma (quatro sementes, dez anos, no `heavy`), que reprova com a regra desligada.

## Defeitos plantados
| Defeito | Ficou vermelho | Execução |
|---|---|---|
| arquivo mal formatado | `checks` → `gate` | [52363528785](https://github.com/AlanEdward19/LivingWorld/actions/runs/52363528785) |
| teste vermelho no cliente | `client-tests (2)` → `client` | a mesma |
| teste vermelho na integração | `integration-tests (1)` → `integration` | a mesma |
| teste vermelho no Unit e um número do mundo trocado | `unit` → `gate`; `world-baselines` → `integration`; `world-diff` acusou 14 de 14 mundos | [52363551308](https://github.com/AlanEdward19/LivingWorld/actions/runs/52363551308) |

## Na máquina: `scripts/test-affected.sh`
Escolhe os testes que citam o que mudou, corta em 60 s de teste (4 núcleos), roda, compara os hashes dos mundos padrão com os da base e diz o que ficou para o
PR. É amostra: verde ali não é gate.
Arquivo mudado que não leva a teste nenhum sai pelo nome (menos texto), o que foi pulado também, e a última linha repete quantos mundos mudaram. Se nada rodou,
diz "NADA RODOU: isto não prova nada" e sai 3; teste escolhido que não rodou caso nenhum reprova.

| Medido em runner de 4 núcleos, um defeito por linha, orçamento de 90 s | Pegou | 1ª vez | Depois |
|---|---|---|---|
| guarda da cidade pela metade | sim, 3 testes | 231 s | 86 s |
| leite trocado | sim, 22 testes | 375 s | 199 s |
| coelho come 26 em vez de 25 | sim, 8 testes, e 14 de 14 mundos | 282 s | 142 s |
| andar 50% mais alto no cliente | sim | 89 s | 89 s |
| porta que diz ter mudado sem mudar | não, e nem o Unit inteiro pega | 370 s | 184 s |

A 1ª vez compila os dois lados (~2 min do daqui e ~1 da base, guardada em `artifacts/`). O tempo real dos testes passa do estimado em até 70%, e o padrão caiu para
60 s por isso. Máquina cheia não segura o alvo: com a CPU em 100% por outros agentes, a mesma corrida do guarda levou 10 min, 6 deles de build.

**O build já é o menor que serve** (só o Unit e o que ele usa; 4 s sem mudança). 12 processos ocupando os 12 núcleos levam os mesmos 25 s a 220–370 s. Sem
analisadores: 25 → 20 s ociosa, sem ganho cheia (226 e 229 s contra 220 e 259), e o build normal seguinte recompila tudo (24–28 s em vez de 4). Compilador próprio: mais lento. Nada mudou.

**Quanto ela vê.** 144 mudanças reais reprovadas no Unit; sentinelas escolhidas só pelas 72 mais antigas, medida nas 72 mais novas:

| Orçamento | Mudanças que já reprovariam na máquina | Com todas as falhas vistas | Falhas vistas |
|---|---|---|---|
| 45 s | 59 de 72 | 31 | 110 de 209 |
| **60 s** | **60 de 72 (83%)** | 30 | 118 de 209 |
| 90 s | 62 de 72 (86%) | 35 | 134 de 209 |
| 150 s | 65 de 72 (90%) | 43 | 148 de 209 |

**Por que não um mapa de cobertura.** Medir teste → arquivos com o coletor que já existe custa ~28 s a mais por classe (~6,5 h de runner por noite para 828 classes), e em 6
classes medidas cada uma passou por 338 a 718 dos 1.497 arquivos: quase toda mudança alcançaria quase todo teste. A referência no fonte sai em 1 s e não envelhece.
