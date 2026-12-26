# Cliente Godot: medições de desempenho por entrega (4)

> Parte do [README](../README.md). Continuação de [desempenho-por-pr-3.md](desempenho-por-pr-3.md) (cheio, 100 linhas).
> Piso e método: [desempenho.md](desempenho.md).

- #615 (a pessoa onde o motor a tem, e o corpo de quem morreu fica caído): 2026-12-26 (windows, RTX 3050, pareado, 8 pares) contra `2629861616` (origin/main).
  Alta: praça 169,1 → 166,5 FPS (−1,5%), p1 132,6 → 134,2; stress:500 325,6 → 329,2, p1 177,9 → 179,3. Baixa: praça 176,8 → 174,6 (−1,2%), p1 140,8 → 136,1
  (−3,4%, 1/8 pares abaixo); stress:500 351,1 → 348,1, p1 187,8 → 185,9. Memória igual (410 e 296 MB); sem regressão. Motor: 1,535 → 1,548 µs por NPC-tick (ruído), mesma alocação.
