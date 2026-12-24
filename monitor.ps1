<#
  Monitor do Minecraft: quando o jogo e o launcher fecham, dispara a cópia do save.
  Também dispara uma cópia ao ligar o PC, para o caso de ter faltado luz com o jogo aberto.

  Este programa NUNCA altera nem apaga saves ou cópias: só lê a pasta do jogo e chama o backup.ps1.

  Uso:  monitor.ps1 -Acao Ligar | Desligar | Status      (Executar é usado pelo próprio Windows)
#>
[CmdletBinding()]
param(
    [ValidateSet('Ligar', 'Desligar', 'Status', 'Executar')]
    [string]$Acao = 'Status',

    # O mesmo config.ini do programa de cópia; vazio = o que está ao lado deste arquivo
    [string]$Config = '',

    # Pasta do log e dos arquivos de controle
    [string]$PastaDados = (Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'BackupMinecraft'),

    # Pasta "Inicializar" do Windows (trocada só nos testes)
    [string]$PastaInicializar = [Environment]::GetFolderPath('Startup')
)

# Aqui e não no param: lá o PowerShell 5.1 ainda não preencheu o $PSScriptRoot
if (-not $Config) { $Config = Join-Path $PSScriptRoot 'config.ini' }

. (Join-Path $PSScriptRoot 'comum.ps1')   # leitura do config.ini e das pastas de saves

$ProgramaCopia   = Join-Path $PSScriptRoot 'backup.ps1'
$ArquivoLog      = Join-Path $PastaDados 'monitor.log'
$ArquivoTrava    = Join-Path $PastaDados 'monitor.lock'     # impede dois monitores ao mesmo tempo
$ArquivoParar    = Join-Path $PastaDados 'parar'            # pedido para o monitor encerrar
$ArquivoPendente = Join-Path $PastaDados 'copia-pendente'   # existe enquanto houver sessão sem cópia
$Atalho          = if ($PastaInicializar) { Join-Path $PastaInicializar 'Backup Minecraft - Monitor.lnk' }

# ---------- Apoio ----------

function Write-Log([string]$Mensagem, [string]$Nivel = 'INFO') {
    # Uma falha no log (disco cheio, arquivo aberto) não pode derrubar o monitor
    try {
        # Passou de 1 MB: guarda como .antigo e começa outro
        if ((Test-Path -LiteralPath $ArquivoLog) -and (Get-Item -LiteralPath $ArquivoLog).Length -gt 1MB) {
            Move-Item -LiteralPath $ArquivoLog -Destination "$ArquivoLog.antigo" -Force
        }
        $linha = '{0:yyyy-MM-dd HH:mm:ss} [{1}] {2}' -f (Get-Date), $Nivel, $Mensagem
        # Deixa outros lerem o log ao mesmo tempo (status-monitor.bat). O Add-Content não deixa
        # e perdia a linha. Se ainda assim estiver em uso, tenta de novo por um instante.
        for ($i = 1; ; $i++) {
            try { $fluxo = [IO.File]::Open($ArquivoLog, 'Append', 'Write', 'ReadWrite, Delete'); break }
            catch { if ($i -eq 10) { throw }; Start-Sleep -Milliseconds 50 }
        }
        $texto = New-Object IO.StreamWriter $fluxo, ([Text.Encoding]::UTF8)
        try { $texto.WriteLine($linha) } finally { $texto.Dispose() }
    } catch { Write-Warning "Não foi possível gravar o log: $_" }
}

