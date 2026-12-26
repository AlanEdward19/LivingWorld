# ADR-0081: A peça inventada diz ao cliente como se usa e o que mede

- **Status**: aceito
- **Data**: 2026-12-23
- **Decisores**: orquestração, por delegação do dono (PR #1038, comentário de 2026-12-24, que cita as palavras dele); decisão reversível

## Contexto
A #47 descreve uma invenção no vocabulário dos objetos do catálogo (`DesignObjects`): ponto de uso e medidas da sonda. Sem chegar ao cliente, a
descrição não tem consumidor. O cliente desenhava toda peça levada como uma forma de 14 cm na mão, inclusive um carrinho de 1 m.

## Decisão
Servir a descrição em campos **opcionais**; nada do que existe muda de nome, tipo ou sentido.
- `GET /designs/{id}`: `usePoints` (`name`, `offset` em metros, `facing` em graus, `action`, `pose`) e `measures` (`target`, `magnitude`). Ausentes se
  o design não funciona ou é lápide.
- Peça levada (`held`, no retrato e no delta): `pose`, o nome do ponto de uso: `hold` na mão, `wear` nas costas, `pull` puxada, `ride` dentro,
  `strike` batida de pé ao lado (a que se ouve longe, #187).
- O cliente desenha a peça levada e a que está no chão no tamanho medido. Na mão, ela é segura pela borda de cima do lado do corpo; nas costas, fica no
  lugar do saco; puxada, no chão atrás da pessoa, na altura e na inclinação dali.
  Cliente novo com motor antigo mantém a forma genérica, e cliente antigo ignora os campos.

## Alternativas consideradas
- Mandar o ponto de uso inteiro no delta — repete por pessoa o que é fixo por design; o delta leva só o nome.
- O cliente deduzir o uso das partes — copiaria a sonda física fora do motor e divergiria dela.

## Consequências
- **Positivas**: a descrição tem consumidor (corpo, chão, ficha da peça, dica da pessoa); invenção nova aparece certa sem trabalho no cliente.
- **Negativas / trade-offs**: os três campos passam a ser contrato. Um nó por peça levada, como antes, mas com uma superfície por material.
- **Follow-ups**: medir o FPS da cena da casa em placa real; a embarcação (`ride`) segue com o desenho de antes.
