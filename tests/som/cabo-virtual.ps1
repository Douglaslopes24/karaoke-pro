<#
.SYNOPSIS
  Instala o VB-CABLE no computador do CI: o que toca em "CABLE Input" é ouvido em "CABLE Output".
#>
$ErrorActionPreference = 'Stop'

choco install vb-cable --yes --no-progress --limit-output
if ($LASTEXITCODE -notin 0, 1641, 3010) {
    throw "O driver não instalou (código $LASTEXITCODE)."
}

Set-Service AudioEndpointBuilder -StartupType Automatic
Set-Service Audiosrv -StartupType Automatic
Start-Service AudioEndpointBuilder
Start-Service Audiosrv

# Os dispositivos aparecem alguns segundos depois do driver.
for ($i = 0; $i -lt 30; $i++) {
    $cabos = Get-PnpDevice -Class AudioEndpoint -Status OK -ErrorAction SilentlyContinue | Where-Object FriendlyName -like 'CABLE*'
    if (@($cabos).Count -ge 2) {
        $cabos | Format-Table FriendlyName, Status
        exit 0
    }

    Start-Sleep 1
}

Get-PnpDevice | Where-Object { $_.Class -in 'MEDIA', 'AudioEndpoint' } | Format-Table Class, FriendlyName, Status, Problem
Get-Service Audiosrv, AudioEndpointBuilder | Format-Table
throw 'Os dispositivos do cabo virtual não apareceram.'
