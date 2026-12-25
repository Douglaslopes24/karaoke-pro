# Biblioteca

## Pastas

A biblioteca é o conteúdo de uma ou mais pastas, escolhidas em **Painel › Biblioteca**. A primeira
é `Músicas\Karaokê Pro`. O servidor lê os arquivos, nunca os move nem altera.

- Copiou músicas para uma pasta: elas entram sozinhas alguns segundos depois do último arquivo.
- Tirou um pen drive: as músicas dele somem do cardápio e voltam, com histórico e favoritas, quando
  ele for ligado de novo. Se a letra da unidade mudar, a música continua sendo a mesma.
- Um arquivo com defeito não interrompe a leitura; ele aparece na lista de problemas com o motivo.

## O que é reconhecido

Arquivos da mesma pasta com o mesmo nome formam uma música: `Artista - Música.mp3`, `.lrc` e `.jpg`.

| Papel | Formatos |
| --- | --- |
| Som | MP3, WAV, FLAC, M4A, AAC, OGG, OPUS, WMA, AIFF, APE |
| Vídeo | MP4, MKV, WEBM, AVI, MOV, WMV, MPG |
| Letra na imagem | CDG (com o áudio ao lado, ou os dois dentro de um ZIP) |
| Letra com tempo | LRC (por linha ou por palavra), letra embutida no arquivo de áudio |
| Tudo junto | MIDI e KAR: música, letra e melodia |
| Referência de pontuação | UltraStar (TXT), MIDI ou KAR com a trilha da voz |

Título, artista, álbum, gênero, ano e capa vêm das etiquetas do arquivo. Sem elas, do nome: o
programa descobre de que lado do traço está o artista olhando a pasta inteira (o lado que se
repete), e a ordem pode ser fixada por pasta. Qualquer dado pode ser corrigido no painel; a correção
vale mais que o arquivo e sobrevive a novas leituras.

## Quando uma música vale pontos

Só com uma melodia de referência confiável. O motivo de uma música não valer aparece no painel.

- **UltraStar**: as notas do arquivo, com uma ou duas vozes.
- **MIDI e KAR**: a trilha da voz precisa se confirmar pela letra — as notas começam junto com as
  sílabas. Uma trilha só "parecida" é recusada. Duas trilhas numeradas ("Voz 1" e "Voz 2") formam
  um dueto escrito.
- **MIDI ao lado de uma gravação**: a melodia só vale se acompanhar a letra da gravação ou, sem
  letra, se a duração for praticamente a mesma. Um MIDI de outro arranjo daria notas injustas.

## Músicas de demonstração

O programa traz quatro músicas para testar letra, pontuação e dueto sem depender de arquivo nenhum.
As melodias são de domínio público; as letras também, ou foram escritas para o Karaokê Pro ("Ode à
Alegria"). `ferramentas/Demonstracao` é o gerador; um teste confere se os arquivos são os que ele
escreve. Podem ser desligadas em **Painel › Biblioteca**.
