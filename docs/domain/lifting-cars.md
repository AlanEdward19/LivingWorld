# Erguer e arremessar um carro (#1369)

Quem tem força para o peso ergue um carro parado, anda ou voa com ele sobre a cabeça e o arremessa. A regra é a
mesma para qualquer corpo; por enquanto só quem é jogado decide erguer: o NPC ainda não tem motivo próprio para isso.

## Quem consegue

- Capacidade = músculo × 5 kg × força (`attribute.strength` e `body.native`) × `attribute.lift`.
- `attribute.lift:<fator>` só muda o que o corpo ergue. O soco segue `attribute.strength`: quem ergue um carro não
  bate nas pessoas com essa força.
- Peso do carro: `MassKg` do veículo no dado; sem ele, a pegada (`SizeM`) × 105 kg/m³ (o carro comum dá 1.190 kg).
- O fator está no criador de poderes como «Ergue mais peso».

## No jogo

- Encostado no carro (até três células do meio dele): «Erguer o carro». Com ele nas mãos: «Arremessar o carro» (para onde se olha) e «Pôr
  o carro no chão». Oferta `car`, verbos `lift`, `throw`, `putdown`; o arremesso leva `resourceId` = graus (0 norte,
  90 leste).
- O carro vai na célula de quem o leva, não barra ninguém, e a casa dona não sai com ele.
- O peso tira velocidade: metade, no limite da força.
- Se quem o leva perde a força (o caco, a luz de outro sol), cai, morre ou entra num prédio, o carro cai ali.

## O arremesso

- A velocidade vem da sobra de força; o alcance, da gravidade daqui e da altura de quem arremessa.
- Um prédio no caminho para o carro e sofre o estrago da batida, com o crime de dano de sempre.
- Quem está onde ele cai é atingido pelo peso inteiro (`Impacts.Rammed`).
- Quem vê reage ao poder (`PowerWitness`), como a qualquer outro que aparece.

## Limites

- Um carro por pessoa, e só carro parado. O estrago no próprio carro não é guardado.
- Código: `Players/CarLift.cs`; desenho: `Scenes/render/car_layer.gd`. Testes: `CarLift1369Tests`,
  `test_car_lift_1369.gd`.
