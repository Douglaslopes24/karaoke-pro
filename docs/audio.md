# Áudio

## Do arquivo à caixa de som

```
 arquivo ─► decodificador ─► buffer de 5 s ─► volume ─► limitador ─► WASAPI ─► caixa
            (FFmpeg ou        (linha própria)  (linha do dispositivo, tempo real)
             sintetizador)
```

- **Formato interno**: 48 kHz, estéreo, ponto flutuante. Nenhuma frequência ou número de canais é
  presumido: o decodificador converte o arquivo e o Windows converte para o dispositivo.
- **FFmpeg** roda como processo separado. Um arquivo estragado derruba, no máximo, ele mesmo; a
  música sai do palco com uma explicação e a fila continua.
- **MIDI e KAR** são tocados por um sintetizador próprio (MeltySynth) com o banco de instrumentos que
  acompanha o programa. A trilha da melodia tem volume separado: a "melodia guia".
- **Volume igual**: as músicas da fila são medidas antes de tocar (ITU-R BS.1770) e corrigidas para
  a mesma intensidade. O limitador impede que a soma distorça.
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

O atraso que a placa não conhece — televisão, receiver, caixa Bluetooth — é ajustado em
**Painel › Som** e entra na mesma conta.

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

### Voz nas caixas

O PC pode devolver a voz às caixas, mas ela sai com o atraso somado da entrada e da saída, que a tela
mostra. No modo compartilhado do Windows isso passa de 40 ms e atrapalha quem canta. Uma mesa de som
ou uma caixa com entrada de microfone não tem esse atraso; sem elas, use o modo exclusivo ou o ASIO.

### Avisos de qualidade

Mudo, entrada estourando, som falhando e análise atrasada aparecem no painel, no tablet e, quando um
microfone do palco cai, na televisão.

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
