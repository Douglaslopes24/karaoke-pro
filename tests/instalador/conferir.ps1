# Instala, atualiza e desinstala o Karaokê Pro de verdade, clicando no assistente como uma pessoa, e confere
# no Windows o que cada passo promete. Roda como administrador, num computador que ainda não tem o programa.
param(
    [Parameter(Mandatory)][string] $Instalador,
    # O mesmo programa com um número de versão menor, para haver o que atualizar.
    [Parameter(Mandatory)][string] $Anterior,
    # Pasta das fotos e dos registros.
    [Parameter(Mandatory)][string] $Saida,
    # Repete as fotos no registro, para quem não tem como baixar os arquivos.
    [switch] $Mostrar
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
. (Join-Path $PSScriptRoot '../janela/fotografar.ps1')
$Instalador, $Anterior = (Resolve-Path $Instalador, $Anterior).Path
New-Item -ItemType Directory -Force $Saida | Out-Null
$Saida = (Resolve-Path $Saida).Path

$nome = 'Karaokê Pro'
$pasta = Join-Path $env:ProgramFiles 'Karaoke Pro'
$exe = Join-Path $pasta 'KaraokePro.exe'
$dados = Join-Path $env:LOCALAPPDATA 'KaraokePro'
$banco = Join-Path $dados 'karaokepro.db'
$musica = Join-Path ([Environment]::GetFolderPath('MyMusic')) "$nome\Valsa da casa.flac"
$noMenu = Join-Path ([Environment]::GetFolderPath('CommonPrograms')) "$nome.lnk"
$naMesa = Join-Path ([Environment]::GetFolderPath('CommonDesktopDirectory')) "$nome.lnk"
$inicio = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$ficha = 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{6E260819-D7BE-4399-9CB3-395C1F37773C}_is1'

Add-Type @'
using System;
using System.Runtime.InteropServices;
using System.Text;

public static class Botoes
{
    private const uint Clique = 0x00F5; // BM_CLICK

    private delegate bool Visita(IntPtr janela, IntPtr nada);

    [DllImport("user32.dll")] private static extern bool EnumWindows(Visita visita, IntPtr nada);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr janela, Visita visita, IntPtr nada);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr janela);
    [DllImport("user32.dll")] private static extern bool IsWindowEnabled(IntPtr janela);
    [DllImport("user32.dll")] private static extern bool PostMessageW(IntPtr janela, uint mensagem, IntPtr a, IntPtr b);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(IntPtr janela, StringBuilder texto, int tamanho);

    public static IntPtr Achar(string janela, string botao)
    {
        var achado = IntPtr.Zero;
        EnumWindows((mae, _) =>
        {
            if (IsWindowVisible(mae) && Texto(mae) == janela)
            {
                EnumChildWindows(mae, (filha, __) =>
                {
                    if (IsWindowVisible(filha) && IsWindowEnabled(filha) && Texto(filha).Replace("&", "") == botao)
                    {
                        achado = filha;
                    }

                    return achado == IntPtr.Zero;
                }, IntPtr.Zero);
            }

            return achado == IntPtr.Zero;
        }, IntPtr.Zero);
        return achado;
    }

    public static void Apertar(IntPtr botao) => PostMessageW(botao, Clique, IntPtr.Zero, IntPtr.Zero);

    private static string Texto(IntPtr janela)
    {
        var texto = new StringBuilder(200);
        GetWindowTextW(janela, texto, texto.Capacity);
        return texto.ToString();
    }
}
'@

function Etapa([string] $titulo) {
    $script:etapa = $titulo
    Write-Host "`n$titulo"
}

