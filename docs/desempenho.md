# Desempenho

O que o programa gasta, medido com `npm run gasto` e `npm run noite` (em `tests/e2e`), e as escolhas que
levaram a esses números. As medidas são de um servidor alugado, sem placa de vídeo: quatro núcleos de um
Xeon de 2,1 GHz com AVX2. Nenhum computador de casa foi medido; servem para comparar uma versão com outra
e para saber onde o tempo vai.

## O servidor

| Situação | Processador (100% = um núcleo) | Memória |
| --- | --- | --- |
| aberto, sem ninguém | 1,7% | 127 MB |
| aberto, com a televisão e um tablet | 3,3% | 139 MB |
| tocando, sem microfone | 4% | 186 MB |
| duas vozes avaliadas e com efeitos nas caixas | 12,5% | 235 MB |

O servidor atende meio segundo depois de aberto. A memória acompanha o cache do processador, porque o
.NET deixa acumular mais quando ele é grande; com o de um computador comum (8 MB), duas vozes ficam
entre 150 e 170 MB.

Quanto custa cada voz, em porcentagem de um núcleo:

| Parte | Custo |
| --- | --- |
| análise inteira | 1,7% |
| — desconto da música que vaza das caixas | 0,75% |
| — altura da voz (YIN) | 0,35% |
| — redução de ruído | 0,16% |
| voz nas caixas, com todos os efeitos | 1,4% |
| — proteção contra microfonia | 0,3% |

A análise usa as instruções vetoriais que o processador tiver. Sem AVX, como nos Celeron mais simples,
ela passa a 1,85%.

## A televisão

A 60 quadros por segundo, cada quadro tem 16,7 ms para ficar pronto. O navegador foi atrasado de
propósito para imitar computadores mais lentos:

| Cena | Normal | 4 vezes mais lento | 6 vezes mais lento |
| --- | --- | --- | --- |
| duelo com letra, melodia e notas | 2 ms | 7 ms | 11 ms |
| vídeo com letra e nota | 1,8 ms | — | 8 ms |
| esperando a próxima música | 0,5 ms | — | 2,2 ms |

Em nenhum caso um quadro se perdeu.

## A biblioteca

Com 50 mil músicas de meio minuto, em MIDI, num disco rápido:

| | |
| --- | --- |
| ler tudo pela primeira vez | 36 s, com dois núcleos e 470 MB de memória |
| uma busca durante essa leitura | 23 ms; a mais demorada, 82 ms |
| página inicial do tablet | 68 ms |
| primeira página da lista, a seguinte e a última | 17, 8 e 51 ms |
| procurar por três letras e por um título inteiro | 49 e 5 ms |
| rolar as músicas num tablet 6 vezes mais lento | 37 quadros por segundo |
| rolar os artistas nesse mesmo tablet | 33 quadros por segundo |
| abrir o programa de novo | no ar em 2,4 s, com as pastas conferidas em 4,9 s |
| tamanho do banco | 524 MB |

O que faz diferença:

- **Primeiro a página, depois os detalhes.** A busca acha os números das músicas da página sem juntar
  tabelas e só então lê título, artista e referência dessas poucas.
- **Continuar de onde parou.** Rolando a lista, a página seguinte começa depois da última música, e custa o
  mesmo no começo e no fim.
- **Avisar com calma.** Durante uma leitura longa os aparelhos sabem das novidades a cada 10 segundos, e
  não a cada pasta: antes, um tablet fazia mais de mil pedidos numa leitura dessas.
- **Desenhar só o que se vê.** As linhas fora da tela não são desenhadas (`content-visibility`), e as que já
  foram não são refeitas quando a lista cresce.

## Uma noite inteira

Uma hora de festa em tempo real, com 40 aparelhos ligados, cinco telas abertas e dois microfones cantando,
enquanto gente pausa, pula, recomeça, troca o som, sai do Wi-Fi e puxa o cabo do microfone. Foram 87
músicas, e em nenhuma faltou som:

| | aos 10 minutos | aos 60 minutos |
| --- | --- | --- |
| memória do servidor | 367 MB | 364 MB |
| — em uso | 58 MB | 57 MB |
| linhas de execução | 33 | 34 |
| arquivos e conexões abertos | 325 | 328 |
| memória da tela da televisão | 3,1 MB | 3,3 MB |
| memória da tela do tablet | 3,3 MB | 3,5 MB |

O que um aparelho muda aparece nos outros em 3 ms. Noutra festa, de 15 minutos, com o volume mudando sem
parar, o mais demorado de 1.105 ajustes levou 18 ms. A letra foi pintada no máximo 16 ms fora da hora.

## Como medir

```powershell
cd tests/e2e
npm run gasto                        # servidor e televisão, uns dois minutos
npm run gasto -- --musicas 50000     # a biblioteca enorme, uns três minutos
npm run noite -- --minutos 60 --medidas medidas.csv
```

O programa precisa estar compilado em `Release`. Nos primeiros minutos o .NET ainda está otimizando o
código, e os números são maiores.
