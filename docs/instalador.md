# Instalador

`KaraokePro-Instalador-1.0.0.exe` leva tudo o que o programa usa: o .NET, o FFmpeg, o banco de
instrumentos e as telas. Serve para o Windows 10 (da versão 1607 em diante) e o 11, de 64 bits, e
funciona sem internet.

## Para quem instala

Abra o arquivo e siga o assistente: a pasta, os atalhos e pronto. O instalador não tem assinatura
digital paga, então o Windows pergunta antes de abrir um arquivo baixado da internet: **Mais informações**
e depois **Executar assim mesmo**. Se ele [bloquear sem perguntar](#se-o-windows-11-bloquear-sem-perguntar), é
outra proteção.

| O que ele faz | Por quê |
| --- | --- |
| copia o programa para `Arquivos de Programas\Karaoke Pro` | fora do alcance de outros programas |
| põe o Karaokê Pro no menu Iniciar e, se quiser, na área de trabalho | |
| liga o início com o Windows, se quiser | para o computador que fica pronto para a festa; também muda no painel |
| libera o programa no firewall, só para aparelhos da mesma rede | sem isso o tablet não entra |
| instala o WebView2, se faltar | é o navegador das janelas do programa; já vem no Windows 11 e em quase todo Windows 10 |

O WebView2 é a única parte que vem da internet, porque é a Microsoft que o distribui e atualiza. Sem ele
o programa funciona, com o painel no navegador, e a tela da televisão se abre por ali, em outra aba.

**Atualizar** é abrir o instalador novo. Ele fecha o karaokê se estiver aberto, troca os arquivos e o abre
de novo. Músicas, pessoas, histórico, recordes e ajustes ficam em outras pastas e não são tocados; antes
de mudar a estrutura do banco, o programa guarda uma cópia dele. Um instalador mais antigo que o programa
não instala por cima.

**Desinstalar** é pelo próprio Windows, em Aplicativos instalados. O desinstalador pergunta se guarda os
dados da festa, e a resposta de quem não lê é guardar. As músicas ficam sempre.

### Se o Windows 11 bloquear sem perguntar

É o **Controle Inteligente de Aplicativos**, que vem ligado em alguns computadores com Windows 11. Ele barra
programas sem assinatura e [não abre exceção para um só](https://support.microsoft.com/pt-br/windows/security/threat-malware-protection/smart-app-control-frequently-asked-questions).
Fica em **Segurança do Windows**, na parte de controle de aplicativos e do navegador. Desligá-lo tira essa
proteção do computador inteiro, e a escolha é de quem o usa; ligado de novo, ele volta a barrar o karaokê. O
que resolve de vez é assinar o programa com um certificado digital.

## Para quem administra

```powershell
KaraokePro-Instalador-1.0.0.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /TASKS="atalho,iniciar" /LOG="C:\instalacao.log"
```

| Opção | |
| --- | --- |
| `/TASKS="atalho,iniciar"` | atalho na área de trabalho e início com o Windows; numa atualização, vale o que já estava escolhido |
| `/DIR="D:\Karaoke Pro"` | outra pasta: vazia, ou que ainda não exista |
| `unins000.exe /VERYSILENT /SUPPRESSMSGBOXES` | desinstala e guarda os dados |
| `unins000.exe /VERYSILENT /SUPPRESSMSGBOXES /APAGARDADOS=sim` | desinstala e apaga os dados |

Instalar devolve 0; recusar uma versão mais antiga, 1. Se o karaokê estava aberto, volta sozinho na
bandeja.

## Como é feito

`instalador/gerar.ps1` monta tudo, num computador com Windows, PowerShell 7, o SDK do .NET e o Node:

```powershell
./ferramentas/componentes.ps1
./instalador/gerar.ps1                     # artifacts/KaraokePro-Instalador-1.0.0.exe
./instalador/gerar.ps1 -SemPublicar -Versao 1.0.1    # o mesmo programa, para experimentar uma atualização
```

1. Compila as telas e publica o programa com o .NET junto, já traduzido para o processador
   (`PublishReadyToRun`), para abrir depressa.
2. Reúne as licenças em `licencas`. Um componente novo que não esteja em `instalador/licencas/LEIA-ME.txt`
   para a montagem: quem distribui um componente distribui também a licença dele.
3. Anota em `arquivos.txt` tudo o que será instalado.
4. Baixa o [Inno Setup](https://jrsoftware.org/isinfo.php), conferido pela soma, e o instalador do WebView2,
   conferido pela assinatura da Microsoft, e compila `instalador/karaokepro.iss`.

Escolhas que não se veem:

- **Fechar é um pedido.** O instalador chama `KaraokePro.exe --encerrar`, que fecha o programa como a
  bandeja fecharia, com o banco em ordem. O Windows só entra em cena se ele não responder.
- **Nada velho fica para trás.** Os arquivos das telas mudam de nome a cada versão. O que está na lista da
  versão anterior e não está na da nova é apagado; o que ninguém instalou, não.
- **Só numa pasta própria.** Misturado com arquivos dos outros, o programa não poderia ser atualizado nem
  desinstalado com segurança, então uma pasta que já tem outra coisa é recusada.
- **O "não" de antes não vale para sempre.** Quem negou acesso na pergunta do firewall ficou com uma regra
  que bloqueia o programa. Ela é trocada pela do instalador.
- **Os dados não voltam no tempo.** Um banco de uma versão mais nova não é aberto por uma mais antiga, que
  gravaria numa estrutura que não conhece.

A arte do assistente é desenhada em `instalador/arte/arte.html` e fotografada por `gerar.mjs` nos tamanhos
que o Windows usa de 100% a 250%.

## Como é testado

A cada envio, `tests/instalador/conferir.ps1` usa o instalador num Windows que nunca viu o programa:
clica nas páginas do assistente, abre o karaokê, cadastra uma pessoa, põe uma música na pasta, atualiza com
ele aberto, tenta voltar para uma versão antiga, conserta um arquivo apagado, desinstala guardando os dados,
instala de novo, acha tudo e desinstala apagando. Em cada passo confere arquivos, atalhos, firewall, início
com o Windows, a lista de programas, os dados e as músicas.

## Publicar uma versão

Mude `VersionPrefix` em `Directory.Build.props` e a `version` de `src/web/package.json`. Depois crie a marca,
com `v` e o número: na página do GitHub, em *Releases › Draft a new release*, ou com `git tag v1.0.1` e
`git push origin v1.0.1`. Quando todos os testes passam, o instalador entra sozinho na página da versão.