function Read-Opcoes {
    $geral = Read-Configuracao $Config   # do comum.ps1, a mesma leitura do programa de cópia
    # Tempos em segundos; podem ser trocados na seção [monitor] do config.ini
    $opcoes = @{
        intervalo             = 5      # de quanto em quanto tempo olha se o jogo está aberto
        tempo_sem_gravacao    = 10     # quanto tempo os arquivos precisam ficar parados
        espera_maxima         = 300    # limite dessa espera em cada tentativa
        espera_nova_tentativa = 60     # pausa antes de tentar de novo
        tentativas            = 3      # depois de tantas falhas seguidas, passa a usar a espera longa
        espera_longa          = 1800   # por exemplo, enquanto o HD externo estiver desconectado
    }
    $secao = $geral.Secoes['monitor']
    if ($secao) {
        foreach ($chave in @($secao.Keys)) {
            if (-not $opcoes.ContainsKey($chave)) { throw "Opção desconhecida na seção [monitor]: $chave" }
            $numero = 0.0
            $ok = [double]::TryParse($secao[$chave], 'Float', [Globalization.CultureInfo]::InvariantCulture, [ref]$numero)
            if (-not $ok -or $numero -le 0) { throw "O valor de '$chave' na seção [monitor] precisa ser um número maior que zero." }
            $opcoes[$chave] = $numero
        }
    }
    $opcoes['pastas'] = $geral.PastasDosSaves
    $opcoes['espera_launcher'] = $geral.EsperaLauncher   # em minutos; 0 = sem limite
    $opcoes
}

# ---------- Encontrar o jogo ----------

function Get-LinhaDeComando($Processo) {
    # ATENÇÃO: a linha contém o token de login do jogo. Nunca gravar no log!
    if ($PSVersionTable.PSVersion.Major -ge 6) { return $Processo.CommandLine }
    $dados = Get-CimInstance Win32_Process -Filter "ProcessId=$($Processo.Id)" -Property CommandLine -ErrorAction SilentlyContinue
    if ($dados) { $dados.CommandLine }
}

$script:JaVistos = @{}   # processo -> é o jogo? (evita consultar a linha de comando a cada volta)

function Test-JogoAberto {
    # O Minecraft Java roda como javaw.exe, igual a outros programas; a linha de comando diferencia
    $atuais = @{}
    foreach ($p in @(Get-Process -Name 'javaw', 'java' -ErrorAction SilentlyContinue)) {
        if ($script:JaVistos.ContainsKey($p.Id)) {
            $atuais[$p.Id] = $script:JaVistos[$p.Id]
        } else {
            $linha = Get-LinhaDeComando $p
            # Sem permissão para ler, trata como jogo: uma cópia a mais não faz mal; uma a menos, sim
            $atuais[$p.Id] = [string]::IsNullOrEmpty($linha) -or $linha -match '--gameDir|net\.minecraft'
        }
    }
    $script:JaVistos = $atuais
    $atuais.Values -contains $true
}

function Test-LauncherAberto {
    # Nomes exatos, para não confundir com o Minecraft Bedrock (Minecraft.Windows.exe)
    @(Get-Process -Name 'Minecraft', 'MinecraftLauncher' -ErrorAction SilentlyContinue).Count -gt 0
}

# ---------- Esperar os arquivos pararem ----------

function Get-RetratoSaves([string[]]$Pastas) {
    # Quantidade, tamanho e última gravação dos arquivos: se mudar, ainda há gravação
    $quantidade = 0; $tamanho = [long]0; $ultima = [long]0
    foreach ($pasta in $Pastas) {
        foreach ($raiz in @(Expand-Pasta $pasta)) {
            foreach ($a in Get-ChildItem -LiteralPath $raiz -Recurse -File -Force -ErrorAction SilentlyContinue) {
                $quantidade++; $tamanho += $a.Length
                if ($a.LastWriteTimeUtc.Ticks -gt $ultima) { $ultima = $a.LastWriteTimeUtc.Ticks }
            }
        }
    }
    "$quantidade|$tamanho|$ultima"
}

function Wait-SavesParados($Opcoes) {
    # Devolve 'parado', 'jogo aberto', 'desligar' ou 'tempo esgotado'
    $total = [Diagnostics.Stopwatch]::StartNew()
    $retrato = Get-RetratoSaves $Opcoes.pastas
    $parado = [Diagnostics.Stopwatch]::StartNew()
    while ($true) {
        if (Test-Path -LiteralPath $ArquivoParar) { return 'desligar' }
        if (Test-JogoAberto) { return 'jogo aberto' }
        if ($parado.Elapsed.TotalSeconds -ge $Opcoes.tempo_sem_gravacao) { return 'parado' }
        if ($total.Elapsed.TotalSeconds -gt $Opcoes.espera_maxima) { return 'tempo esgotado' }
        Start-Sleep -Milliseconds ([int](1000 * [Math]::Min(2, $Opcoes.tempo_sem_gravacao / 4)))
        $novo = Get-RetratoSaves $Opcoes.pastas
        if ($novo -ne $retrato) { $retrato = $novo; $parado.Restart() }
    }
}

