<#
  Abre os arquivos .bat como a pessoa abre: na pasta extraída, sem nenhum parâmetro.
  Usa um mundo e um jogo fictícios, mas liga o monitor de verdade no Windows. Por isso
  só roda nas máquinas descartáveis do GitHub, nunca no seu PC.
#>
Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:OS -ne 'Windows_NT') {
    Write-Host 'Pulado: este teste mexe no Inicializar do Windows e só roda no GitHub.'
    exit 0
}

$raiz = Split-Path $PSScriptRoot -Parent
$base = Join-Path ([IO.Path]::GetTempPath()) "teste bat $([guid]::NewGuid().ToString('N'))"
$pasta = "$base\Auto-Save-Backup-Minecraft-master"
$mundo = "$base\saves\Mundão (teste)"
$atalho = Join-Path ([Environment]::GetFolderPath('Startup')) 'Backup Minecraft - Monitor.lnk'
$script:falhas = 0

function Confirmar($Condicao, [string]$Texto) {
    if ($Condicao) { Write-Host "[OK]    $Texto" } else { $script:falhas++; Write-Host "[FALHA] $Texto" }
}

# Dois cliques no arquivo; as teclas pedidas (pause, menu) recebem Enter
function Abrir([string]$Arquivo) {
    # Saída em arquivo: capturar direto esperaria o monitor, que continua aberto
    [IO.File]::WriteAllText("$base\enter.txt", "`r`n`r`n`r`n")
    $p = Start-Process $env:ComSpec "/c `"`"$pasta\$Arquivo`"`"" -PassThru -WindowStyle Hidden `
        -RedirectStandardInput "$base\enter.txt" -RedirectStandardOutput "$base\saida.txt" -RedirectStandardError "$base\erro.txt"
    if (-not $p.WaitForExit(120000)) { $p.Kill(); throw "$Arquivo demorou demais" }
    $texto = (Get-Content "$base\saida.txt", "$base\erro.txt") -join "`n"
    Write-Host "----- $Arquivo`n$texto`n-----"
    $texto
}

try {
    # A pasta como sai do ZIP; no modelo, só as pastas mudam
    [void][IO.Directory]::CreateDirectory($pasta)
    Copy-Item "$raiz\*.ps1", "$raiz\*.bat" $pasta
    $modelo = [IO.File]::ReadAllText("$raiz\config.exemplo.ini")
    $modelo = $modelo.Replace('%APPDATA%\.minecraft\saves', "$base\saves").Replace('E:\Backups Minecraft', "$base\copias")
    [IO.File]::WriteAllText("$pasta\config.exemplo.ini", $modelo)

    [void][IO.Directory]::CreateDirectory($mundo)
    $gzip = New-Object IO.Compression.GZipStream ([IO.File]::Create("$mundo\level.dat")), ([IO.Compression.CompressionMode]::Compress)
    $gzip.Write([byte[]](10, 0, 0, 0), 0, 4); $gzip.Dispose()

    $texto = Abrir 'COMECE-AQUI.bat'
    Confirmar ($texto -match 'TUDO PRONTO') 'COMECE-AQUI termina com TUDO PRONTO'
    Confirmar (Test-Path -LiteralPath $atalho) 'o monitor vai iniciar com o Windows'
    Confirmar (@(Get-ChildItem "$base\copias" -Recurse -Filter *.zip).Count -eq 1) 'primeira cópia feita'
    Confirmar ((Abrir 'status-monitor.bat') -match 'Monitor: LIGADO') 'status mostra LIGADO'

    # Uma sessão rápida: um "javaw" fictício abre, o mundo muda e o jogo fecha
    Copy-Item $env:ComSpec "$base\javaw.exe"
    $info = New-Object Diagnostics.ProcessStartInfo "$base\javaw.exe", '/k rem --gameDir'
    $info.UseShellExecute = $false; $info.RedirectStandardInput = $true; $info.CreateNoWindow = $true
    $jogo = [Diagnostics.Process]::Start($info)
    Start-Sleep -Seconds 12
    [IO.File]::WriteAllText("$mundo\novo.dat", 'jogou')
    $jogo.Kill()
    $texto = ''
    for ($i = 0; $i -lt 6 -and $texto -notmatch 'Nenhuma cópia nova'; $i++) {
        Start-Sleep -Seconds 10
        $texto = Get-Content -LiteralPath (Join-Path $env:LOCALAPPDATA 'BackupMinecraft\monitor.log') -Raw -Encoding UTF8 -ErrorAction SilentlyContinue
    }
    Confirmar ($texto -match 'Minecraft fechado') 'o monitor percebe o jogo fechar'
    Confirmar ($texto -match 'Nenhuma cópia nova') 'a sessão curta é pulada'

    Confirmar ((Abrir 'fazer-backup.bat') -match 'conferida') 'fazer-backup copia'
    Confirmar ((Abrir 'restaurar-save.bat') -match 'cancelada') 'restaurar-save lista e, com Enter, cancela'
    Confirmar ((Abrir 'COMECE-AQUI.bat') -match 'TUDO PRONTO') 'COMECE-AQUI pode ser aberto de novo'
    Confirmar ((Abrir 'desligar-monitor.bat') -match 'Monitor DESLIGADO') 'desligar-monitor desliga'
    Confirmar (-not (Test-Path -LiteralPath $atalho)) 'não inicia mais com o Windows'
    Confirmar ((Abrir 'ligar-monitor.bat') -match 'Monitor LIGADO') 'ligar-monitor liga'
    [void](Abrir 'desligar-monitor.bat')
}
catch { $script:falhas++; Write-Host "[FALHA] $_" }
finally { Remove-Item -LiteralPath $base -Recurse -Force -ErrorAction SilentlyContinue }

if ($script:falhas) { Write-Host "$($script:falhas) falha(s)."; exit 1 }
Write-Host 'Todos os arquivos .bat funcionaram.'
exit 0
