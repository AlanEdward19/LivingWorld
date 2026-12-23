# Criança pequena e quem cuida dela (`FamilyRules.SmallChild`)

> Abaixo de 5 anos a criança vai com quem cuida dela ou fica com alguém (#201). Dado em `SmallChildRules`, bloco opcional `SmallChild`
> do cenário; `"Enabled": false` desliga e ela volta a ficar em casa. Medição: `LW_SMALLCHILD=off|nocarry|nomilk`.

## Levar ou deixar (`ChildCare.OnDeparture`)
- A pergunta só existe ao sair de casa e só quando a pequena ficaria sem ninguém: se alguém da casa com 8 anos ou mais fica, ela fica
  com ele. Quem sai por último decide de novo.
- **Risco de deixar**: horas fora × risco por hora, que cai com a idade; mais a sede e a fome que vão apertar antes da volta; mais o
  leite, quando quem sai é quem amamenta. Vale mais para quem é cuidadoso e avesso a risco.
- **Peso de levar**: a parte da carga a pé que ela ocupa. No colo pesa inteira; a partir dos 3 anos anda de mão dada e pesa 30%.
- Maior o risco, vai junto. A ida de minutos à fonte costuma deixar; o turno inteiro leva.

## No colo, de verdade
- O peso dela entra em `Mobility.LoadFactor` (o passo) e em `PersonalCarry.RoomOf` (menos água e compra na volta). A chegada é a do
  adulto: ela só muda de célula quando ele chega. Nada de teleporte.
- Bebe e come do que ele tem: o peito, a água da célula, a carga (o lanche conta a boca dela), a despensa ao alcance, a ração do trabalho.
- Antes de um sono que passaria da hora da refeição ou do copo, come e bebe, no colo ou ao ser posta na cama. Sem isso chegava
  dormindo com fome e só acordava no aperto.
- Em casa, desce. Se quem a leva morre ou muda de casa, o vínculo acaba onde ela está.

## Ficar só é risco
- Abaixo de 3 anos ela não se serve da despensa: precisa de alguém da casa ali. O choro de sede acorda quem dorme.
- Sem ninguém, sede e fome sobem até um vizinho ouvir (déficit 80, onde o aperto começa).
- O acidente da idade é 10 vezes mais provável por hora só (sorteio na saída, `Accident`).
- O leite pede a mulher ao lado (`MilkNeedsPresence`); antes o bebê mamava com a mãe na lavoura.

## Números
Escolhas sem fonte exata: risco por hora 0,15, necessidade 0,4, peso 0,5, fator do acidente 10, vizinho em 80. Os estudos dos róis de
legistas ingleses ligam as mortes por acidente no campo a crianças deixadas sem ninguém enquanto os pais trabalhavam, com pico aos 2–4
anos nas meninas e 5–7 nos meninos (Hanawalt 1977 e trabalhos seguintes); não dão a razão entre só e acompanhada.

## Fora do escopo
O corpo do sandbox (com o catálogo de necessidades) e o corpo com uma ordem do jogador não levam ninguém por esta regra.
