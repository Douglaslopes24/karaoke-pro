# Pontuação

A nota compara o que o microfone ouviu com a melodia escrita da música. É uma conta só, sem sorteio:
as mesmas medidas dão sempre a mesma nota, e qualquer nota guardada pode ser refeita e conferida.

## De onde vem a melodia

De um arquivo UltraStar ou da trilha de melodia de um MIDI. Ela nunca é estimada a partir da gravação.
Música sem melodia toca normalmente e não recebe número: o tablet e a chamada na televisão avisam
antes, e a biblioteca do painel a marca como "sem nota".

Duas correções são feitas antes de comparar:

- **Afinação da gravação.** Muitas gravações não estão em lá 440 Hz. O programa mede o desvio ao
  preparar a música e o desconta: canta-se com a banda, não com o diapasão.
- **Acerto de tempo.** O mesmo que desloca a letra desloca a melodia.

## Do microfone ao ponto da música

A análise da voz ([áudio](audio.md#do-microfone-à-nota)) entrega uma medida a cada 10,7 ms, com a hora
em que o som entrou no microfone. `VoiceRecorder` descobre que ponto da música saía da caixa naquela
hora, já sem o atraso medido na calibração. Pausar não muda nada; voltar apaga o trecho e vale a
segunda vez; pular fica registrado.

O que sobra de atraso é procurado comparando a voz com a melodia, e só como um deslocamento igual para
a música inteira: até 120 ms se o microfone foi calibrado, até 450 ms se não foi. Quem canta fora do
tempo continua fora do tempo.

## A nota

| Parte | Peso | O que mede |
| --- | --- | --- |
| Afinação | 40 | quão perto do tom a voz ficou enquanto cantava |
| Precisão | 25 | quantas notas da melodia foram acertadas |
| Ritmo | 20 | entradas, trocas de nota e fins de frase na hora certa |
| Continuidade | 15 | frases inteiras e notas longas firmes |

- **Oitava não conta**: homem, mulher e criança cantam a mesma melodia cada um na sua.
- **Vibrato não é desafinar**: vale a altura média de um ciclo, que é a que se ouve.
- **Tolerância**, 30 centésimos de semitom de fábrica. Dentro dela a afinação é cheia; a nota conta
  como acertada até 2,2 vezes a tolerância, e a afinação zera em 4 vezes.
- **Ritmo não depende da afinação.** A troca de nota é o momento em que a voz muda de altura, esteja ou
  não no tom. Nota repetida sem respirar não tem entrada que se possa medir e fica de fora.
- **Cobertura.** Quem segue menos de 80% da melodia perde na mesma proporção. Sem isso, três notas
  certas e o resto calado dariam nota alta.
- **Duas vozes na música e uma pessoa cantando**: em cada trecho vale a parte que ela seguiu melhor.

O que dá cada jeito de cantar, medido com gravações de vozes reais de altura conhecida:

| Como cantou | Nota |
| --- | --- |
| certo | 97 |
| cada nota desviada, em média, 40 / 60 / 80 / 100 / 150 centésimos | 94 / 88 / 81 / 76 / 60 |
| sempre 50 / 100 centésimos fora do tom | 86 / 54 |
| entradas soltas, em média, 80 / 120 / 200 ms | 92 / 85 / 76 |
| uma nota só, do começo ao fim | 11 a 15 |
| outra música | 10 |
| falando | 6 a 7 |
| calado | sem nota |

## Quando não há nota

Nada é inventado. A música inteira fica sem avaliação (`unscored`) se a pontuação está desligada, se
não há melodia, se não há microfone ou se ela foi interrompida antes da última nota.

Com avaliação, cada microfone tem um grau de confiança:

| Grau | Quando | Efeito |
| --- | --- | --- |
| `reliable` | captura limpa | vale para recordes e rankings |
| `flagged` | faltou som em mais de 2% das notas, o som estourou em mais de 10% da voz, ou um trecho foi pulado ou repetido | mostra a nota com o aviso, fora dos recordes |
| `unreliable` | faltou mais de 10%, estourou mais de 30%, pulou mais de 10%, ou quase não houve voz | mostra o motivo no lugar do número |

Nota que não soou no microfone porque ele caiu não conta como erro de quem cantava.

## Dueto, duelo e grupo

A melodia é repartida entre os microfones pela mesma regra que pinta a letra (`VoicePlan`):

- **Alternado**: cada um responde só pelas suas linhas.
- **Juntos** e **duelo**: os dois cantam a melodia inteira, cada um com a sua nota.
- **Partes**: cada um segue a parte escrita para ele.
- **Grupo**: de 2 a 12 pessoas em volta de um microfone só. A nota é do grupo e fica no histórico; ninguém
  recebe nota própria, por isso ela não entra em [recordes nem rankings](placar.md#que-notas-contam).

A nota da dupla é a média das duas, na proporção da melodia que coube a cada uma.

Um microfone também ouve de longe a voz do outro. Se as duas medidas têm a mesma altura na mesma hora e
uma está 14 dB mais fraca, aquela voz não é de quem segura este microfone, e não vale pontos para ele.

Com **um microfone só**, a dupla recebe uma nota só. Não há como saber, com honestidade, quem cantou o
quê, e o programa não finge saber. No duelo a saída é outra: canta [um de cada vez](placar.md#duelo-com-um-microfone-só),
e cada um tem a sua nota.

## Durante a música

`PerformanceJudge` refaz a conta com o que já passou, no máximo a cada 400 ms e gastando no máximo um
décimo de um núcleo. Ele corre fora das linhas do som e da análise: se atrasar, atrasa o número na tela,
nunca a música. O número só aparece depois de umas oito notas cantadas.

No fim, espera a voz que ainda está a caminho, faz a conta definitiva e guarda. A espera é curta, a não
ser que o computador esteja ocupado e ainda haja som captado para analisar: aí ela vai até 8 segundos.

## Ver de onde a nota saiu

No tablet e no celular, **Placar** lista as apresentações, da mais nova para a mais antiga. Cada uma
abre o cartaz com a nota, as quatro partes e a comparação com a melodia:

- **Verso a verso**: a nota de cada linha da letra. Tocar numa barra abre a linha, com a voz desenhada
  sobre a melodia; tocar numa nota diz como ela foi cantada, a que distância do tom e da hora.
- **Na música inteira**: como as notas se espalharam em volta do tom e da hora certa. É o que mostra se
  a pessoa canta sempre um pouco baixo ou se erra para os dois lados.
- **Tabelas**: os mesmos números, sem gráfico.

Recordes, rankings e competições estão em [placar](placar.md).

Durante a música, tocar no nome dela na barra de baixo mostra a nota e as partes até ali. Com
`showLiveScore` desligada o número não aparece em tela nenhuma antes do fim.

## Conferir uma nota

Junto com cada apresentação ficam as medidas da voz, a melodia e as regras do dia (`AnalysisFile`, de 5
a 8 KB por minuto). São números: não há som gravado, nem como refazê-lo a partir deles.
`POST /api/performances/{id}/verify` refaz a conta e diz se bate; é o botão **Conferir**, no resultado e
no painel. `engine` é a versão da conta; se ela mudar numa atualização, a nota antiga continua como foi
dada.

## Configurações

Em **Painel › Pontuação** ou, no tablet de quem opera, **Mais › Pontuação**. As três exigências prontas
são só pares de tolerâncias:

| Exigência | Tom | Hora |
| --- | --- | --- |
| Tranquila | 45 centésimos | 120 ms |
| Normal | 30 | 80 |
| Exigente | 20 | 50 |

Uma mudança vale na hora, inclusive para a música que está tocando, que é recalculada desde o começo. As
notas já guardadas não mudam. Seção `scoring` de [`/api/settings`](api.md#configurações):

| Campo | De fábrica | Limites |
| --- | --- | --- |
| `enabled` | ligada | |
| `pitchWeight`, `accuracyWeight`, `rhythmWeight`, `continuityWeight` | 40, 25, 20, 15 | 0 a 100; vale a proporção |
| `pitchTolerance` | 30 centésimos | 10 a 80 |
| `rhythmTolerance` | 80 ms | 30 a 250 |
| `showNotes` | sim | a faixa de notas na televisão |
| `showLiveScore` | sim | o número durante a música |
