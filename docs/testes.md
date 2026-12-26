# Testes

| Conjunto | O que verifica | Como rodar |
| --- | --- | --- |
| `tests/KaraokePro.Core.Tests` | formatos musicais, banco, busca, fila, planos de vídeo, recordes, rankings, chave e classificação | `dotnet test` |
| `tests/KaraokePro.Audio.Tests` | reprodução, relógio, volume, troca de saída, captura, análise da voz, medida do atraso; filtros, eco, reverb e salas simuladas que apitam | `dotnet test` |
| `tests/KaraokePro.Scoring.Tests` | a conta da nota: cada critério, duetos, confiança, arquivo de análise | `dotnet test` |
| `tests/KaraokePro.Server.Tests` | servidor de verdade por HTTP e WebSocket: permissões, palco, vídeos, microfones, pessoas simuladas cantando até o resultado | `dotnet test` |
| `src/web/tests` | cálculo da letra, do vídeo e do CD+G; medidores; curvas e lugares prontos; textos e gráficos da nota; listas; textos das competições | `npm test`, em `src/web` |
| `tests/e2e` | tablet, celular, televisão e painel no navegador, contra o programa real: a festa, as quedas, a mesa de som e o assistente inicial | ver abaixo |
| `tests/janela` | janelas do Windows: painel, segundo monitor, segunda execução | só no CI |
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
tom, 120 ms atrasada), `calar 2`, `desligar usb`, `ligar usb`.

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