function Guardar-Foto([string] $foto) {
    Fotografar $Saida $foto
    if ($Mostrar) {
        $memoria = New-Object IO.MemoryStream
        $imagem = [System.Drawing.Image]::FromFile((Join-Path $Saida "$foto.png"))
        $imagem.Save($memoria, [System.Drawing.Imaging.ImageFormat]::Jpeg)
        $imagem.Dispose()
        $texto = [Convert]::ToBase64String($memoria.ToArray())
        for ($i = 0; $i -lt $texto.Length; $i += 4000) {
            Write-Host "FOTO $foto $($texto.Substring($i, [Math]::Min(4000, $texto.Length - $i)))"
        }
    }
}

function Falhar([string] $mensagem) {
    Guardar-Foto 'falha'
    Get-ChildItem $Saida -Filter '*.log' | Sort-Object LastWriteTime | Select-Object -Last 1 | Get-Content -Tail 80 | Write-Host
    Get-Registro | Select-Object -Last 40 | Write-Host
    Write-Host "::error title=Instalador::$etapa`: $mensagem"
    exit 1
}

function Conferir([string] $promessa, [scriptblock] $prova, [int] $segundos = 0) {
    $limite = (Get-Date).AddSeconds($segundos)
    while (-not (& $prova)) {
        if ((Get-Date) -ge $limite) {
            Falhar "não é verdade que $promessa"
        }

        Start-Sleep -Milliseconds 300
    }

    Write-Host "  $promessa"
}

