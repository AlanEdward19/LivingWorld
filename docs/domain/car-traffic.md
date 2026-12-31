# Trânsito: um carro espera o outro

Dois carros andando não passam um por dentro do outro (#1433). A regra vale onde o dado tem a batida
(`Home.haul.crash`); o número dela é `waitS`: quantos segundos, no máximo, se espera na rua por outro carro.

## Na partida

Quem sai de carro olha as idas já em curso na cidade, ponto a ponto da rota, com o tamanho de cada veículo, e marca
onde freia e quanto espera, na ida e na volta (`CarTrip.Waits` e `WaitsBack`). Disso saem os casos da rua:

- atrás de um carro mais lento, freia e vai atrás dele;
- no cruzamento passa quem já estava a caminho; se quem sai agora chega e acaba de passar antes, passa ele;
- de frente numa rua em que não cabem dois, espera antes dela, ou na própria vaga.

Se uma espera passa de `waitS`, procura outro caminho, longe de onde os dois se cruzam. Sem outro caminho, sai mais
tarde (até dez vezes `waitS`, parado na vaga). Se nem assim, vai a pé. Como cada um só espera por quem já tinha a rota
marcada, não há impasse entre duas idas.

## No caminho

A cada ponto, quem dirige olha à frente a distância de frear mais dois pontos, só com o tempo em passos de até um segundo:

- **O carro que o jogador dirige**, o de quem busca um móvel e o largado na rua não estavam na conta: freia e espera.
- **Sem tempo de frear** (o carro do jogador apareceu dentro da distância de frenagem): é batida, com dano nos dois.
- **Passada a espera**, dá a volta a partir do ponto em que está. Sem por onde, larga o carro ali e segue a pé; alguém
  da casa vai buscá-lo depois.

Quem busca um móvel espera o carro que passa ao lado dele. O carro que parou por causa dele não o segura.

## Com a batida

A sorte de bater continua a de [vehicle-crash.md](vehicle-crash.md). Se quem ia bater tinha de frear por outro carro,
bate ali, onde não freou.

## O cliente

As esperas vão no contrato (`trip.waits`, `trip.waitsBack`: ponto da rota e milissegundos) e só quando existem. O
cliente faz a mesma conta do motor e arredonda meio segundo em volta de cada parada, para o carro frear e arrancar.

## O que ainda não faz

A preferência é de quem saiu primeiro, e não uma regra de trânsito (não há semáforo nem via preferencial). Dois carros
que buscam móvel ao mesmo tempo não se esperam. O motor não olha pedestre à frente (quem espera por ele é o cliente).
