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

**Uma cópia por dia, e a volta sozinha.** Com o palco parado, o servidor copia o banco quando a última
cópia passa de 20 horas (`Housekeeping`), e guarda as quatro mais novas, separadas das que a pessoa pede
pelo painel. Se o programa abre e o banco está estragado, ele troca pela cópia boa mais recente, guarda o
arquivo estragado ao lado e conta isso no painel. Se o estrago acontece com o programa aberto, a música
continua e o painel pede para reiniciar.

**O som não espera o disco.** Volumes, efeitos e ajustes de microfone valem na hora, e só o último valor vai
para o banco, logo depois (`AppliesAtOnce`, em `SettingsStore`). Com o disco cheio, ou com outro programa
segurando o arquivo, ainda dá para baixar a música; o que faltou gravar é tentado de novo a cada dez
segundos e quando o programa fecha. As outras configurações só valem depois de gravadas, e a recusa diz
por quê. Reconhecer quem faz um pedido também não grava nada: quando cada aparelho apareceu fica na memória
e vai para o banco a cada dez minutos (`DeviceDirectory`).

**Nada morre calado.** Todo trabalho de fundo herda de `LastingService`: um erro inesperado vai para o
registro e o serviço recomeça em cinco segundos. O FFmpeg roda em processos separados, amarrados ao do
programa: se um morre ou o disco falha no meio da música, ele é reaberto no ponto em que parou, e se não
der a música termina sem virar nota baixa. Se o próprio servidor não consegue abrir, a janela diz
uma frase e o registro guarda a causa inteira. Se é a rede do Windows que não responde, ele abre mesmo
assim: o painel e a televisão não dependem dela.

**Dados fora da pasta do programa.** Banco, capas, certificados, registros e cópias ficam em
`%LOCALAPPDATA%\KaraokePro`. Atualizar ou reinstalar não toca neles. As músicas ficam nas pastas
que a pessoa escolher e nunca são movidas nem alteradas.

## Controle no tablet e no celular

`src/web/controle` é uma página só, em Preact. No tablet deitado há três áreas (trilho, cardápio e
fila sempre à vista); no celular, abas embaixo. A fila, os cantores e as listas chegam por tópicos
do WebSocket; o catálogo é lido em páginas de 60 músicas e relido quando `library.version` muda.

- **Ninguém perde o lugar.** A lista relida troca de uma vez, e a música que está no alto da tela fica na
  mesma altura. Se tantas entraram antes dela que a página já é outra, fica a lista que a pessoa estava
  vendo até ela voltar ao começo. A página seguinte vem depois da última música que o aparelho tem
  (`after`), e não de uma posição que mudou de dono. Numa leitura longa, o servidor avisa a cada 10 s.
- **Permissões.** Convidado escolhe músicas, cadastra cantores e altera só o que ele mesmo pediu ou
  cadastrou. Operador controla a fila, as listas e a reprodução. Quem decide é o servidor; a tela
  apenas deixa de mostrar o que não pode.
- **Endereço estável.** O QR Code leva o endereço por números, que funciona em qualquer aparelho.
  Se o aparelho também alcança `karaoke.local`, ele passa para lá já pareado, por um bilhete de uso
  único (`POST /api/session/handoff`).
- **Aplicativo instalado.** No iPad basta adicionar à Tela de Início. No Android a instalação exige
  endereço seguro, por isso o servidor tem um certificado próprio que o aparelho instala uma vez.
  O service worker guarda só a casca, para explicar quando o computador está desligado.

## O painel e o assistente inicial

`src/web/painel` é a cabine de som: uma página para cada assunto e, na primeira vez, um roteiro de seis
passos (músicas, som, microfones, atraso, televisão e tablet) montado com as mesmas peças dessas
páginas. Um passo está pronto quando a coisa funciona, não quando alguém aperta "Continuar": a pasta
tem músicas, a saída toca, o microfone responde, a televisão e o tablet entraram. Quem termina ou
dispensa o assistente grava `setup.isDone`, e ele fica em **Sistema** para quando a sala mudar.

As peças da mesa de som (medidores, volumes, tom, lugar das vozes, tira de cada microfone) moram em
`src/web/shared/ui` e são iguais no painel e no tablet. Quem mexe num deles vê o outro mudar, porque os
dois só mostram o que o servidor publicou.

## O palco

`StageService` é o único que decide o que toca. Pedidos de aparelhos, fim de música, troca de
dispositivo e contagem entram numa fila de comandos e são tratados um a um, então dois tablets
apertando "pular" ao mesmo tempo pulam uma música só.

```
 parado ──► chamando (contagem) ──► tocando ◄──► em pausa
   ▲              ▲                    │
   └── fila vazia └──── próxima ◄── resultado
```

`MicrophoneService` acompanha o palco e decide quem canta com qual microfone: primeiro o que a pessoa
pediu, depois o que é dela, depois um sem dono. A escolha fica congelada quando a música começa: quem
perder o seu no meio espera ele voltar, em vez de cantar no do outro.

`PerformanceJudge` acompanha o palco, compara cada voz com a melodia e guarda o resultado. O palco pergunta
a ele o que mostrar quando a música acaba: a nota, uma explicação curta ou nada, e aí a próxima entra na
hora. Como a nota é feita está em [pontuação](pontuacao.md).

No duelo com um microfone só, a mesma música sobe duas vezes ao palco, uma para cada pessoa (`turn`), e
as duas passadas viram uma apresentação.

A música sai da fila quando sobe ao palco e volta para o começo dela se for interrompida, se o
programa fechar ou se o computador desligar. Depois de reiniciar, nada toca até alguém pedir.

O que a televisão mostra em cada momento, e como a imagem acompanha o som, está em
[televisão](televisao.md). Rankings, recordes e competições saem das apresentações guardadas, sem
nenhum total gravado à parte: [placar](placar.md).

## Janelas do Windows

`DesktopApp` cuida do ícone ao lado do relógio e de duas janelas com WebView2:

- **Painel**: fechar a janela não encerra o karaokê. Ela nasce no monitor principal, ou no outro se a
  televisão estiver nele, com o tamanho corrigido pela ampliação do Windows. Quando não cabe, como num
  notebook pequeno, ocupa a tela toda: os botões ficam no pé da página.
- **Televisão**: sem bordas, no primeiro monitor que não seja o principal (ou no escolhido). Se o
  cabo HDMI sair, ela fecha; quando voltar, reabre no mesmo lugar. Enquanto está aberta, o Windows
  não apaga a tela.

Uma segunda execução apenas mostra o painel da primeira. Opções do executável: `--bandeja`,
`--tv`, as do [instalador](instalador.md) (`--encerrar`, `--iniciar-com-windows`) e as do servidor
(`--dados`, `--porta`, `--porta-https`, `--sem-https`, `--sem-descoberta`, `--web`).
