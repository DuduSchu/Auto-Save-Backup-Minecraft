<#
  Testes do monitor com um jogo, um mundo e um programa de cópia fictícios.
  Não tocam no Minecraft, nos saves nem no monitor de verdade.

  Uso:  powershell -NoProfile -ExecutionPolicy Bypass -File tests\testar-monitor.ps1
#>
Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$Raiz = Split-Path $PSScriptRoot -Parent
$PowerShell = (Get-Process -Id $PID).Path
$NoWindows = $env:OS -eq 'Windows_NT'
$Abertos = New-Object System.Collections.ArrayList   # processos para encerrar no fim de cada teste

# Anota como foi chamado e termina com o próximo código de "codigos.txt" (vazio = 0)
$CopiaFicticia = @'
param([string]$Config, [string]$Motivo, [string]$Minutos = 'sem', [string]$Sessao = 'sem')
$fluxo = [IO.File]::Open((Join-Path $PSScriptRoot 'chamadas.txt'), 'Append', 'Write', 'ReadWrite, Delete')
$texto = New-Object IO.StreamWriter $fluxo
$texto.WriteLine("$([DateTime]::UtcNow.Ticks) $Motivo $Minutos $Sessao"); $texto.Dispose()
Write-Host 'cópia fictícia'
$lista = Join-Path $PSScriptRoot 'codigos.txt'
$codigos = @(if (Test-Path $lista) { Get-Content $lista })
if ($codigos.Count -eq 0) { exit 0 }
Set-Content $lista @($codigos | Select-Object -Skip 1)
exit [int]$codigos[0]
'@

# ---------- Apoio ----------

function Confirmar($Condicao, [string]$Texto) { if (-not $Condicao) { throw "Falhou: $Texto" } }

function Esperar([scriptblock]$Condicao, [string]$Texto, [int]$Segundos = 40) {
    $relogio = [Diagnostics.Stopwatch]::StartNew()
    while (-not (& $Condicao)) {
        if ($relogio.Elapsed.TotalSeconds -gt $Segundos) { throw "Não aconteceu: $Texto" }
        Start-Sleep -Milliseconds 100
    }
}

function Iniciar([string]$Programa, [string]$Argumentos) {
    $info = New-Object Diagnostics.ProcessStartInfo $Programa, $Argumentos
    $info.UseShellExecute = $false
    $info.RedirectStandardInput = $true
    $info.CreateNoWindow = $true
    $p = [Diagnostics.Process]::Start($info)
    [void]$Abertos.Add($p)
    $p
}

# Encerra sem aviso, como em uma queda de luz
function Derrubar($Processo) { if (-not $Processo.HasExited) { $Processo.Kill() }; $Processo.WaitForExit() }

