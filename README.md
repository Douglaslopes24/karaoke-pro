# Karaokê Pro

Sistema de karaokê para Windows. O computador guarda as músicas, toca, ouve os microfones e
calcula a pontuação; tablets e celulares no mesmo Wi-Fi controlam tudo pelo navegador; a
televisão, ligada por HDMI, mostra vídeo, letra e resultado. Funciona sem internet.

| Tela | Onde abre | Para quê |
| --- | --- | --- |
| Controle | tablet ou celular, em `http://karaoke.local` | escolher músicas, montar a fila, controlar a reprodução |
| Televisão | segundo monitor do PC, em tela cheia | letra sincronizada, vídeo, quem canta, pontuação |
| Painel | janela do Karaokê Pro no PC | assistente inicial, microfones, som, biblioteca, aparelhos, configurações |

## Instalar

**[Baixar o instalador](https://github.com/Douglaslopes24/karaoke-pro/releases/latest)**, para o Windows 10 ou
11 de 64 bits. Ele leva tudo junto, e atualizar não mexe nas músicas, nas pessoas nem no histórico:
[como instalar, atualizar e desinstalar](docs/instalador.md).

O instalador do último envio, ainda sem versão publicada, fica em *Actions*, dentro do *Compilar e testar*
mais novo, com o nome `instalador`.

## Situação

O projeto foi construído em etapas; cada uma só entrou na `main` depois de compilada e testada.

| Etapa | Situação |
| --- | --- |
| 1. Servidor local e comunicação de rede | pronta |
| 2. Controle no tablet e celular | pronta |
| 3. Biblioteca e reprodução musical | pronta |
| 4. Tela da televisão e letras sincronizadas | pronta |
| 5. Captura e processamento de voz | pronta |
| 6. Pontuação vocal | pronta |
| 7. Participantes, rankings, histórico e competições | pronta |
| 8. Efeitos de áudio e configurações | pronta |
| 9. Testes de estabilidade, desempenho e sincronização | pronta |
| 10. Instalador | pronta |

## Compilar

Precisa do [.NET SDK 10](https://dotnet.microsoft.com/download) e do [Node 22 ou mais novo](https://nodejs.org).

```powershell
./ferramentas/componentes.ps1   # FFmpeg e instrumentos, só na primeira vez
cd src/web
npm install
npm run build        # telas, em src/KaraokePro.Server/wwwroot
cd ../..
dotnet build
dotnet test
dotnet run --project src/KaraokePro.Desktop      # Windows, com janelas
dotnet run --project src/KaraokePro.Console      # qualquer sistema, só o servidor
./instalador/gerar.ps1                           # o instalador, em artifacts
```

O servidor de console mostra no terminal o endereço, o PIN e os links do painel e da televisão.
Para mexer nas telas com recarga automática, deixe-o rodando com `--porta 8123` e use `npm run dev`.
Os testes no navegador, com tablet, celular e televisão, estão em [testes](docs/testes.md).

## Organização

| Projeto | Responsabilidade |
| --- | --- |
| `src/KaraokePro.Core` | banco SQLite, biblioteca, formatos musicais, fila, participantes, configurações, relógio |
| `src/KaraokePro.Audio` | dispositivos de som, reprodução, sintetizador, captura e análise da voz |
| `src/KaraokePro.Scoring` | a nota: compara a voz medida com a melodia de referência |
| `src/KaraokePro.Server` | API HTTP, WebSocket, pareamento, permissões, descoberta na rede, palco |
| `src/KaraokePro.Desktop` | janelas do Windows, bandeja, segundo monitor, início automático |
| `src/KaraokePro.Console` | o mesmo servidor sem janelas |
| `src/web` | as três telas, em Preact e TypeScript |
| `instalador` | o assistente de instalação, a arte e as licenças dos componentes |
| `ferramentas` | músicas de demonstração, sala de ensaio com microfones simulados, componentes de terceiros |
| `tests` | testes automatizados |

Documentação técnica: [arquitetura](docs/arquitetura.md), [rede e segurança](docs/rede.md),
[API](docs/api.md), [biblioteca](docs/biblioteca.md), [áudio](docs/audio.md),
[pontuação](docs/pontuacao.md), [placar](docs/placar.md), [televisão](docs/televisao.md),
[testes](docs/testes.md), [desempenho](docs/desempenho.md) e [instalador](docs/instalador.md).

## Componentes de terceiros

O programa usa o [FFmpeg](https://ffmpeg.org) (LGPL 2.1, executado como programa separado) e o banco
de instrumentos [GeneralUser GS](https://schristiancollins.com/generaluser.php), de S. Christian
Collins. `ferramentas/componentes.ps1` baixa os dois com as respectivas licenças. A lista completa, com a
licença de cada componente, está em [instalador/licencas](instalador/licencas/LEIA-ME.txt) e vai junto com o
programa.
