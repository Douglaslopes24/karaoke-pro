<#
.SYNOPSIS
  Instala o VB-CABLE no computador do CI: o que toca na saída dele é ouvido na entrada.
#>
$ErrorActionPreference = 'Stop'

function Cabos {
    @(Get-PnpDevice -Class AudioEndpoint -Status OK -ErrorAction SilentlyContinue | Where-Object FriendlyName -like '*VB-Audio Virtual Cable*')
}

Set-Service AudioEndpointBuilder -StartupType Automatic
Set-Service Audiosrv -StartupType Automatic
Start-Service AudioEndpointBuilder
Start-Service Audiosrv

# Sem isto o Windows nega o microfone aos programas (0x80070005), como em Configurações > Privacidade.
foreach ($raiz in 'HKLM:', 'HKCU:') {
    $chave = "$raiz\SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone"
    foreach ($caminho in $chave, "$chave\NonPackaged") {
        New-Item $caminho -Force | Out-Null
        Set-ItemProperty $caminho -Name Value -Value 'Allow'
    }
}

# O pacote confere a soma do arquivo do fabricante, mas o instalador dele espera um clique.
choco install vb-cable --yes --no-progress --limit-output
if ($LASTEXITCODE -notin 0, 1641, 3010) {
    throw "O pacote não instalou (código $LASTEXITCODE)."
}

$pasta = Join-Path $env:ChocolateyInstall 'lib/vb-cable/tools'
if ((Cabos).Count -lt 2) {
    # Com o fabricante na lista de confiança, o driver entra sem perguntar nada.
    foreach ($catalogo in Get-ChildItem $pasta -Recurse -Filter '*.cat') {
        $assinatura = Get-AuthenticodeSignature $catalogo.FullName
        if ($assinatura.SignerCertificate) {
            $arquivo = Join-Path $env:RUNNER_TEMP "$($catalogo.BaseName).cer"
            Export-Certificate -Cert $assinatura.SignerCertificate -FilePath $arquivo | Out-Null
            Import-Certificate -FilePath $arquivo -CertStoreLocation Cert:\LocalMachine\TrustedPublisher | Out-Null
        }
    }

    $instalador = Get-ChildItem $pasta -Recurse -Filter 'VBCABLE_Setup_x64.exe' | Select-Object -First 1
    $processo = Start-Process $instalador.FullName -ArgumentList '-i', '-h' -PassThru
    if (-not $processo.WaitForExit(60000)) {
        $processo.Kill()
        Write-Host 'O instalador do driver não terminou em um minuto.'
    }
}

# Os dispositivos aparecem alguns segundos depois do driver.
for ($i = 0; $i -lt 30; $i++) {
    if ((Cabos).Count -ge 2) {
        Cabos | Format-Table FriendlyName, Status
        exit 0
    }

    Start-Sleep 1
}

Get-ChildItem $pasta -Recurse | Format-Table Name, Length
Get-PnpDevice | Where-Object { $_.Class -in 'MEDIA', 'AudioEndpoint' } | Format-Table Class, FriendlyName, Status, Problem
Get-Service Audiosrv, AudioEndpointBuilder | Format-Table
Get-Content "$env:windir\INF\setupapi.dev.log" -Tail 60
throw 'Os dispositivos do cabo virtual não apareceram.'
