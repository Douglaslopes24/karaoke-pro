# Televisão

A tela da televisão é uma página (`src/web/tv`) que o programa abre em tela cheia no segundo
monitor. Qualquer navegador da rede também serve: abra `/tv` e entre com o PIN. Ela só mostra; quem
decide o que está no palco é o servidor.

| Momento | O que aparece |
| --- | --- |
| Espera | cartazes de músicas da casa, próximos da fila, QR Code e PIN |
| Chamada | quem canta, a música e a contagem para começar |
| Apresentação | vídeo, disco CD+G ou fundo próprio; letra pintada no tempo; quem canta e quem vem depois |

## Imagem junto do som

O som sai pela placa do PC, e a imagem o segue. A corrente inteira:

1. A placa informa qual ponto da música está saindo da caixa ([áudio](audio.md)).
2. O servidor publica `{ ms, at, moving }`: o ponto da música num instante do relógio dele.
3. A página conhece a diferença entre o relógio dela e o do servidor, pela medida de menor ida e
   volta do último minuto.
4. Cada quadro é desenhado para o momento em que vai aparecer, não para o momento em que é feito.

A posição não é enviada a cada instante. Se a conexão cair, a letra e o vídeo continuam no tempo;
depois de 3 segundos aparece um aviso, que some sozinho na volta.

O atraso da própria televisão ao processar a imagem não é visível para o computador. Ele é
compensado em **Painel › Televisão › Adiantar a imagem**.

### Vídeo

O vídeo toca mudo e nunca manda no tempo. A cada quadro a página compara o carimbo dele com o ponto
da música:

| Afastamento | Correção |
| --- | --- |
| até 22 ms | nenhuma: ninguém percebe |
| até 400 ms | velocidade entre 0,92 e 1,08 até ficar a menos de 7 ms |
| mais que isso, por três quadros | salto, já contando o tempo que os saltos levam neste computador |

O ponto do vídeo soma `#VIDEOGAP`, dos arquivos UltraStar, e o tempo escrito no começo do arquivo:
muitos vídeos não começam em zero.

O teste `tests/e2e/palco.spec.ts` toca um vídeo com o número de cada quadro desenhado na imagem e
compara com a música sem usar nada do programa. Ele falha se a imagem típica estiver a 45 ms ou mais
do som, no começo, depois de pular, em pausa, ao continuar e depois de recarregar a página.

## Vídeos de qualquer formato

A tela conta ao servidor o que sabe mostrar (`POST /api/screen`) e ele escolhe o caminho mais curto:

1. **Original**, se a tela já entende.
2. **Copiar** para outra embalagem, sem mexer na imagem: segundos.
3. **Converter** para H.264, pela placa de vídeo quando há, ou VP8, que abre em todo lugar.

Isso acontece com as cinco próximas da fila, uma por vez e com prioridade baixa. Enquanto um vídeo
não fica pronto a música toca do mesmo jeito, com a letra sobre o fundo próprio, e ele entra no ponto
certo quando estiver. Se a tela disser que não conseguiu abrir, o servidor tenta o passo seguinte.

Os preparados ficam em `preparados/`, até 12 GB e deixando sempre 3 GB livres no disco. Saem os
usados há mais tempo, nunca os da fila.

## Letra

- Uma linha é a da vez, no alto; as próximas ficam abaixo, mais apagadas. A troca acontece um pouco
  antes de a linha ser cantada, para dar tempo de ler.
- A tinta avança sílaba por sílaba quando o arquivo traz esses tempos (UltraStar, KAR, LRC com
  palavras). Com tempo só por linha, ela atravessa a linha inteira.
- Depois de 4 segundos de silêncio a entrada é contada; numa pausa de 10 ou mais aparece quanto falta.
- A linha comprida é dividida no menor número de fileiras que cabe, com larguras parecidas.

### Quem canta cada linha

`VoicePlan` decide, e a pontuação usa a mesma regra.

| Apresentação | Música com uma voz | Música com duas vozes escritas |
| --- | --- | --- |
| Solo, duelo, grupo | todas as linhas | todas; se as vozes se sobrepõem, cada uma no seu lado |
| Dueto alternado | troca a cada duas linhas ou ao fim da estrofe | as partes escritas |
| Dueto junto | as duas pessoas em todas | idem; se as vozes se sobrepõem, as partes escritas |
| Dueto em partes | igual ao solo: não há partes para dividir | as partes escritas |

## Disco de karaokê (CD+G)

As imagens são desenhadas na página, a 300 pacotes por segundo da música: blocos, blocos com XOR,
moldura, rolagem, paleta e cor transparente. Voltar na música refaz o desenho desde o começo, então
qualquer ponto mostra a imagem certa.

## Quadro técnico

A tecla **D** mostra a conexão e a precisão do relógio, os quadros por segundo, o ponto da música e o
afastamento do vídeo em relação ao som.
