# Testes

| Conjunto | O que verifica | Como rodar |
| --- | --- | --- |
| `tests/KaraokePro.Core.Tests` | formatos musicais, banco, busca, fila, planos de vídeo, recordes, rankings, chave e classificação | `dotnet test` |
| `tests/KaraokePro.Audio.Tests` | reprodução, relógio, volume, troca de saída, captura, análise da voz, medida do atraso; filtros, eco, reverb e salas simuladas que apitam | `dotnet test` |
| `tests/KaraokePro.Scoring.Tests` | a conta da nota: cada critério, duetos, confiança, arquivo de análise | `dotnet test` |
| `tests/KaraokePro.Server.Tests` | servidor de verdade por HTTP e WebSocket: permissões, palco, vídeos, microfones, pessoas simuladas cantando até o resultado, banco estragado e uma noite de tropeços | `dotnet test` |
| `src/web/tests` | cálculo da letra, do vídeo e do CD+G; medidores; curvas e lugares prontos; textos e gráficos da nota; listas; textos das competições | `npm test`, em `src/web` |
| `tests/e2e` | tablet, celular, televisão e painel no navegador, contra o programa real: a festa, as quedas, a mesa de som, o assistente inicial e a lista de músicas que cresce sem tirar ninguém do lugar | ver abaixo |
| `tests/janela` | janelas do Windows: painel inteiro na tela, televisão, segunda execução | só no CI |
| `tests/instalador` | o instalador num Windows que nunca viu o programa: instalar pelo assistente, atualizar com o karaokê aberto, desinstalar e voltar | só no CI; ver [instalador](instalador.md) |
| categoria `SomDeVerdade` | tocar e ouvir pelo Windows | ver [áudio](audio.md) |

Todos rodam a cada envio para a `main`, em Windows. O FFmpeg precisa estar no `PATH`.

## Ponta a ponta

```powershell
dotnet build src/KaraokePro.Console
dotnet build ferramentas/Ensaio
cd src/web; npm run build; cd ../../tests/e2e
npm install
npm test
```

Usa o Chromium do Playwright, ou o navegador de `KARAOKE_NAVEGADOR` (`msedge`, `chrome`). Cada teste
abre aparelhos com cookies próprios e falha se algum deles registrar um erro no console. A queda de
rede é um intermediário TCP que se corta; a do servidor, o processo encerrado à força. Um teste que
falha leva junto o que o servidor escreveu no terminal.

## Sala de ensaio

`ferramentas/Ensaio` é o servidor de verdade numa sala simulada: três dispositivos de entrada com
formatos diferentes, vozes que cantam a melodia da música do palco e uma caixa que vaza nos
microfones. Serve aos testes das telas e a quem quer ver o programa andando sem microfone nenhum.

```powershell
dotnet run --project ferramentas/Ensaio -- --porta 8123
```

Os comandos vão na entrada padrão, um por linha: `cantar 1 +40 120` (voz 1, 40 centésimos acima do
tom, 120 ms atrasada), `calar 2`, `desligar usb`, `ligar usb`, `limpar` (recolhe a memória sem uso).

## Noite de festa

Os testes de cada envio duram segundos. Dois programas à parte conferem o que só aparece com o tempo:

```powershell
cd tests/e2e
npm run noite -- --minutos 60 --aparelhos 40 --medidas medidas.csv
npm run gasto
```

`noite` é uma festa em tempo real: televisão, dois tablets, celular e painel abertos, dois microfones
cantando, dezenas de aparelhos ligados (dois deles travados, sem ler nada) e gente pausando, pulando,
trocando o som, saindo do Wi-Fi e puxando o cabo do microfone. O volume muda sem parar, e cada aparelho é
cronometrado até ficar sabendo. A cada minuto recolhe o que não tem mais uso e mede memória, linhas de
execução, arquivos abertos e a hora em que a letra é pintada na televisão. Reprova se algo cresce,
atrasa, não chega a alguém ou é registrado como erro. A mesma `--semente` repete a mesma noite.

`gasto` mede quanto o programa usa do computador, parado e cantando, e quantos quadros por segundo a
televisão mostra num processador várias vezes mais lento. Com `--musicas 50000`, cria uma biblioteca desse
tamanho e mede a leitura, as buscas, a rolagem no tablet e o tempo de abrir de novo. O que os dois
mostraram está em [desempenho](desempenho.md).