# ---------- Cópia ----------

function Invoke-Copia([string]$Motivo, $Sessao) {
    # Chama o backup.ps1 em outro processo e devolve o código de saída
    # (0 = deu certo, 4 = sessão curta ou com pouca mudança).
    # O motivo "inicializacao" faz o backup.ps1 não apagar nenhuma cópia antiga.
    $powershell = (Get-Process -Id $PID).Path
    $duracao = @()
    if ($Motivo -eq 'fechamento' -and $Sessao -and $Sessao.minutos -ge 0) {
        $duracao = '-Minutos', $Sessao.minutos.ToString('0.00', [Globalization.CultureInfo]::InvariantCulture), '-Sessao', $Sessao.id
    }
    $ErrorActionPreference = 'Continue'   # com 'Stop', o 5.1 trataria qualquer aviso do programa como falha
    $saida = & $powershell -NoProfile -NonInteractive -ExecutionPolicy Bypass -File $ProgramaCopia -Config $Config -Motivo $Motivo @duracao 2>&1
    $codigo = $LASTEXITCODE
    foreach ($linha in @($saida)) { if ("$linha".Trim()) { Write-Log "  cópia: $linha" } }
    $codigo
}

# ---------- Laço principal ----------

# Sessão de jogo que ainda não teve cópia. Fica no disco para sobreviver a uma queda de luz.
# minutos = -1 quando não se sabe quando o jogo abriu; fechada = o jogo fechou normalmente
function New-Sessao { [pscustomobject]@{ id = [guid]::NewGuid().ToString('N'); minutos = 0.0; fechada = $false } }
function Save-Sessao($Sessao) { Set-Content -LiteralPath $ArquivoPendente -Value ($Sessao | ConvertTo-Json) }

function Read-Sessao {
    # Arquivo ilegível ou de uma versão antiga conta como sessão interrompida
    if (-not (Test-Path -LiteralPath $ArquivoPendente)) { return }
    try {
        $lida = Get-Content -LiteralPath $ArquivoPendente -Raw | ConvertFrom-Json
        [pscustomobject]@{ id = [string]$lida.id; minutos = [double]$lida.minutos; fechada = [bool]$lida.fechada }
    } catch { $s = New-Sessao; $s.minutos = -1.0; $s }
}

function Open-Trava {
    # O Windows libera a trava sozinho se o monitor cair. Devolve nada se ela já estiver em uso.
    try { [IO.File]::Open($ArquivoTrava, 'OpenOrCreate', 'ReadWrite', 'None') } catch { }
}

function Start-Monitor {
    New-Item -ItemType Directory -Path $PastaDados -Force | Out-Null
    # Insiste um pouco, porque o comando "Status" segura a trava por um instante
    $trava = $null
    for ($i = 0; $i -lt 10 -and -not $trava; $i++) {
        $trava = Open-Trava
        if (-not $trava) { Start-Sleep -Milliseconds 300 }
    }
    if (-not $trava) {
        Write-Log 'O monitor já está ligado; esta segunda abertura foi ignorada.' 'AVISO'
        return
    }
    try {
        Remove-Item -LiteralPath $ArquivoParar -Force -ErrorAction SilentlyContinue
        try { (Get-Process -Id $PID).PriorityClass = 'BelowNormal' } catch { }   # não atrapalha o jogo
        try { $opcoes = Read-Opcoes } catch {
            Write-Log "O monitor não pode iniciar. $_" 'ERRO'
            exit 2
        }
        Write-Log 'Monitor ligado.'
        if (Test-Path -LiteralPath $ArquivoPendente) {
            Write-Log 'A última sessão ficou sem cópia (queda de luz, desligamento ou falha).' 'AVISO'
        }
        Watch-Jogo $opcoes
        Write-Log 'Monitor desligado a pedido.'
        Remove-Item -LiteralPath $ArquivoParar -Force -ErrorAction SilentlyContinue
    } finally { $trava.Dispose() }
}

