# Áudio

## Do arquivo à caixa de som

```
 arquivo ─► decodificador ─► buffer de 5 s ─► volume ─► tom ─┬─► + vozes ─► proteção ─► WASAPI ─► caixa
            (FFmpeg ou        (linha própria)                │
             sintetizador)                                   └─► o que se desconta dos microfones
```

Do volume em diante tudo acontece na linha do dispositivo, em tempo real.

- **Formato interno**: 48 kHz, estéreo, ponto flutuante. Nenhuma frequência ou número de canais é
  presumido: o decodificador converte o arquivo e o Windows converte para o dispositivo.
- **FFmpeg** roda como processo separado. Um arquivo estragado derruba, no máximo, ele mesmo; a
  música sai do palco com uma explicação e a fila continua.
- **MIDI e KAR** são tocados por um sintetizador próprio (MeltySynth) com o banco de instrumentos que
  acompanha o programa. A trilha da melodia tem volume separado: a "melodia guia".
- **Volume igual**: as músicas da fila são medidas antes de tocar (ITU-R BS.1770) e corrigidas para
  a mesma intensidade.
- **Tom da música**: graves (abaixo de 120 Hz), agudos (acima de 5 kHz) e um equalizador de sete
  faixas, até 12 dB para cada lado. Faixas vizinhas se somam, então o programa resolve os ganhos para
  a curva passar pelos valores pedidos. O tom entra antes do ponto em que a análise guarda a música: o
  que se desconta dos microfones é o som que as caixas tocam de fato.
- **Proteção da saída**: olha 2 ms à frente e abaixa o volume antes do pico, para a soma não
  distorcer. A tela mostra quanto ela segurou.
- **Troca de saída**: se o dispositivo sair, a música continua contando o tempo e o programa volta
  para ele quando for ligado de novo; se a escolha é "padrão do Windows", acompanha o padrão.

## Que horas são na música

A letra e a pontuação precisam saber qual ponto da música está **saindo da caixa**, não qual já foi
entregue ao Windows. A placa informa quantos quadros tocou e em que instante; a partir disso cada
bloco recebe a hora em que vai soar (`StreamTimeline`), e `PositionTrack` guarda a relação entre as
duas escalas. Pausas, saltos e falhas entram nela como trechos, então a posição nunca é estimada
por um cronômetro à parte.

`stage.position` leva isso às telas: `ms` é o ponto da música em `at`, no relógio do servidor. O
servidor só publica de novo quando algo muda ou quando o desvio passa de 12 ms.

