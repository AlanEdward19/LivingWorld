# A cara de cada bairro (issue #1504)

`Presentation.districts` dá a um pedaço do mapa paredes, vidro, sujeira e gárgulas próprias. Só o desenho lê isto; o motor não muda.

```
"Presentation": { "districts": [
  { "id": "cidade-velha", "x": 1700, "y": 484, "width": 252, "depth": 120,
    "walls": ["4a3f39", "3b3a38"], "glass": "2a2c2a", "grime": 0.85, "gargoyles": true }
] }
```

| Campo | O que é |
|---|---|
| `id` | nome único |
| `x`, `y`, `width`, `depth` | o retângulo, em células |
| `walls` | as cores de parede; cada prédio fica sempre com a mesma |
| `glass` | a cor do vidro |
| `grime` | quanto a fuligem escurece, de 0 (limpo) a 1 |
| `gargoyles` | gárgulas nos cantos dos prédios altos |

Cor inválida, valor fora da faixa, `id` repetido e campo desconhecido recusam o cenário, citando o campo. Sem o bloco, a cidade é a de sempre.

Exemplo inteiro: `scripts/dark_city.py`, que escreve Goteira City e Blefaven no mundo `campina-do-poente`.
