# Arquitetura

## Visão geral

```
 tablet / celular ──┐                         ┌── televisão (WebView2, 2º monitor)
                    ├── HTTP + WebSocket ──►  │
 painel (WebView2) ─┘      KaraokePro.Server ─┘
                                 │
                 ┌───────────────┼────────────────┐
            KaraokePro.Core  KaraokePro.Audio  KaraokePro.Scoring
            banco, biblioteca  captura, saída    pontuação
```

Um único processo, `KaraokePro.exe`, hospeda o servidor e as janelas. As três telas são páginas web
servidas por ele mesmo; não existe lógica de karaokê no navegador. Fechar o painel ou a televisão
não interrompe o servidor.

`KaraokePro.Server` é uma biblioteca: a casca do Windows, o executável de console e os testes
hospedam exatamente o mesmo código.

## Decisões

**Servidor é a única fonte da verdade.** Os aparelhos pedem mudanças pela API e recebem o estado
pelo WebSocket. Nenhum aparelho guarda estado próprio, então uma queda de conexão, uma troca de
tablet ou um reinício do servidor não deixam ninguém dessincronizado.

**Estado completo, não diferenças.** Cada assunto (aparelhos, fila, reprodução) é um tópico. A cada
mudança o servidor envia o estado inteiro do tópico com um número de revisão. Quem reconecta recebe
tudo de novo. Se um aparelho está lento, os estados intermediários são descartados e ele recebe só
o mais novo.

**Um relógio só.** Áudio, captura, letra e pontuação usam o mesmo relógio monotônico do processo
(`IMonotonicClock`, o QPC do Windows). Os navegadores estimam a diferença até ele por uma troca de
mensagens com carimbo de tempo.

**Banco SQLite com migrações.** Cada mudança de estrutura é um arquivo numerado em
`KaraokePro.Core/Data/Migrations`. Antes de migrar um banco com dados, o servidor grava uma cópia
em `copias/`. Uma migração publicada nunca é editada.

**Dados fora da pasta do programa.** Banco, capas, certificados, registros e cópias ficam em
`%LOCALAPPDATA%\KaraokePro`. Atualizar ou reinstalar não toca neles. As músicas ficam nas pastas
que a pessoa escolher e nunca são movidas nem alteradas.

## Janelas do Windows

`DesktopApp` cuida do ícone ao lado do relógio e de duas janelas com WebView2:

- **Painel**: fechar a janela não encerra o karaokê.
- **Televisão**: sem bordas, no primeiro monitor que não seja o principal (ou no escolhido). Se o
  cabo HDMI sair, ela fecha; quando voltar, reabre no mesmo lugar. Enquanto está aberta, o Windows
  não apaga a tela.

Uma segunda execução apenas mostra o painel da primeira. Opções do executável: `--bandeja`,
`--tv`, `--encerrar`, além das opções do servidor (`--dados`, `--porta`, `--porta-https`,
`--sem-https`, `--sem-descoberta`, `--web`).
