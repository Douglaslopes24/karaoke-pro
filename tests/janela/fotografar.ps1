# Fotografa a área de trabalho inteira, com todos os monitores.
function Fotografar([string] $Pasta, [string] $Nome) {
    Add-Type -AssemblyName System.Windows.Forms, System.Drawing
    $area = [System.Windows.Forms.SystemInformation]::VirtualScreen
    $imagem = New-Object System.Drawing.Bitmap $area.Width, $area.Height
    $tela = [System.Drawing.Graphics]::FromImage($imagem)
    $tela.CopyFromScreen($area.Location, [System.Drawing.Point]::Empty, $area.Size)
    $imagem.Save((Join-Path (Resolve-Path $Pasta) "$Nome.png"))
    $tela.Dispose(); $imagem.Dispose()
}