# Abre o assistente e devolve o processo. As opções só mudam o que já vem marcado.
function Abrir-Assistente([string] $programa, [string] $registro, [string[]] $opcoes = @()) {
    Start-Process $programa -ArgumentList (@("/LOG=`"$Saida\$registro.log`"") + $opcoes) -PassThru
}

function Apertar([string] $botao, [string] $foto, [int] $segundos = 30) {
    Conferir "a página mostra o botão $botao" { $script:achado = [Botoes]::Achar($nome, $botao); $achado -ne [IntPtr]::Zero } $segundos
    Start-Sleep -Milliseconds 700
    Guardar-Foto $foto
    [Botoes]::Apertar($achado)
}

# Sem perguntas, como faria um administrador. O código de saída fica em $codigo.
function Em-Silencio([string] $programa, [string] $registro, [string[]] $opcoes = @()) {
    $processo = Start-Process $programa -ArgumentList (@('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=`"$Saida\$registro.log`"") + $opcoes) -PassThru
    if (-not $processo.WaitForExit(240000)) {
        Falhar 'o instalador não terminou em quatro minutos'
    }

    # O desinstalador continua numa cópia dele mesmo, porque precisa apagar o original.
    Conferir 'ele terminou' { -not (Get-Process '_unins*' -ErrorAction SilentlyContinue) } 60
    $script:codigo = $processo.ExitCode
}

function Get-Registro {
    Get-ChildItem (Join-Path $dados 'registros') -ErrorAction SilentlyContinue | Get-Content -ErrorAction SilentlyContinue
}

function Get-Karaoke {
    Get-Process 'KaraokePro' -ErrorAction SilentlyContinue
}

function Test-NoAr {
    $linha = Get-Registro | Select-String 'no ar em http://[^:/\s]+(:\d+)?' | Select-Object -Last 1
    if (-not $linha -or -not (Get-Karaoke)) {
        return $false
    }

    try {
        (Invoke-WebRequest "http://127.0.0.1$($linha.Matches[0].Groups[1].Value)/healthz" -TimeoutSec 2).Content -eq 'ok'
    } catch {
        $false
    }
}

function Read-Banco([string] $sql) {
    python -c "import sqlite3, sys; b = sqlite3.connect(sys.argv[1]); r = b.execute(sys.argv[2]).fetchone(); b.commit(); print(r[0] if r else '')" $banco $sql
}

function Get-Regra {
    Get-NetFirewallApplicationFilter -Program $exe -ErrorAction SilentlyContinue | Get-NetFirewallRule
}

function Test-Atalho([string] $atalho) {
    (Test-Path $atalho) -and (New-Object -ComObject WScript.Shell).CreateShortcut($atalho).TargetPath -eq $exe
}

function Get-Inicio {
    (Get-ItemProperty $inicio -ErrorAction SilentlyContinue).KaraokePro
}

function Get-Versao {
    (Get-ItemProperty $ficha -ErrorAction SilentlyContinue).DisplayVersion
}

function Conferir-Programa([string] $versao) {
    Conferir "o Windows mostra a versão $versao" { (Get-Versao) -eq $versao }
    Conferir 'todos os arquivos estão na pasta' {
        -not (Get-Content (Join-Path $pasta 'arquivos.txt') | Where-Object { -not (Test-Path -LiteralPath (Join-Path $pasta $_)) })
    }
    Conferir 'o menu Iniciar abre o programa' { Test-Atalho $noMenu }
    Conferir 'os aparelhos da mesma rede podem entrar, e só eles' {
        $regra = @(Get-Regra)
        $regra.Count -eq 1 -and $regra[0].Direction -eq 'Inbound' -and $regra[0].Action -eq 'Allow' -and $regra[0].Profile -eq 'Any' -and
            ($regra[0] | Get-NetFirewallAddressFilter).RemoteAddress -eq 'LocalSubnet'
    }
}

function Conferir-Festa {
    Conferir 'as pessoas continuam no karaokê' { (Read-Banco "SELECT count(*) FROM participants WHERE name = 'Dona Lourdes'") -eq '1' }
    Conferir 'as músicas continuam na pasta delas' { Test-Path $musica }
}

function Conferir-Vazio {
    Conferir 'a pasta do programa sumiu' { -not (Test-Path $pasta) } 10
    Conferir 'os atalhos sumiram' { -not (Test-Path $noMenu) -and -not (Test-Path $naMesa) }
    Conferir 'ele não abre mais com o Windows' { -not (Get-Inicio) }
    Conferir 'o firewall voltou ao que era' { -not (Get-Regra) }
    Conferir 'ele saiu da lista de programas' { -not (Get-Versao) }
}

$nova, $velha = $Instalador, $Anterior | ForEach-Object { [regex]::Match($_, '(\d+\.\d+\.\d+)\.exe$').Groups[1].Value }

Etapa "Primeira vez, com a versão $velha"
# Quem já respondeu "não" à pergunta do firewall do Windows tem uma regra que bloqueia o programa.
netsh advfirewall firewall add rule name="karaokepro.exe" dir=in action=block program="$exe" | Out-Null
Abrir-Assistente $Anterior 'primeira-vez' '/TASKS="atalho,iniciar"' | Out-Null
Apertar 'Continuar' '1-boas-vindas'
Apertar 'Continuar' '2-pasta'
Apertar 'Instalar' '3-como-abrir'
Apertar 'Pronto' '4-pronto' 240
Conferir 'o programa abriu e atende' { Test-NoAr } 60
Conferir 'o painel se conectou' { Get-Registro | Select-String 'Painel do PC conectou' } 60
Conferir-Programa $velha
Conferir 'a área de trabalho tem o atalho pedido' { Test-Atalho $naMesa }
Conferir 'ele abre com o Windows, como pedido' { (Get-Inicio) -eq "`"$exe`" --bandeja" }
Start-Sleep -Seconds 2
Guardar-Foto '5-aberto'

Etapa 'Uma festa neste computador'
Read-Banco "INSERT INTO participants (name, sort_key, color, created_by, created_at) VALUES ('Dona Lourdes', 'dona lourdes', 1, 'teste', 0)" | Out-Null
& (Join-Path $pasta 'ffmpeg\ffmpeg.exe') -v error -f lavfi -i 'sine=frequency=440:duration=3' $musica
Conferir 'o FFmpeg instalado funciona' { $LASTEXITCODE -eq 0 -and (Test-Path $musica) }
Conferir 'o programa leu a música nova' { (Read-Banco "SELECT count(*) FROM songs WHERE title = 'Valsa da casa' AND duration_ms BETWEEN 2900 AND 3100") -eq '1' } 60

Etapa "Atualizar para a $nova com o programa aberto"
# A pessoa mudou de ideia sobre os atalhos, e a versão anterior tinha arquivos que a nova não tem.
Remove-Item $naMesa
Remove-ItemProperty $inicio 'KaraokePro'
foreach ($antigo in 'wwwroot\tela-antiga.js', 'pasta-antiga\canção antiga.txt') {
    New-Item (Join-Path $pasta $antigo) -ItemType File -Force | Out-Null
    Add-Content (Join-Path $pasta 'arquivos.txt') $antigo
}
$aberto = Get-Karaoke
Abrir-Assistente $Instalador 'atualizar' | Out-Null
Apertar 'Atualizar' '6-atualizar'
Apertar 'Pronto' '7-atualizado' 240
Conferir 'o programa que estava aberto fechou' { $aberto.HasExited }
Conferir 'o programa novo abriu e atende' { Test-NoAr } 60
Conferir-Programa $nova
Conferir 'o que era só da versão anterior sumiu' { -not (Test-Path (Join-Path $pasta 'wwwroot\tela-antiga.js')) -and -not (Test-Path (Join-Path $pasta 'pasta-antiga')) }
Conferir 'as escolhas da pessoa valem' { -not (Test-Path $naMesa) -and -not (Get-Inicio) }
Conferir-Festa

Etapa "Tentar voltar para a $velha"
$aberto = Get-Karaoke
Em-Silencio $Anterior 'voltar'
Conferir 'ele recusa' { $codigo -eq 1 }
Conferir 'nada mudou, e o programa continua aberto' { (Get-Versao) -eq $nova -and -not $aberto.HasExited }

Etapa 'Consertar em silêncio, com o programa aberto'
Remove-Item (Join-Path $pasta 'licencas\LEIA-ME.txt')
Em-Silencio $Instalador 'consertar'
Conferir 'deu certo' { $codigo -eq 0 }
Conferir 'o programa fechou e abriu de novo' { $aberto.HasExited -and (Test-NoAr) } 60
Conferir-Programa $nova
Conferir-Festa

Etapa 'Desinstalar guardando os dados, com o programa aberto'
Start-Process $exe -ArgumentList '--iniciar-com-windows' -Wait
Conferir 'o próprio programa liga o início com o Windows' { Get-Inicio }
$aberto = Get-Karaoke
Em-Silencio (Join-Path $pasta 'unins000.exe') 'desinstalar'
Conferir 'deu certo' { $codigo -eq 0 }
Conferir 'o programa fechou' { $aberto.HasExited -and -not (Get-Karaoke) }
Conferir-Vazio
Conferir-Festa

Etapa 'Instalar de novo e achar tudo'
Em-Silencio $Instalador 'de-novo'
Conferir 'deu certo' { $codigo -eq 0 }
Conferir-Programa $nova
Conferir 'as escolhas são as de quem instala pela primeira vez' { (Test-Atalho $naMesa) -and -not (Get-Inicio) }
Conferir 'ele espera alguém abrir' { -not (Get-Karaoke) }
Start-Process $noMenu
Conferir 'o atalho do menu abre o programa' { Test-NoAr } 60
Conferir-Festa

Etapa 'Desinstalar apagando os dados'
Em-Silencio (Join-Path $pasta 'unins000.exe') 'apagar' '/APAGARDADOS=sim'
Conferir 'deu certo' { $codigo -eq 0 }
Conferir-Vazio
Conferir 'os dados sumiram' { -not (Test-Path $dados) } 15
Conferir 'a música continua lá' { Test-Path $musica }

Remove-Item $musica
Write-Host '::notice title=Instalador::Primeira instalação, atualização, recusa de versão antiga, conserto, desinstalação e volta conferidos.'
