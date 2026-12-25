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

## Linhas de execução

| Linha | Prioridade | Pode esperar por |
| --- | --- | --- |
| Saída de som | "Pro Audio" do Windows | nada: sem travas, sem alocação |
| Decodificação | acima do normal | disco, FFmpeg |
| Medição das próximas músicas | baixa | tudo |

Se a decodificação atrasar, a saída toca silêncio, conta a falha e a posição da música espera junto:
a letra não anda sozinha.

## Testes com som de verdade

Os testes comuns usam dispositivos simulados com relógio controlado. Os da categoria
`SomDeVerdade` tocam e ouvem pelo Windows e precisam de uma saída ligada a uma entrada:

```powershell
$env:KARAOKE_SAIDA = 'VB-Audio Virtual Cable'      # parte do nome do dispositivo
$env:KARAOKE_ENTRADA = 'VB-Audio Virtual Cable'
dotnet test tests/KaraokePro.Audio.Tests --filter "Category=SomDeVerdade"
```

No CI eles rodam com um cabo de áudio virtual (`tests/som/cabo-virtual.ps1`). Em casa, serve um fio
P2 da saída à entrada.