## Coisas que dão errado

| O que acontece | Onde |
| --- | --- |
| pausa, pulo, microfone que cai, caixa trocada, computador que dorme, arquivo que some, programa fechado: depois de cada um, a mesma voz tira a mesma nota | `NightTests` |
| banco estragado ao abrir, estragado durante o uso, sem espaço para gravar | `RecoveryTests` |
| disco cheio, ou banco preso por outro programa, na hora de baixar o som | `SettingsTests`, `MicrophoneTests.Com_o_disco_cheio_ainda_da_para_baixar_o_som_e_calar_um_microfone` e `RecoveryTests.Com_outro_programa_segurando_o_banco_quem_esta_na_festa_ainda_manda` |
| programa morto à força enquanto grava | `tests/e2e/quedas.spec.ts` |
| rede do Windows que não responde, programa que não consegue abrir: o motivo fica no registro e nada fica preso | `NetworkTests`, `ShutdownTests` |
| programa antigo diante de dados de uma versão mais nova | `DatabaseTests.Dados_de_uma_versao_mais_nova_nao_sao_abertos_nem_alterados` |
| arquivo que some ou disco que falha no meio da música | `PlayerTests`, `StageTests` |
| placas de som com relógios que se afastam | `CaptureTests.Caixa_e_microfone_com_relogios_que_se_afastam_nao_tiram_nada_do_lugar` |
| aparelho que dorme e acorda com outra hora | `src/web/tests/clock.test.ts` |
| aparelho que manda mensagens sem parar, ou não lê as que recebe | `RealtimeTests` |
| músicas que chegam enquanto alguém rola a lista | `tests/e2e/biblioteca.spec.ts` |
| noite longa, com centenas de apresentações já encerradas | `PerformanceTests.Apresentacao_encerrada_sai_da_memoria` e `npm run noite` |
| dezenas de milhares de músicas | `CatalogTests.Busca_continua_rapida_com_vinte_mil_musicas` e `npm run gasto -- --musicas 50000` |

O disco cheio também foi conferido à mão, num disco pequeno e cheio de verdade: a música segue até o fim,
os aparelhos recebem a explicação e a nota é gravada assim que volta a haver espaço.

## Os dez testes obrigatórios

| | Situação | Onde |
| --- | --- | --- |
| 1 | um microfone USB | `CaptureTests.Um_microfone_USB_e_ouvido_no_formato_que_ele_tiver` |
| 2 | dois microfones USB | `CaptureTests.Dois_microfones_USB_ao_mesmo_tempo_nao_se_misturam` |
| 3 | interface de áudio com dois canais | `CaptureTests.Interface_com_dois_canais_e_um_dispositivo_e_dois_microfones` |
| 4 | microfone Bluetooth | `CaptureTests.Microfone_Bluetooth_com_qualidade_de_telefone_atraso_e_entregas_irregulares` |
| 5 | microfone desconectado durante uma música | `CaptureTests.Microfone_desconectado_durante_a_musica_nao_para_nada_e_volta_sozinho`, `PerformanceTests.Microfone_que_cai_no_meio_marca_a_nota_e_nao_prejudica_o_outro` e `tests/e2e/microfones.spec.ts` |
| 6 | dois participantes cantando ao mesmo tempo | `PerformanceTests.No_duelo_cada_um_tem_a_propria_nota_e_vence_quem_canta_melhor` e `PerformanceTests.Com_duas_partes_escritas_cada_microfone_segue_a_sua` |
| 7 | dois participantes alternando | `PerformanceTests.Alternando_cada_um_so_responde_pelas_suas_linhas` |
| 8 | perda de conexão do tablet | `tests/e2e/quedas.spec.ts` |
| 9 | reinicialização do servidor | `tests/e2e/quedas.spec.ts` |
| 10 | reprodução simultânea com análise vocal | `CaptureTests.Musica_e_dois_microfones_ao_mesmo_tempo_com_a_musica_vazando` e `CaptureTests.Analise_travada_nao_para_a_musica_nem_a_captura` |

Os microfones são simulados: o teste entrega ao programa o que o Windows entregaria. A categoria
`SomDeVerdade` toca e ouve pelo Windows de verdade, com um cabo virtual no lugar do microfone.
Nenhum aparelho físico foi usado.
