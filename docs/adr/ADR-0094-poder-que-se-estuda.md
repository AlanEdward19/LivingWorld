# ADR-0094 — Um poder que se estuda é um bloco à parte, sobre os poderes que já existem

- **Status**: aceito · 2026-12-31 · #1371

## Contexto
O mundo bruxo pede um poder que se aprende em aula, falha em quem não treinou, sai por uma peça na mão e precisa ficar escondido.
Os poderes de hoje nascem com a pessoa ou vêm de um objeto, e a maestria deles só muda a força.

## Decisão
1. Um bloco opcional, `Extraordinary.Study`, diz o povo, os feitiços, as peças, as aulas, o bairro, o segredo e as poções. Ele
   aponta para poderes, objetos, lugares e substâncias que o cenário já define, e não repete nenhum deles.
2. O feitiço é um poder comum. O estudo só entra em dois pontos: antes de lançar (peça, suspensão) e na resolução (erro).
3. O que cada pessoa sabe, as turmas, os segredos e os frascos ficam em `WorldState.PowerStudy`. Sem o bloco ele é nulo e não
   entra no save nem no hash.
4. A ida à aula usa o convite dos costumes (`CustomKind.Lesson`), que já leva gente a um lugar numa hora.
5. A poção usa a química da invenção: substância, eixo e veneno são os do mundo.
6. Família, escolas, provas, conselho, círculo, maldições do corpo, dinheiro e lareiras são um bloco dentro deste, `Society`, com cada
   parte opcional. Sem ele, o povo só estuda.
7. O lugar escondido é cortado no servidor, por conexão: a cena que sai para um corpo que não pode saber já vem sem ele. Esconder no
   cliente deixaria o segredo no fio.
8. O mundo mágico pronto para qualquer período é outro bloco, `Arcana`, que se expande em cenário comum antes da leitura. A semente do mundo sorteia nomes, lugares
   e formas a partir de um catálogo; a lista do que não pode faltar fica no dado. Assim o resultado passa pela mesma conferência do que é escrito à mão.
   O que a pessoa muda na tela entra por cima do sorteio, que continua o mesmo para o resto. A mesa e o barril gastam o estoque do próprio lugar, pelo campo `place` do uso.
9. Num mundo com lugar escondido o limite da cidade vai até todo prédio dela, e a vila não se divide. Sem isso a rua e a escola, longe de propósito, não entrariam em cena.

## Consequências
- Mundos sem o bloco ficam idênticos; o custo neles é uma comparação com nulo.
- Outro mundo (alquimistas, monges, pilotos psíquicos) usa o mesmo bloco com outros nomes.
- Há duas medidas de treino: a maestria do poder, que muda a força, e o que se sabe do feitiço, que muda o erro.

## Alternativas
- Uma habilidade nova no catálogo de profissões: o ensino de ofício é por mestre e anos, não por turma e hora.
- Regras de bruxo no motor: mais curto, mas nenhum jogador poderia mudar.
