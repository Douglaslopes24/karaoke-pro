<#
.SYNOPSIS
  Instala o FlexASIO no computador do CI: um driver ASIO de verdade em cima dos dispositivos do Windows.
#>
$ErrorActionPreference = 'Stop'

$versao = '1.10b'
$soma = 'FE496BCC08D6C421C6244C8A60AC7B538560BDA138000FD1A54AB8EBCE031209'
$arquivo = Join-Path $env:RUNNER_TEMP "FlexASIO-$versao.exe"
Invoke-WebRequest "https://github.com/dechamps/FlexASIO/releases/download/flexasio-$versao/FlexASIO-$versao.exe" -OutFile $arquivo
if ((Get-FileHash $arquivo -Algorithm SHA256).Hash -ne $soma) {
    throw 'O instalador do FlexASIO não é o esperado.'
}

$processo = Start-Process $arquivo -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -PassThru -Wait
if ($processo.ExitCode -ne 0) {
    throw "O FlexASIO não instalou (código $($processo.ExitCode))."
}

Get-ChildItem 'HKLM:\SOFTWARE\ASIO' | ForEach-Object { $_.PSChildName }