function Watch-Jogo($Opcoes) {
    $motivo = 'inicializacao'   # cópia que falta fazer: 'inicializacao', 'fechamento' ou nenhuma
    $jogando = $false
    $falhas = 0
    $proxima = Get-Date
    $relogio = $null            # mede o tempo com o jogo aberto
    $launcherDesde = $null      # desde quando a cópia espera o launcher fechar
    $primeiraVolta = $true
    $sessao = Read-Sessao
    # O jogo fechou bem, mas o PC foi desligado antes da cópia: é uma cópia normal, não suspeita
    if ($sessao -and $sessao.fechada) { $motivo = 'fechamento' }
    while (-not (Test-Path -LiteralPath $ArquivoParar)) {
        try {
            $aberto = Test-JogoAberto
            if ($aberto -and -not $jogando) {
                $jogando = $true
                Write-Log 'Minecraft aberto.'
                # Sem cópia desde a sessão anterior: continua a mesma, somando os minutos
                if (-not $sessao) { $sessao = New-Sessao }
                if ($primeiraVolta) { $sessao.minutos = -1.0 }   # já estava aberto: duração desconhecida
                $sessao.fechada = $false
                Save-Sessao $sessao   # se faltar luz agora, saberemos ao religar
                $relogio = [Diagnostics.Stopwatch]::StartNew()
                $launcherDesde = $null
            } elseif ($jogando -and -not $aberto) {
                $jogando = $false
                $motivo = 'fechamento'; $falhas = 0; $proxima = Get-Date
                if ($sessao.minutos -ge 0) { $sessao.minutos += $relogio.Elapsed.TotalMinutes }
                $sessao.fechada = $true
                Save-Sessao $sessao
                Write-Log 'Minecraft fechado. Esperando os arquivos pararem de ser gravados.'
            }
            $primeiraVolta = $false

            # A cópia só começa com o launcher fechado
            $esperarLauncher = $false
            if ($motivo -and -not $aberto -and (Test-LauncherAberto)) {
                if (-not $launcherDesde) {
                    $launcherDesde = [Diagnostics.Stopwatch]::StartNew()
                    Write-Log 'Esperando o launcher do Minecraft fechar para fazer a cópia.'
                }
                $esperarLauncher = $Opcoes.espera_launcher -eq 0 -or $launcherDesde.Elapsed.TotalMinutes -lt $Opcoes.espera_launcher
            } else { $launcherDesde = $null }

            if ($motivo -and -not $aberto -and -not $esperarLauncher -and (Get-Date) -ge $proxima) {
                $situacao = Wait-SavesParados $Opcoes
                if ($situacao -eq 'tempo esgotado') {
                    Write-Log 'Os arquivos ainda estão sendo gravados; a cópia foi adiada.' 'AVISO'
                } elseif ($situacao -eq 'parado') {
                    $codigo = Invoke-Copia $motivo $sessao
                    if ($codigo -in 0, 4) {
                        if ($codigo -eq 0) { Write-Log "Cópia concluída ($motivo)." }
                        else { Write-Log 'Nenhuma cópia nova: a sessão foi curta ou mudou pouco. Ela conta na próxima.' }
                        Remove-Item -LiteralPath $ArquivoPendente -Force -ErrorAction SilentlyContinue
                        $sessao = $null
                        $motivo = ''
                    } elseif ($codigo -eq 3) {
                        # Mundo em uso ou outra cópia em andamento: só esperar
                        Write-Log 'O save ainda está em uso; vou tentar de novo.' 'AVISO'
                    } else {
                        $falhas++
                        Write-Log "A cópia ($motivo) falhou: código $codigo, tentativa $falhas." 'ERRO'
                        if (-not $sessao) { $sessao = New-Sessao; $sessao.minutos = -1.0 }
                        Save-Sessao $sessao
                        if ($falhas -eq $Opcoes.tentativas) {
                            Write-Log "Várias falhas seguidas. Vou tentar a cada $($Opcoes.espera_longa / 60) minutos até conseguir." 'ERRO'
                        }
                    }
                }
                $espera = if ($falhas -ge $Opcoes.tentativas) { $Opcoes.espera_longa } else { $Opcoes.espera_nova_tentativa }
                $proxima = (Get-Date).AddSeconds($espera)
            }
        } catch {
            # Um erro inesperado não pode encerrar a proteção
            Write-Log "Erro inesperado; o monitor continua ligado. $_" 'ERRO'
            $proxima = (Get-Date).AddSeconds($Opcoes.espera_nova_tentativa)
        }
        Start-Sleep -Milliseconds ([int](1000 * $Opcoes.intervalo))
    }
}

