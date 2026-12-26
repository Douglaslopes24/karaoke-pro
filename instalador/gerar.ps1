<#
.SYNOPSIS
  Monta o instalador do Karaokê Pro.
.DESCRIPTION
  Publica o programa com o .NET junto, reúne as licenças e compila karaokepro.iss. O compilador (Inno
  Setup) e o instalador do WebView2 são baixados e conferidos antes de usar.
  Precisa do PowerShell 7, do SDK do .NET, do Node e dos componentes de ferramentas/componentes.ps1.
.EXAMPLE
  ./instalador/gerar.ps1
#>
param(
    [string] $Saida = (Join-Path $PSScriptRoot '../artifacts'),
    # Troca a versão que está em Directory.Build.props. Serve para experimentar uma atualização.
    [string] $Versao,
    # Aproveita o programa publicado na vez anterior e só monta o instalador.
    [switch] $SemPublicar,
    # Os computadores sem o WebView2 ficam com o navegador padrão.
    [switch] $SemWebView2,
    # Um ISCC.exe que já esteja no computador.
    [string] $Compilador
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$PSNativeCommandUseErrorActionPreference = $true

$raiz = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$projeto = Join-Path $raiz 'src/KaraokePro.Desktop'
New-Item -ItemType Directory -Force $Saida | Out-Null
$Saida = (Resolve-Path $Saida).Path
$programa = Join-Path $Saida 'programa'
$licencas = Join-Path $programa 'licencas'

$Inno = @{
    Versao = '7.1.1'
    Url    = 'https://api.nuget.org/v3-flatcontainer/tools.innosetup/7.1.1/tools.innosetup.7.1.1.nupkg'
    Sha256 = '116cc1548c861f2f9bb9aef9b3017ed834e49804b6435853a8b6ba2e8f76ba67'
}

function Publish-Programa {
    foreach ($componente in 'ffmpeg/ffmpeg.exe', 'instrumentos/GeneralUser.sf2') {
        if (-not (Test-Path (Join-Path $raiz "componentes/$componente"))) {
            throw "Falta componentes/$componente. Rode ferramentas/componentes.ps1."
        }
    }

    npm ci --prefix (Join-Path $raiz 'src/web')
    npm run build --prefix (Join-Path $raiz 'src/web')
    if (Test-Path $programa) {
        Remove-Item $programa -Recurse
    }

    dotnet publish $projeto --configuration Release --runtime win-x64 --self-contained -p:PublishReadyToRun=true --output $programa --nologo
    Add-Licencas
    Get-ChildItem $programa -Recurse -File |
        ForEach-Object { [IO.Path]::GetRelativePath($programa, $_.FullName).Replace('/', '\') } |
        Sort-Object |
        Set-Content (Join-Path $programa 'arquivos.txt')
}

# Quem distribui um componente distribui também a licença dele: um que não esteja na lista para tudo aqui.
function Add-Licencas {
    Copy-Item (Join-Path $PSScriptRoot 'licencas') $licencas -Recurse
    $pacotes = (dotnet nuget locals global-packages --list) -replace '^.*?global-packages:\s*'
    $bibliotecas = (Get-Content (Join-Path $programa 'KaraokePro.deps.json') -Raw | ConvertFrom-Json).libraries.PSObject.Properties.Name
    $avisos = @{
        'Microsoft.NETCore.App.Runtime.win-x64'    = 'THIRD-PARTY-NOTICES.TXT', 'avisos-dotnet.txt'
        'Microsoft.AspNetCore.App.Runtime.win-x64' = 'THIRD-PARTY-NOTICES.TXT', 'avisos-aspnetcore.txt'
        'Microsoft.Web.WebView2'                   = 'NOTICE.txt', 'avisos-webview2.txt'
    }
    $lista = Get-Content (Join-Path $licencas 'LEIA-ME.txt') -Raw
    foreach ($biblioteca in $bibliotecas) {
        $nome, $numero = $biblioteca -replace '^runtimepack\.' -split '/'
        if ($avisos.ContainsKey($nome)) {
            $origem, $destino = $avisos[$nome]
            Copy-Item (Join-Path $pacotes "$($nome.ToLowerInvariant())/$numero/$origem") (Join-Path $licencas $destino)
        }

        # "SQLitePCLRaw.core" e "NAudio.Wasapi" estão na lista pelo nome da família.
        $familia = $nome -replace '\.Runtime\.win-x64$' -replace '^(NAudio|SQLitePCLRaw|Microsoft\.Data\.Sqlite|Microsoft\.Web\.WebView2)\..*$', '$1'
        if ($nome -notlike 'KaraokePro*' -and $lista -notmatch "(?m)^$([regex]::Escape($familia))\b") {
            throw "O componente $nome não está em instalador/licencas/LEIA-ME.txt."
        }
    }

    foreach ($nome in (Get-Content (Join-Path $raiz 'src/web/package.json') -Raw | ConvertFrom-Json).dependencies.PSObject.Properties.Name) {
        if ($lista -notmatch "(?m)^$([regex]::Escape($nome))\b") {
            throw "O componente $nome não está em instalador/licencas/LEIA-ME.txt."
        }
    }
}

function Get-Compilador {
    $pasta = Join-Path $Saida "inno-$($Inno.Versao)"
    $programaDoInno = Join-Path $pasta 'tools/ISCC.exe'
    if (-not (Test-Path $programaDoInno)) {
        $pacote = Join-Path $Saida 'inno.zip'
        Invoke-WebRequest $Inno.Url -OutFile $pacote -MaximumRetryCount 4 -RetryIntervalSec 5
        $obtido = (Get-FileHash $pacote -Algorithm SHA256).Hash
        if ($obtido -ne $Inno.Sha256) {
            throw "O Inno Setup baixado não confere: esperado $($Inno.Sha256), obtido $obtido."
        }

        Expand-Archive $pacote $pasta -Force
        Remove-Item $pacote
    }

    $programaDoInno
}

# A Microsoft troca este arquivo de tempos em tempos no mesmo endereço: o que se confere é a assinatura dela.
function Get-WebView2 {
    $arquivo = Join-Path $Saida 'MicrosoftEdgeWebview2Setup.exe'
    if (-not (Test-Path $arquivo)) {
        Invoke-WebRequest 'https://go.microsoft.com/fwlink/p/?LinkId=2124703' -OutFile $arquivo -MaximumRetryCount 4 -RetryIntervalSec 5
    }

    $assinatura = Get-AuthenticodeSignature $arquivo
    if ($assinatura.Status -ne 'Valid' -or $assinatura.SignerCertificate.Subject -notmatch '\bO=Microsoft Corporation\b') {
        throw "O instalador do WebView2 não está assinado pela Microsoft: $($assinatura.StatusMessage)"
    }

    $arquivo
}

if (-not $SemPublicar) {
    Publish-Programa
}

if (-not $Versao) {
    $Versao = dotnet msbuild $projeto -getProperty:Version
}

if (-not $Compilador) {
    $Compilador = Get-Compilador
}

$opcoes = "/DVersao=$Versao", "/DPrograma=$programa", "/DSaida=$Saida"
if (-not $SemWebView2) {
    $opcoes += "/DWebView2=$(Get-WebView2)"
}

& $Compilador /Qp @opcoes (Join-Path $PSScriptRoot 'karaokepro.iss')

$pronto = Get-Item (Join-Path $Saida "KaraokePro-Instalador-$Versao.exe")
Write-Host "$($pronto.FullName)"
Write-Host "$([math]::Round($pronto.Length / 1MB)) MB, SHA-256 $((Get-FileHash $pronto -Algorithm SHA256).Hash.ToLowerInvariant())"