function Abrir-Java([string]$Marca = '--gameDir') {
    # Um "javaw" que fica parado até ser fechado; a marca aparece na linha de comando
    if ($NoWindows) { Iniciar $ExeJogo "/k rem $Marca" } else { Iniciar $ExeJogo "-c `"read x`" $Marca" }
}

function Abrir-Launcher {
    if ($NoWindows) { Iniciar $ExeLauncher '/k rem launcher' } else { Iniciar $ExeLauncher '-c "read x"' }
}

function Ligar-Monitor {
    Iniciar $PowerShell "-NoProfile -ExecutionPolicy Bypass -File `"$Pasta/monitor.ps1`" -Acao Executar -Config `"$Config`" -PastaDados `"$Dados`""
}

function Desligar-Monitor($Processo) {
    Set-Content -LiteralPath "$Dados/parar" 'parar'
    Confirmar ($Processo.WaitForExit(30000)) 'o monitor deveria encerrar a pedido'
    Confirmar ($Processo.ExitCode -eq 0) "código de saída do monitor: $($Processo.ExitCode)"
}

# Lê sem atrapalhar quem está gravando o mesmo arquivo
function Ler-Arquivo([string]$Caminho) {
    if (-not (Test-Path -LiteralPath $Caminho)) { return '' }
    $leitor = New-Object IO.StreamReader ([IO.File]::Open($Caminho, 'Open', 'Read', 'ReadWrite, Delete')), ([Text.Encoding]::UTF8)
    try { $leitor.ReadToEnd() } finally { $leitor.Dispose() }
}
function Ler-Log { Ler-Arquivo "$Dados/monitor.log" }
function Ler-Chamadas { (Ler-Arquivo "$Pasta/chamadas.txt") -split '\r?\n' | Where-Object { $_ } }
function Contar-Chamadas { @(Ler-Chamadas).Count }

function Preparar {
    $script:Pasta = Join-Path ([IO.Path]::GetTempPath()) "monitor teste $([Guid]::NewGuid().ToString('N'))"
    $script:Dados = Join-Path $Pasta 'dados'
    $script:Config = Join-Path $Pasta 'config.ini'
    $script:Mundo = Join-Path $Pasta 'Instancia [ação]/saves/Mundo Fictício'
    New-Item -ItemType Directory -Path $Mundo -Force | Out-Null
    [IO.File]::WriteAllText("$Mundo/level.dat", 'mundo')
    foreach ($nome in 'monitor.ps1', 'comum.ps1') { Copy-Item -LiteralPath (Join-Path $Raiz $nome) -Destination $Pasta }
    $utf8ComBom = New-Object Text.UTF8Encoding $true   # o PowerShell 5.1 precisa do BOM para os acentos
    [IO.File]::WriteAllText("$Pasta/backup.ps1", $CopiaFicticia, $utf8ComBom)
    $script:ConfigBase = "[backup]`npastas_dos_saves =`n    $Pasta/*/saves`ndestino = $Pasta/copias`ncopias_para_guardar = 1`n"
    Gravar-Config "${ConfigBase}[monitor]`nintervalo = 0.2`ntempo_sem_gravacao = 1`nespera_nova_tentativa = 0.3`nespera_longa = 5`n"
    # Cópia do interpretador de comandos com o nome do processo do jogo
    $script:ExeJogo = Join-Path $Pasta $(if ($NoWindows) { 'javaw.exe' } else { 'javaw' })
    Copy-Item -LiteralPath $(if ($NoWindows) { $env:ComSpec } else { '/bin/bash' }) -Destination $ExeJogo
    $script:ExeLauncher = Join-Path $Pasta $(if ($NoWindows) { 'MinecraftLauncher.exe' } else { 'MinecraftLauncher' })
    Copy-Item -LiteralPath $ExeJogo -Destination $ExeLauncher
}

function Gravar-Config([string]$Texto) { [IO.File]::WriteAllText($Config, $Texto) }

# ---------- Testes ----------

$Testes = [ordered]@{
    'copia ao ligar e ao fechar o jogo, nunca com ele aberto' = {
        $m = Ligar-Monitor
        Esperar { (Ler-Log) -match 'Cópia concluída \(inicializacao\)' } 'cópia ao ligar'
        $jogo = Abrir-Java
        Esperar { Test-Path -LiteralPath "$Dados/copia-pendente" } 'perceber o jogo aberto'
        Start-Sleep -Milliseconds 2500
        Confirmar ((Contar-Chamadas) -eq 1) 'não pode copiar com o jogo aberto'
        Derrubar $jogo
        Esperar { (Ler-Log) -match 'Cópia concluída \(fechamento\)' } 'cópia ao fechar'
        Esperar { -not (Test-Path -LiteralPath "$Dados/copia-pendente") } 'limpar a pendência'
        $motivos = @(Ler-Chamadas | ForEach-Object { $_.Split(' ')[1] }) -join ','
        Confirmar ($motivos -eq 'inicializacao,fechamento') "motivos: $motivos"
        Confirmar ((Ler-Log) -match 'cópia: cópia fictícia') 'as mensagens da cópia vão para o log, com acentos'
        Desligar-Monitor $m
        Confirmar ([IO.File]::ReadAllText("$Mundo/level.dat") -eq 'mundo') 'o save não pode mudar'
    }

    'espera o save parar de ser gravado' = {
        $m = Ligar-Monitor
        Esperar { (Contar-Chamadas) -eq 1 } 'cópia ao ligar'
        $jogo = Abrir-Java
        Esperar { (Ler-Log) -match 'Minecraft aberto' } 'perceber o jogo'
        Derrubar $jogo
        $relogio = [Diagnostics.Stopwatch]::StartNew()
        while ($relogio.Elapsed.TotalSeconds -lt 4) {   # continua gravando depois de o jogo fechar
            [IO.File]::AppendAllText("$Mundo/r.0.0.mca", 'x' * 100)
            $ultima = [DateTime]::UtcNow.Ticks
            Start-Sleep -Milliseconds 100
        }
        Esperar { (Contar-Chamadas) -eq 2 } 'cópia ao fechar'
        $espera = ([long](@(Ler-Chamadas)[1].Split(' ')[0]) - $ultima) / 1e7
        Confirmar ($espera -ge 0.7) "copiou $espera s depois da última gravação"
        Desligar-Monitor $m
    }

    'queda de luz com o jogo aberto gera cópia ao religar' = {
        $m = Ligar-Monitor
        Esperar { (Contar-Chamadas) -eq 1 } 'cópia ao ligar'
        $jogo = Abrir-Java
        Esperar { Test-Path -LiteralPath "$Dados/copia-pendente" } 'marcar a sessão'
        Derrubar $m
        Derrubar $jogo
        $m = Ligar-Monitor
        Esperar { (Contar-Chamadas) -eq 2 } 'cópia ao religar'
        Confirmar ((Ler-Log) -match 'A última sessão ficou sem cópia') 'aviso no log'
        Confirmar (@(Ler-Chamadas)[1] -match 'inicializacao sem sem$') 'motivo que protege as cópias antigas'
        Desligar-Monitor $m
    }

    'só copia depois que o launcher fecha, somando as sessões' = {
        $m = Ligar-Monitor
        Esperar { (Contar-Chamadas) -eq 1 } 'cópia ao ligar'
        $launcher = Abrir-Launcher
        foreach ($vez in 1, 2) {
            $jogo = Abrir-Java
            Esperar { [regex]::Matches((Ler-Log), 'Minecraft aberto').Count -eq $vez } 'perceber o jogo'
            Start-Sleep -Seconds 2
            Derrubar $jogo
            Esperar { [regex]::Matches((Ler-Log), 'Esperando o launcher').Count -eq $vez } 'esperar o launcher'
        }
        Start-Sleep -Milliseconds 2500
        Confirmar ((Contar-Chamadas) -eq 1) 'não pode copiar com o launcher aberto'
        Derrubar $launcher
        Esperar { (Contar-Chamadas) -eq 2 } 'cópia ao fechar o launcher'
        $minutos = [double]::Parse(@(Ler-Chamadas)[1].Split(' ')[2], [Globalization.CultureInfo]::InvariantCulture)
        Confirmar ($minutos -ge 0.05 -and $minutos -lt 1) "duração das duas sessões: $minutos min"
        Desligar-Monitor $m
    }

    'com limite, copia mesmo com o launcher aberto' = {
        Gravar-Config ((Get-Content -LiteralPath $Config -Raw) -replace '\[monitor\]', "espera_launcher_minutos = 0,05`n[monitor]")
        [void](Abrir-Launcher)
        $m = Ligar-Monitor
        Esperar { (Ler-Log) -match 'Esperando o launcher' } 'esperar'
        Esperar { (Ler-Log) -match 'Cópia concluída' } 'copiar depois do limite'
        Desligar-Monitor $m
    }

    'PC desligado com o launcher aberto: ao religar, a cópia é normal' = {
        $m = Ligar-Monitor
        Esperar { (Contar-Chamadas) -eq 1 } 'cópia ao ligar'
        $launcher = Abrir-Launcher; $jogo = Abrir-Java
        Esperar { (Ler-Log) -match 'Minecraft aberto' } 'perceber o jogo'
        Derrubar $jogo
        Esperar { (Ler-Log) -match 'Esperando o launcher' } 'esperar o launcher'
        Derrubar $m; Derrubar $launcher
        $m = Ligar-Monitor
        Esperar { (Contar-Chamadas) -eq 2 } 'cópia ao religar'
        Confirmar (@(Ler-Chamadas)[1] -match ' fechamento 0\.') "chamada: $(@(Ler-Chamadas)[1])"
        Desligar-Monitor $m
    }

    'sessão pulada pelas regras não conta como falha' = {
        Set-Content -LiteralPath "$Pasta/codigos.txt" 4
        $m = Ligar-Monitor
        Esperar { (Ler-Log) -match 'Nenhuma cópia nova' } 'aviso no log'
        Start-Sleep -Milliseconds 1500
        Confirmar ((Contar-Chamadas) -eq 1) 'não tenta de novo'
        Confirmar (-not (Test-Path -LiteralPath "$Dados/copia-pendente")) 'sem pendência'
        Desligar-Monitor $m
    }

    'consultar o log não faz o monitor perder linhas' = {
        New-Item -ItemType Directory -Path $Dados | Out-Null
        [IO.File]::WriteAllText("$Dados/monitor.log", '')
        # Mantém o log aberto como o Get-Content do status-monitor faz
        $leitor = [IO.File]::Open("$Dados/monitor.log", 'Open', 'Read', 'Write')
        try {
            $m = Ligar-Monitor
            Esperar { -not $m.HasExited -and (Contar-Chamadas) -eq 1 } 'cópia ao ligar'
            Start-Sleep -Seconds 2
        } finally { $leitor.Dispose() }
        Confirmar ((Ler-Log) -match 'Monitor ligado[\s\S]*Cópia concluída') "log: $(Ler-Log)"
        Desligar-Monitor $m
    }

    'ignora outros programas Java' = {
        $m = Ligar-Monitor
        Esperar { (Contar-Chamadas) -eq 1 } 'cópia ao ligar'
        $outro = Abrir-Java 'outro-programa'
        Start-Sleep -Milliseconds 2500
        Derrubar $outro
        Start-Sleep -Milliseconds 2500
        Confirmar ((Ler-Log) -notmatch 'Minecraft aberto') 'não é o Minecraft'
        Confirmar ((Contar-Chamadas) -eq 1) 'nenhuma cópia a mais'
        Desligar-Monitor $m
    }

    'tenta de novo quando a cópia falha' = {
        Set-Content -LiteralPath "$Pasta/codigos.txt" 3, 1, 0   # em uso, falha e depois sucesso
        $m = Ligar-Monitor
        Esperar { (Ler-Log) -match 'Cópia concluída \(inicializacao\)' } 'nova tentativa'
        Confirmar ((Contar-Chamadas) -eq 3) "chamadas: $(Contar-Chamadas)"
        Desligar-Monitor $m
    }

    'depois de 3 falhas espera mais, mas não desiste' = {
        Set-Content -LiteralPath "$Pasta/codigos.txt" 2, 2, 2   # por exemplo, HD externo desconectado
        $m = Ligar-Monitor
        Esperar { (Ler-Log) -match 'Várias falhas seguidas' } 'passar para a espera longa'
        Start-Sleep -Seconds 1
        Confirmar ((Contar-Chamadas) -eq 3) "chamadas: $(Contar-Chamadas)"
        Confirmar (Test-Path -LiteralPath "$Dados/copia-pendente") 'pendência guardada'
        Esperar { (Ler-Log) -match 'Cópia concluída' } 'copiar quando o problema acabar'
        Esperar { -not (Test-Path -LiteralPath "$Dados/copia-pendente") } 'limpar a pendência'
        Desligar-Monitor $m
    }

    'com o backup.ps1 de verdade, a cópia ao ligar preserva a cópia boa' = {
        Copy-Item -LiteralPath (Join-Path $Raiz 'backup.ps1') -Destination $Pasta -Force
        $fluxo = [IO.File]::Create("$Mundo/level.dat")   # level.dat válido: um gzip que começa com 10
        $gzip = New-Object IO.Compression.GZipStream $fluxo, ([IO.Compression.CompressionMode]::Compress)
        $gzip.Write([byte[]](10, 0, 0, 0), 0, 4); $gzip.Dispose(); $fluxo.Dispose()
        function Ler-Copias { @(Get-ChildItem -LiteralPath $Pasta -Recurse -Filter '*.zip' | Sort-Object Name) }

        $m = Ligar-Monitor
        Esperar { (Ler-Log) -match 'Cópia concluída \(inicializacao\)' } 'cópia ao ligar'
        $jogo = Abrir-Java
        Esperar { (Ler-Log) -match 'Minecraft aberto' } 'perceber o jogo'
        [IO.File]::WriteAllText("$Mundo/novo.dat", 'jogou')
        Derrubar $jogo
        Esperar { (Ler-Log) -match 'Cópia concluída \(fechamento\)' } 'cópia ao fechar'
        $boa = (Ler-Copias)[-1].FullName   # copias_para_guardar = 1

        $jogo = Abrir-Java
        Esperar { Test-Path -LiteralPath "$Dados/copia-pendente" } 'perceber o jogo'
        [IO.File]::WriteAllText("$Mundo/novo.dat", 'gravado pela metade')
        Derrubar $m; Derrubar $jogo   # queda de luz
        Remove-Item -LiteralPath "$Dados/monitor.log"
        $m = Ligar-Monitor
        Esperar { (Ler-Log) -match 'Cópia concluída \(inicializacao\)' } 'cópia ao religar'
        Confirmar ((Ler-Copias)[-1].FullName -ne $boa) 'a cópia ao religar existe'
        Confirmar (Test-Path -LiteralPath $boa) 'a cópia boa continua guardada'
        Desligar-Monitor $m
    }

    'só um monitor por vez' = {
        $m = Ligar-Monitor
        Esperar { (Ler-Log) -match 'Monitor ligado' } 'ligar'
        $segundo = Ligar-Monitor
        Confirmar ($segundo.WaitForExit(30000)) 'o segundo deveria sair'
        Confirmar ((Ler-Log) -match 'já está ligado') 'aviso no log'
        Confirmar (-not $m.HasExited) 'o primeiro continua'
        Desligar-Monitor $m
    }

    'o token de login não vai para o log' = {
        $m = Ligar-Monitor
        Esperar { (Contar-Chamadas) -eq 1 } 'cópia ao ligar'
        [void](Abrir-Java '--gameDir --accessToken=SEGREDO123')
        Esperar { (Ler-Log) -match 'Minecraft aberto' } 'perceber o jogo'
        Confirmar ((Ler-Log) -notmatch 'SEGREDO123') 'token no log'
        Desligar-Monitor $m
    }

    'configuração errada é avisada' = {
        foreach ($texto in "[backup]`n", 'sem seção', "${ConfigBase}[monitor]`nintervalo = 0`n", "${ConfigBase}[monitor]`nintervalos = 5`n") {
            Gravar-Config $texto
            $m = Ligar-Monitor
            Confirmar ($m.WaitForExit(30000)) 'deveria sair'
            Confirmar ($m.ExitCode -eq 2) "código: $($m.ExitCode)"
        }
        Confirmar ((Ler-Log) -match 'O monitor não pode iniciar') 'aviso no log'
    }
}

if ($NoWindows) {   # usa o atalho do Windows, em uma pasta "Inicializar" fictícia
    $Testes['ligar, consultar e desligar'] = {
        $inicializar = Join-Path $Pasta 'Inicializar'
        New-Item -ItemType Directory -Path $inicializar | Out-Null
        function Chamar([string]$Acao) {
            # Vai para um arquivo: capturar direto esperaria o monitor, que continua aberto
            $saida = Join-Path $Pasta 'saida.txt'
            $p = Start-Process $PowerShell -PassThru -WindowStyle Hidden -RedirectStandardOutput $saida -ArgumentList (
                "-NoProfile -ExecutionPolicy Bypass -File `"$Pasta\monitor.ps1`" -Acao $Acao -Config `"$Config`" -PastaDados `"$Dados`" -PastaInicializar `"$inicializar`"")
            $null = $p.Handle   # sem isto, o 5.1 perde o código de saída
            Confirmar ($p.WaitForExit(60000)) "$Acao demorou demais"
            Confirmar ($p.ExitCode -eq 0) "$Acao terminou com código $($p.ExitCode): $(Get-Content -LiteralPath $saida -Raw)"
            Get-Content -LiteralPath $saida -Raw
        }
        try {
            Confirmar ((Chamar 'Ligar') -match 'Monitor LIGADO') 'ligar'
            Confirmar (@(Get-ChildItem -LiteralPath $inicializar -Filter *.lnk).Count -eq 1) 'atalho criado'
            Esperar { (Contar-Chamadas) -eq 1 } 'cópia ao ligar'
            Confirmar ((Chamar 'Status') -match 'Monitor: LIGADO') 'status ligado'
            Confirmar ((Chamar 'Ligar') -match 'Reiniciando[\s\S]*Monitor LIGADO') 'ligar de novo troca o monitor'
            Esperar { (Contar-Chamadas) -eq 2 } 'o monitor novo começou'
        } finally { $texto = Chamar 'Desligar' }
        Confirmar ($texto -match 'Monitor DESLIGADO') 'desligar'
        Confirmar (@(Get-ChildItem -LiteralPath $inicializar).Count -eq 0) 'atalho removido'
        Confirmar ((Chamar 'Status') -match 'Monitor: DESLIGADO') 'status desligado'
    }
}

# ---------- Execução ----------

$falhas = 0
foreach ($nome in $Testes.Keys) {
    Preparar
    try {
        & $Testes[$nome]
        Write-Host "[OK]    $nome"
    } catch {
        $falhas++
        Write-Host "[FALHA] $nome`n        $_`n--- log ---`n$(Ler-Log)-----------"
    } finally {
        foreach ($p in $Abertos) { Derrubar $p }
        $Abertos.Clear()
        Remove-Item -LiteralPath $Pasta -Recurse -Force -ErrorAction SilentlyContinue
    }
}
Write-Host "`n$($Testes.Count - $falhas) de $($Testes.Count) testes passaram."
exit ([int]($falhas -gt 0))
