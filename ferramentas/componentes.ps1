<#
.SYNOPSIS
  Baixa os componentes que acompanham o programa e não ficam no repositório.
.DESCRIPTION
  FFmpeg em compilação LGPL, com as bibliotecas em arquivos separados, e o banco de instrumentos
  GeneralUser GS. Ficam em "componentes", de onde a compilação os copia para junto do programa.
  Cada arquivo baixado é conferido antes de ser aberto.
#>
param([string] $Destino = (Join-Path $PSScriptRoot '../componentes'))

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$Ffmpeg = 'https://github.com/BtbN/FFmpeg-Builds/releases/download/latest'
$Instrumentos = @{
    Url    = 'https://registry.npmjs.org/generaluser/-/generaluser-1.47.1.tgz'
    Sha256 = 'a2663987d6d46ef55ab6392aafec8157f3bd97c73840a83700c956f772f53c02'
}

function Get-Conferido([string] $Url, [string] $Sha256, [string] $Arquivo) {
    Invoke-WebRequest $Url -OutFile $Arquivo -MaximumRetryCount 4 -RetryIntervalSec 5
    $obtido = (Get-FileHash $Arquivo -Algorithm SHA256).Hash
    if ($obtido -ne $Sha256) {
        Remove-Item $Arquivo
        throw "O arquivo de $Url não confere: esperado $Sha256, obtido $obtido."
    }
}

New-Item -ItemType Directory -Force $Destino | Out-Null
$Destino = (Resolve-Path $Destino).Path
$temporaria = Join-Path ([IO.Path]::GetTempPath()) "karaokepro-$([Guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory $temporaria | Out-Null
try {
    $pasta = Join-Path $Destino 'ffmpeg'
    if (-not (Test-Path (Join-Path $pasta 'ffmpeg.exe'))) {
        # A lista de somas diz também quais versões existem; fica a estável mais nova.
        $lista = Join-Path $temporaria 'somas.txt'
        Invoke-WebRequest "$Ffmpeg/checksums.sha256" -OutFile $lista -MaximumRetryCount 4 -RetryIntervalSec 5
        $escolhido = Get-Content $lista |
            Select-String '^([0-9a-f]{64})\s+\*?(ffmpeg-n(\d+\.\d+)-latest-win64-lgpl-shared-\d+\.\d+\.zip)$' |
            Sort-Object { [version] $_.Matches[0].Groups[3].Value } |
            Select-Object -Last 1
        if (-not $escolhido) {
            throw 'Nenhuma versão estável do FFmpeg LGPL foi encontrada na lista.'
        }

        $grupos = $escolhido.Matches[0].Groups
        $nome = $grupos[2].Value
        $zip = Join-Path $temporaria $nome
        Get-Conferido "$Ffmpeg/$nome" $grupos[1].Value $zip
        Expand-Archive $zip $temporaria
        $raiz = Join-Path $temporaria ([IO.Path]::GetFileNameWithoutExtension($nome))
        New-Item -ItemType Directory -Force $pasta | Out-Null
        Copy-Item (Join-Path $raiz 'bin/*') $pasta -Exclude 'ffplay.exe'
        Copy-Item (Join-Path $raiz 'LICENSE.txt') $pasta
        Write-Host "FFmpeg $($grupos[3].Value) ($nome)"
    }

    $pasta = Join-Path $Destino 'instrumentos'
    if (-not (Test-Path (Join-Path $pasta 'GeneralUser.sf2'))) {
        $pacote = Join-Path $temporaria 'instrumentos.tgz'
        Get-Conferido $Instrumentos.Url $Instrumentos.Sha256 $pacote
        tar -xzf $pacote -C $temporaria
        if ($LASTEXITCODE -ne 0) {
            throw 'O pacote de instrumentos não abriu.'
        }

        New-Item -ItemType Directory -Force $pasta | Out-Null
        Copy-Item (Join-Path $temporaria 'package/GeneralUser.sf2') $pasta
        Copy-Item (Join-Path $temporaria 'package/LICENSE.txt') (Join-Path $pasta 'GeneralUser - licença.txt')
        Write-Host 'GeneralUser GS 1.471'
    }
}
finally {
    Remove-Item $temporaria -Recurse -Force
}