O atraso que a placa não conhece — televisão, receiver, caixa Bluetooth — é acertado em **Painel ›
Televisão › Imagem e som juntos**, com um [teste](televisao.md#teste-de-imagem-e-som), e entra na mesma
conta.

## Do microfone à nota

```
 dispositivo ─► um canal ─► ganho ─┬─► retorno nas caixas (opcional)
 (WASAPI, ASIO)  por microfone     └─► 24 kHz ─► corte de graves ─► desconto da música
                                        ─► redução de ruído ─► há voz? ─► nota (YIN) ─► VoiceFrame
```

Cada microfone tem o seu caminho inteiro, com linha de execução própria. Os sinais nunca são somados
antes da análise: dois canais de uma interface são dois microfones, e dois microfones USB também.

- **Dispositivos.** WASAPI compartilhado ou exclusivo e ASIO, que é opcional. O formato é o que o
  aparelho oferece, com qualquer frequência de amostragem e número de canais; a conversão é do
  programa.
- **Desconexão.** Se um some, a música e os outros seguem. Ele volta sozinho quando reaparece, mesmo
  em outra porta USB, onde o Windows lhe dá outra identidade: é reconhecido pelo nome, a menos que
  haja dois iguais.
- **Desconto da música.** O programa sabe o que as caixas tocam e retira isso do microfone com
  filtros adaptativos no domínio da frequência, que alcançam 256 ms de eco da sala. O atraso medido na
  calibração diz a eles onde procurar. São dois: o que vale aprende devagar e não se deixa levar por
  quem canta a mesma melodia que a banda toca; o outro aprende depressa e só toma o lugar do primeiro
  depois de provar, por meio segundo, que desconta bem melhor. É o que acontece quando o microfone é
  ligado no meio da música ou muda de lugar. Quanto da música vaza é medido nos primeiros instantes,
  para a primeira nota cantada já ser ouvida.
- **Redução de ruído.** Moderada: no máximo 12 dB por faixa. Nada aqui muda a altura da voz.
- **Nota.** YIN com FFT, a cada 10,7 ms, de 63 a 1300 Hz, com a clareza de cada medida. Um quadro
  (`VoiceFrame`) guarda só números: hora, nível, clareza e nota. Não dá para reconstruir a voz a
  partir dele, e o programa não grava áudio.
- **Quando.** Cada quadro leva a hora em que o som entrou no microfone, no mesmo relógio da música.

A captura fica aberta só enquanto faz falta: alguém no palco, a tela de medidores aberta em algum
aparelho ou uma voz ligada às caixas.

### Atraso

**Microfones › Medir** toca oito bipes e procura cada um no microfone. O resultado soma tudo o que os
drivers não contam: televisão, caixa Bluetooth, distância, receptor sem fio. Se os bipes discordam
entre si, o teste se repete uma vez; se continuarem discordando, não há medida, e a tela diz por quê.
O valor vale para o par microfone e saída.

### Avisos de qualidade

Mudo, entrada estourando, som falhando e análise atrasada aparecem no painel, no tablet e, quando um
microfone do palco cai, na televisão.

## Voz nas caixas

```
 ganho ─► corte abaixo de 80 Hz ─► microfonia ─► ruído ─► tom ─► gritos ─► volume ─┬──────────────► caixa
                                                                                   └─► eco ─► reverb ─┘
                                                                           (um conjunto para todas as vozes)
```

É um caminho separado do da análise, que recebe a voz antes dele. Nada aqui muda a nota
(`PerformanceTests.Voz_nas_caixas_com_todos_os_efeitos_nao_muda_a_nota`), e nenhum tratamento espera
pelo som que ainda vem, então nenhum acrescenta atraso.

A voz sai com o atraso somado da entrada e da saída, que a tela mostra. No modo compartilhado do
Windows isso passa de 40 ms e atrapalha quem canta. Uma mesa de som ou uma caixa com entrada de
microfone não tem esse atraso; sem elas, use o modo exclusivo ou o ASIO.

| Etapa | O que faz |
| --- | --- |
| Ruído | aprende o ruído do lugar e abaixa o microfone enquanto ninguém canta: 10 dB no leve, 24 dB no forte |
| Tom | graves, médios e agudos, um ajuste por microfone |
| Gritos | acima de −18 dB, cada 3 dB a mais viram 1; sempre ligado |
| Eco | repetições de 80 a 600 ms, cada uma com menos grave e menos agudo que a anterior |
| Reverb | dezesseis caminhos que se realimentam; o tamanho do lugar, de 0,4 a 5 s, é o tempo até o som cair 60 dB |

O eco e o reverb são um conjunto só, porque no palco todos cantam no mesmo lugar; cada microfone
escolhe quanto da sua voz vai para lá. Os lugares prontos (Seco, Estúdio, Sala, Palco, Catedral e
Videokê) são valores desses mesmos controles.

### Microfonia

O microfone ouve a própria voz nas caixas. Se ela volta mais forte do que saiu, cada volta aumenta a
anterior e vira apito. `HowlGuard` procura isso no som de cada microfone, a cada 10,7 ms.

**Como reconhece.** Não basta um tom puro que cresce: flauta, assobio e vogal fazem isso. O apito é o
mesmo som repetido a cada volta, sempre pelo mesmo tanto mais alto. `HowlEar` compara o último trecho
de cada tom com o anterior, para voltas de 64 a 320 ms, e só desconfia quando o aumento é constante.
Ficam de fora:

- o que tem harmônicos, ou é harmônico de alguém;
- o que as próprias caixas tocaram há pouco, naquela frequência e mais alto: é a música vazando;
- o que já surge alto, sozinho e crescendo devagar: um apito assim teria sido visto antes, ainda baixo.

**O que faz.** Corta só aquela frequência e espera a resposta: com o caminho cortado, o apito morre em
uma ou duas voltas. Se o tom continua, vem de alguém; o corte se desfaz e a frequência fica livre por
15 segundos. O primeiro corte dura 20 segundos e, se o apito volta, quatro vezes mais a cada vez, até
meia hora. São até oito cortes por microfone.

Se quatro frequências apitam em seis segundos, a voz também baixa 3 dB. Se um tom puro passa de −20 dB
por um segundo inteiro, a voz some das caixas por um instante: se ele morrer junto, era apito, e ela
volta 6 dB mais baixa. Depois sobe sozinha, 1 dB por segundo. O aviso aparece no painel e no tablet, e
o que o microfone captou durante o apito não conta como canto.

Nenhuma parte da proteção desafina a voz. Ela se desliga em **Som › Lugar das vozes**.

**O que foi medido**, com vozes gravadas, arranjos completos e salas simuladas:

| Situação | Resultado |
| --- | --- |
| dueto em 25 músicas, 12 minutos, com a música vazando a −26, −20 e −14 dB | nenhum engano |
| arranjos completos vazando no microfone aberto, 28 minutos | nenhum engano |
| canto e fala gravados, em 7 alturas e 3 volumes, 4,5 horas | 4 enganos por hora |
| assobios e notas longas de teste, 42 minutos | 44 enganos por hora |
| uma banda ao vivo entrando no microfone, 28 minutos | de 11 a 68 enganos por hora, conforme o volume |
| 11 salas que apitam, com 1 a 12 dB de volume a mais | o apito é cortado antes de passar de −28 dB |
| uma delas com 20 dB a mais | a voz precisa baixar; o apito soa alto por até 2,8 segundos |

Um engano tira das caixas uma faixa estreita da voz por 20 segundos. Para a nota, são dois ou três
décimos de segundo contados como som estourado, que só viram ressalva acima de 10% da música.

## Linhas de execução

| Linha | Prioridade | Pode esperar por |
| --- | --- | --- |
| Saída de som | "Pro Audio" do Windows | nada: sem travas, sem alocação |
| Captura, uma por dispositivo | "Pro Audio" do Windows | nada |
| Análise da voz, uma por microfone | acima do normal | um bloco |
| Decodificação | acima do normal | disco, FFmpeg |
| Medição das próximas músicas | baixa | tudo |

Se a decodificação atrasar, a saída toca silêncio, conta a falha e a posição da música espera junto:
a letra não anda sozinha.

Se a análise travar, a música e a captura continuam. Num computador ocupado ela pode ficar até dez
segundos para trás sem perder nada: o som captado espera na fila, o programa ainda se lembra do que saía
das caixas naquela hora, e a nota final espera a voz ser analisada. Além disso, descarta e avisa. Os
laços do programa são compilados já otimizados (`TieredCompilationQuickJitForLoops`), para a primeira
música da noite não ser a mais lenta.

A voz nas caixas, com todos os efeitos e a proteção contra microfonia, usa de 1,5% a 4% de um núcleo
por microfone; o tom da música, 0,6%.

## Testes com som de verdade

Os testes comuns usam dispositivos simulados com relógio controlado. Os da categoria
`SomDeVerdade` tocam e ouvem pelo Windows e precisam de uma saída ligada a uma entrada:

```powershell
$env:KARAOKE_SAIDA = 'VB-Audio Virtual Cable'      # parte do nome do dispositivo
$env:KARAOKE_ENTRADA = 'VB-Audio Virtual Cable'
dotnet test tests/KaraokePro.Audio.Tests --filter "Category=SomDeVerdade"
```

No CI eles rodam com um cabo de áudio virtual (`tests/som/cabo-virtual.ps1`), e o ASIO com o
FlexASIO (`tests/som/asio.ps1`, e `KARAOKE_ASIO` com parte do nome do driver). Em casa, serve um fio
P2 da saída à entrada.