# ---------- Ligar, desligar e consultar ----------

function Test-MonitorLigado {
    if (-not (Test-Path -LiteralPath $ArquivoTrava)) { return $false }
    $trava = Open-Trava
    if ($trava) { $trava.Dispose(); return $false }
    $true   # a trava está em uso: há um monitor rodando
}

function Wait-Monitor([bool]$Ligado, [int]$Segundos) {
    $relogio = [Diagnostics.Stopwatch]::StartNew()
    while ((Test-MonitorLigado) -ne $Ligado) {
        if ($relogio.Elapsed.TotalSeconds -gt $Segundos) { return $false }
        Start-Sleep -Milliseconds 500
    }
    $true
}

function Enable-Monitor {
    Read-Opcoes | Out-Null   # para aqui se a configuração estiver errada
    if (-not (Test-Path -LiteralPath $ProgramaCopia)) { throw "Programa de cópia não encontrado: $ProgramaCopia" }
    New-Item -ItemType Directory -Path $PastaDados -Force | Out-Null

    # Um monitor já ligado pode ser de uma versão ou pasta antiga: troca pelo atual
    if (Test-MonitorLigado) {
        Set-Content -LiteralPath $ArquivoParar -Value 'parar'
        Write-Host 'Já havia um monitor ligado. Reiniciando...'
        if (-not (Wait-Monitor $false 120)) { throw 'Há uma cópia em andamento. Espere alguns minutos e tente de novo.' }
    }

    # Atalho na pasta "Inicializar": não precisa de administrador e é fácil de remover
    $lnk = (New-Object -ComObject WScript.Shell).CreateShortcut($Atalho)
    $lnk.TargetPath = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
    $lnk.Arguments = '-NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File "{0}" -Acao Executar -Config "{1}" -PastaDados "{2}"' -f
        $PSCommandPath, (Resolve-Path -LiteralPath $Config).ProviderPath, $PastaDados
    $lnk.WindowStyle = 7   # começa minimizado, antes de se esconder
    $lnk.Description = 'Copia os saves quando o Minecraft fecha'
    $lnk.Save()

    Start-Process -FilePath $Atalho
    if (-not (Wait-Monitor $true 30)) { throw "O monitor não iniciou. Veja o log: $ArquivoLog" }
    Write-Host 'Monitor LIGADO. Ele também vai iniciar junto com o Windows.'
}

function Disable-Monitor {
    if (Test-Path -LiteralPath $Atalho) { Remove-Item -LiteralPath $Atalho -Force }
    if (Test-MonitorLigado) {
        Set-Content -LiteralPath $ArquivoParar -Value 'parar'   # pede para sair, sem forçar
        Write-Host 'Desligando. Se houver uma cópia em andamento, ela termina antes...'
        if (-not (Wait-Monitor $false 120)) {
            Write-Host 'Ainda há uma cópia em andamento. O monitor desliga sozinho quando ela terminar.'
            return
        }
    }
    Write-Host 'Monitor DESLIGADO. As cópias já feitas continuam guardadas.'
}

function Show-Status {
    Write-Host "Monitor: $(if (Test-MonitorLigado) { 'LIGADO' } else { 'DESLIGADO' })"
    Write-Host "Inicia com o Windows: $(if (Test-Path -LiteralPath $Atalho) { 'SIM' } else { 'NÃO' })"
    Write-Host "Log: $ArquivoLog"
    if (Test-Path -LiteralPath $ArquivoLog) { Get-Content -LiteralPath $ArquivoLog -Tail 15 -Encoding UTF8 | Write-Host }
}

try {
    switch ($Acao) {
        'Ligar'    { Enable-Monitor }
        'Desligar' { Disable-Monitor }
        'Status'   { Show-Status }
        'Executar' { Start-Monitor }
    }
} catch {
    Write-Host "ERRO: $_" -ForegroundColor Red
    exit 2
}
