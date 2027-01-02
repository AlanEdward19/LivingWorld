# Quem ganha poupa? (#1426)

Ninguém é poupado só porque está fraco. Com o outro quase caído (saúde em `Mercy.At`, 40, ou menos), quem bate decide parar ou ir até o
fim pelo que ele é e sente, e pelo que arrisca. A conta está em `Mercy.Line` (`PlayerRules.Mercy`), sem sorteio, e é a mesma para o poder e para
o soco, em qualquer mundo. Na briga resolvida de hora em hora, sem jogador por perto, ela vale
para quem responde com poder; no soco, só a promessa de não matar e a medida do golpe.

A linha é a saúde em que ele para. Sobe com o que segura a mão, desce com o que empurra, e não passa de `Most` (70). De zero para baixo, vai até o fim.

| O que pesa | Como |
|---|---|
| bondade (Amabilidade e Altruísmo) | `PerKindness`: o bondoso para cedo, o frio não para |
| afeto pela pessoa | `PerCare`: ele segura a mão com quem ama |
| criança à frente | `PerChild` |
| raiva de agora e rancor guardado | `PerAnger` e `PerGrudge`, para baixo |
| testemunha ou guarda por perto | `PerWitness`, por quanto ele tem a perder (família, medo de ser preso); mascarado, só `Masked` disso |
| promessa de não matar | para na saúde `Vowed` (50), e nunca dá o golpe que mata |

- Quem tem força muito acima da de gente mede o golpe: deixa o outro na saúde em que pararia, e nunca dá de uma vez mais que `BlowPunches` (2) socos comuns. O frio, o enfurecido
  e quem foi atacado e luta pela vida não medem. A mágoa de um soco (60) pesa, mas sozinha não solta a mão do bondoso.
- Quem foi atacado e está com a vida em risco (saúde 40 ou menos) não poupa.
- A promessa é dado da pessoa: `"Spares": true` no bloco `Persona`, ou no da identidade dupla. Vale para herói de cenário e para quem o jogador cria.
- Se a pessoa morre, as regras de sempre decidem: homicídio, ou defesa de quem foi atacado.

Números do modelo: escolha, sem fonte. Confiança baixa.
