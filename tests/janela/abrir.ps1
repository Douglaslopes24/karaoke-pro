# Abre o KaraokePro.exe como uma pessoa abriria, confere servidor, painel e televisão, fotografa a
# área de trabalho e encerra pela mesma opção que o instalador usa.
param(
    [Parameter(Mandatory)][string]$Programa,
    [Parameter(Mandatory)][string]$Saida
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'fotografar.ps1')
$Programa = (Resolve-Path $Programa).Path
New-Item -ItemType Directory -Force $Saida | Out-Null
$dados = Join-Path ([IO.Path]::GetTempPath()) "karaokepro-janela-$PID"
$porta = 8123
$opcoes = @('--dados', $dados, '--porta', $porta, '--porta-https', ($porta + 1))

Add-Type -AssemblyName System.Windows.Forms
Add-Type @'
using System;
using System.Runtime.InteropServices;

public static class Janela
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Area { public int Esquerda, Alto, Direita, Pe; }

    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr janela, out Area area);
    [DllImport("user32.dll")] private static extern int MapWindowPoints(IntPtr de, IntPtr para, ref Area area, int pontos);

    // Onde fica, no monitor, o que a janela mostra, sem a moldura: esquerda, alto, direita e pé.
    public static int[] Conteudo(IntPtr janela)
    {
        Area area;
        GetClientRect(janela, out area);
        MapWindowPoints(janela, IntPtr.Zero, ref area, 2);
        return new[] { area.Esquerda, area.Alto, area.Direita, area.Pe };
    }
}
'@

function Falhar([string]$mensagem) {
    Get-ChildItem (Join-Path $dados 'registros') -ErrorAction SilentlyContinue | ForEach-Object { Get-Content $_.FullName }
    Write-Output "::error title=Janela do Windows::$mensagem"
    exit 1
}

$processo = Start-Process $Programa -ArgumentList $opcoes -PassThru
$pronto = $false
foreach ($i in 1..60) {
    try { if ((Invoke-WebRequest "http://127.0.0.1:$porta/healthz" -UseBasicParsing -TimeoutSec 2).Content -eq 'ok') { $pronto = $true; break } } catch { }
    if ($processo.HasExited) { Falhar "O programa fechou sozinho com o código $($processo.ExitCode)." }
    Start-Sleep -Milliseconds 500
}
if (-not $pronto) { Falhar 'O servidor não respondeu em 30 segundos.' }

# O painel é uma página dentro do WebView2: ele está pronto quando o próprio painel se conecta.
$conectado = $false
foreach ($i in 1..60) {
    $registro = Get-ChildItem (Join-Path $dados 'registros') | ForEach-Object { Get-Content $_.FullName -Raw }
    if ($registro -match 'Painel do PC conectou') { $conectado = $true; break }
    Start-Sleep -Milliseconds 500
}
Start-Sleep -Seconds 2
Fotografar $Saida 'painel'
if (-not $conectado) { Falhar 'A janela do painel não se conectou ao servidor.' }

# No pé da página ficam os botões: numa tela pequena, eles não podem parar atrás da barra de tarefas.
$processo.Refresh()
$livre = [System.Windows.Forms.Screen]::PrimaryScreen.WorkingArea
$esquerda, $alto, $direita, $pe = [Janela]::Conteudo($processo.MainWindowHandle)
if ($esquerda -lt $livre.Left -or $alto -lt $livre.Top -or $direita -gt $livre.Right -or $pe -gt $livre.Bottom -or $pe -le $alto) {
    Falhar "O painel vai de ($esquerda, $alto) a ($direita, $pe), e o espaço livre da tela é $livre."
}

# Segunda execução não abre outro servidor.
$segunda = Start-Process $Programa -ArgumentList $opcoes -PassThru
if (-not $segunda.WaitForExit(15000)) { Falhar 'A segunda execução deveria sair sozinha.' }

$encerrar = Start-Process $Programa -ArgumentList (@('--encerrar') + $opcoes) -PassThru
if (-not $encerrar.WaitForExit(30000) -or $encerrar.ExitCode -ne 0) { Falhar 'O pedido de encerramento não funcionou.' }
if (-not $processo.WaitForExit(10000)) { Falhar 'O programa continuou aberto depois do encerramento.' }

# Televisão: aberta de propósito no único monitor da máquina de testes.
$processo = Start-Process $Programa -ArgumentList ($opcoes + @('--bandeja', '--tv')) -PassThru
$conectado = $false
foreach ($i in 1..60) {
    $registro = Get-ChildItem (Join-Path $dados 'registros') | ForEach-Object { Get-Content $_.FullName -Raw }
    if ($registro -match 'Televisão do PC conectou') { $conectado = $true; break }
    Start-Sleep -Milliseconds 500
}
Start-Sleep -Seconds 2
Fotografar $Saida 'televisao'

# O navegador interno cai no meio da festa: a televisão tem de voltar sozinha, com o servidor no ar o tempo todo.
function Conexoes { (Get-ChildItem (Join-Path $dados 'registros') | ForEach-Object { Get-Content $_.FullName } | Select-String 'Televisão do PC conectou').Count }
$antes = Conexoes
Get-CimInstance Win32_Process -Filter "Name = 'msedgewebview2.exe' AND ParentProcessId = $($processo.Id)" | ForEach-Object { Stop-Process -Id $_.ProcessId -Force }
$voltou = $false
foreach ($i in 1..60) {
    if ((Conexoes) -gt $antes) { $voltou = $true; break }
    Start-Sleep -Milliseconds 500
}
Start-Sleep -Seconds 2
Fotografar $Saida 'televisao-de-volta'
if ($processo.HasExited) { Falhar 'O programa fechou junto com o navegador interno.' }
if ($conectado -and -not $voltou) { Falhar 'A televisão não voltou depois da queda do navegador interno.' }

Start-Process $Programa -ArgumentList (@('--encerrar') + $opcoes) -Wait
if (-not $conectado) { Falhar 'A janela da televisão não se conectou ao servidor.' }

$erros = Get-ChildItem (Join-Path $dados 'registros') | ForEach-Object { Get-Content $_.FullName } | Select-String ' (ERRO|GRAVE) '
if ($erros) { Falhar "O registro tem erros: $($erros[0])" }
Write-Output "::notice title=Janela do Windows::Painel inteiro na tela, televisão, queda do navegador, segunda execução e encerramento conferidos."
