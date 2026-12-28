# Sociedade: cultura, conhecimento, tecnologia e política

As quatro camadas coletivas que dão contexto ao indivíduo — o que um povo valoriza, o que
sabe, o que consegue construir e quem manda.

## Cultura

Valores coletivos numéricos, medidos por sociedade (e podendo divergir por cidade):
individualismo, coletivismo, militarismo, religiosidade, comercialismo, tradição, abertura,
autoritarismo, igualitarismo, valorização da ciência, valorização da magia.

Cultura não é enfeite: ela **enviesa** escolha de profissão, leis, educação, formação de
relações, reprodução, migração, disposição para conflito, ritmo tecnológico e o tom do
comportamento cotidiano. Sempre como peso, nunca como trava.

**Como é feito hoje (#115):** perfil por cidade, valores por pessoa vindos de quem a criou, deriva, contato e cultura nova por
cisão, atrás do bloco `CultureValues`. Ver [culture.md](culture.md).

### Divergência é o motor

Um NPC pode **rejeitar** aspectos da própria cultura — o filho do ferreiro numa sociedade
tradicionalista que quer estudar ciência. Essa divergência é a fonte de conflito
geracional, de cisma religioso, de reforma política e de mudança cultural ao longo dos
séculos. Sociedade sem divergentes é uma sociedade congelada.

## Conhecimento

Fatos existem em dois níveis: o que **um indivíduo** sabe e o que **a sociedade** sabe.
Entram por aprendizado, educação formal, transmissão cultural, rumor e descoberta. Rumor é
conhecimento de qualidade duvidosa — pode estar errado e mesmo assim guiar decisão.

Conhecimento **pode se perder**: os poucos que sabiam morreram, a escola fechou, a cidade
foi destruída. Isso é comportamento esperado, não bug.

## Tecnologia

Uma tecnologia não é destravada por pontos de pesquisa. Ela exige, simultaneamente:
conhecimento anterior, recursos, população, especialistas, instituições, estabilidade
política e investimento. Falte um, e ela não acontece — mesmo que "esteja na hora".

```
metalurgia básica
  → ferramentas melhores
  → maior produção agrícola
  → crescimento populacional
  → cidades maiores → mais especialistas → próxima tecnologia
```

### Progresso não é linear

Sociedades podem perder conhecimento, rejeitar uma tecnologia por motivo cultural ou
religioso, avançar em áreas completamente diferentes de suas vizinhas, estagnar por
décadas, ou colapsar e regredir. A árvore tecnológica é uma restrição, não um trilho.

**Como é feito hoje (AD-141, ADR-0045):** quem inventa é a pessoa, não a cidade; a invenção é uma composição de partes
físicas que o avaliador mede, e o pré-requisito emerge da física. Ver [invention.md](invention.md). O que uma cidade ou
cultura "tem" sai de quem sabe fazer e das peças que existem (`DesignAdoption`, #175), e se perde com eles.

## Política

Formas de governo suportadas: tribo, conselho, monarquia, império, república, democracia,
ditadura, governo corporativo, teocracia.

Processos simuláveis: eleição, sucessão, corrupção, revolta, aliança, guerra, tratado,
imposto e lei. O escopo começa **simples e orientado a eventos** — o governo reage a
pressões (fome, crime, dívida, derrota militar) em vez de rodar um modelo político
completo. Profundidade se acrescenta depois, sobre a mesma base.

## Organizações

Guilda, governo, escola e facção são o mesmo primitivo: gente com líder, caixa e continuidade além do fundador. O tipo é
dado do cenário. Ver [organizations.md](organizations.md).

## Períodos históricos

O motor central é reutilizável. Pré-histórico, medieval, moderno, futurista e
jurássico/criaturas são **módulos de conteúdo** — profissões, recursos, tecnologias,
locais e valores culturais — sobre o mesmo núcleo. Cada período é um pacote de dados,
**nunca um fork do motor**. Se um período exige mudar o núcleo, a abstração está errada.

## Ver também
- [culture.md](culture.md) — a cultura como estado do motor
- [npc.md](npc.md) — onde cultura e conhecimento aterrissam no indivíduo
- [behavior.md](behavior.md) — valores como peso na decisão
- [economy.md](economy.md) — tecnologia definindo o que é produzível
- [cities.md](cities.md) — governo e instituições por cidade
- [history.md](history.md) — mudança política e invenção como eventos
- [memory.md](memory.md) — conhecimento individual e rumor
- [genetics-and-family.md](genetics-and-family.md) — transmissão entre gerações
- [world-map.md](world-map.md) — fronteiras e territórios
