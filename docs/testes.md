# Testes

| Conjunto | O que verifica | Como rodar |
| --- | --- | --- |
| `tests/KaraokePro.Core.Tests` | formatos musicais, banco, busca, fila, planos de vídeo | `dotnet test` |
| `tests/KaraokePro.Audio.Tests` | reprodução, relógio, volume, troca de saída | `dotnet test` |
| `tests/KaraokePro.Server.Tests` | servidor de verdade por HTTP e WebSocket: permissões, palco, vídeos | `dotnet test` |
| `src/web/tests` | cálculo da letra, do vídeo e do CD+G | `npm test`, em `src/web` |
| `tests/e2e` | tablet, celular e televisão no navegador, contra o programa real | ver abaixo |
| `tests/janela` | janelas do Windows: painel, segundo monitor, segunda execução | só no CI |
| categoria `SomDeVerdade` | tocar e ouvir pelo Windows | ver [áudio](audio.md) |

Todos rodam a cada envio para a `main`, em Windows. O FFmpeg precisa estar no `PATH`.

## Ponta a ponta

```powershell
dotnet build src/KaraokePro.Console
cd src/web; npm run build; cd ../../tests/e2e
npm install
npm test
```

Usa o Chromium do Playwright, ou o navegador de `KARAOKE_NAVEGADOR` (`msedge`, `chrome`). Cada teste
abre aparelhos com cookies próprios e falha se algum deles registrar um erro no console. A queda de
rede é um intermediário TCP que se corta; a do servidor, o processo encerrado à força.

## Os dez testes obrigatórios

| | Situação | Onde |
| --- | --- | --- |
| 1 | um microfone USB | etapa 5 |
| 2 | dois microfones USB | etapa 5 |
| 3 | interface de áudio com dois canais | etapa 5 |
| 4 | microfone Bluetooth | etapa 5 |
| 5 | microfone desconectado durante uma música | etapa 5 |
| 6 | dois participantes cantando ao mesmo tempo | etapa 6 |
| 7 | dois participantes alternando | etapa 6 |
| 8 | perda de conexão do tablet | `tests/e2e/quedas.spec.ts` |
| 9 | reinicialização do servidor | `tests/e2e/quedas.spec.ts` |
| 10 | reprodução simultânea com análise vocal | etapa 5 |

Os microfones são simulados: o teste entrega ao programa o que o Windows entregaria. Nenhum aparelho
físico foi usado.
