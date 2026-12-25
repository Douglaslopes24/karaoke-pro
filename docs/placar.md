# Placar

Rankings, recordes, fichas e competições são contados na hora a partir das apresentações guardadas. Não
existe uma segunda via dos números: apagar uma apresentação, ou corrigir quem cantou, refaz tudo.

## Que notas contam

Só a nota sem ressalva ([confiança](pontuacao.md#quando-não-há-nota) `reliable`) e de uma pessoa só. Quem
divide um microfone divide a nota, e ela fica apenas no histórico. A regra está num lugar só, a visão
`own_scores` do banco, e vale para tudo o que vem abaixo.

## Ranking

| | |
| --- | --- |
| **Hoje** | a festa de agora: passa da meia-noite e vai até as seis da manhã |
| **30 dias**, **Sempre** | contados de agora para trás |
| por **maior nota**, **média** ou **duelos** vencidos | quem empata divide a posição |

Quem saiu do cadastro não aparece no ranking, mas o recorde dele continua valendo. A ficha de cada
cantor, em **Cantores**, mostra a posição, a média, as últimas notas, as quatro partes da nota e as
melhores músicas.

## Recordes

No fim de cada música, no máximo um por pessoa, o mais importante:

1. recorde da casa naquela música;
2. a maior nota da vida da pessoa;
3. a maior nota da pessoa naquela música.

A primeira nota não bate recorde nenhum, e empatar não é passar. Num dueto alternado ou em partes cada um
cantou só um pedaço da música, então não disputa o recorde dela.

## Duelo com um microfone só

Dois cantam um de cada vez, a música inteira cada um, e cada um tem a sua nota. O programa faz isso
sozinho quando os dois cairiam no mesmo microfone, e dá para escolher ao pôr na fila. A televisão chama o
segundo com a nota a bater. Se o segundo desiste, a nota do primeiro fica guardada e ninguém vence.

## Corrigir o histórico

Em **Placar › Apresentações**, quem opera pode:

- **trocar quem cantou**, quando outra pessoa pegou o microfone: a nota muda de dono, com ranking,
  recordes e competição;
- **apagar** a apresentação.

## Competições

Ficam em **Placar › Competições**. Até cinco podem valer ao mesmo tempo.

| | Pontos corridos | Mata-mata |
| --- | --- | --- |
| Quem participa | de 2 a 32; dá para entrar e sair no meio | de 2 a 32, sorteados na criação |
| O que vale | a soma das primeiras notas de cada um, de 1 a 10 músicas | duelos; quem vence segue |
| O que não vale | cantar em grupo | outra coisa que não seja o duelo do confronto |
| Acaba | quando todos cantaram, ou quando alguém encerra | na final |

- Uma música vale para a competição quando é escolhida a partir dela, ou marcada ao pôr na fila. A fila,
  a chamada e o resultado dizem o que está em jogo.
- **Nota com ressalva não elimina ninguém.** Se o microfone falhou, ou se deu empate, o duelo se repete.
- **Folgas.** Quando faltam pessoas para completar a chave, algumas passam direto na primeira fase, em
  lados diferentes dela.
- **Decidir fora do palco.** Quem opera pode dizer quem segue, se alguém foi embora, e desfazer um
  resultado enquanto a fase seguinte não foi decidida.
- Apagar o duelo que decidiu um confronto o reabre, se a chave ainda não andou.
- Mudar as regras da pontuação com uma competição valendo é possível, mas o painel avisa que só atinge
  quem ainda vai cantar.

Entre uma música e outra, a televisão reveza os cartazes da casa com o ranking da noite e com as
competições; quem acabou de vencer uma aparece primeiro.

## Onde está no código

`ScoreboardRepository` conta rankings, recordes e fichas; `CompetitionRepository` e `Bracket` montam a
classificação e a chave a partir do sorteio e das apresentações. A decisão de um confronto é gravada junto
com a apresentação, na mesma transação. O tópico `scoreboard` leva às telas as competições que estão
valendo, e o número `version` dele, que muda quando qualquer placar muda. Os endereços estão na
[API](api.md#competições).
