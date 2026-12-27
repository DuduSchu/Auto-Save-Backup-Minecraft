# testar.ps1 - Testa a cópia com mundos fictícios, numa pasta temporária.
# Nunca toca nos seus mundos de verdade.
# Uso: powershell -ExecutionPolicy Bypass -File tests\testar.ps1

$raizDoProjeto = Split-Path $PSScriptRoot -Parent
$programa = Join-Path $raizDoProjeto 'backup.ps1'
. $programa
$powershell = (Get-Process -Id $PID).Path
$noWindows = [IO.Path]::DirectorySeparatorChar -eq '\'
$base = Join-Path ([IO.Path]::GetTempPath()) "teste-backup-$([guid]::NewGuid().ToString('N'))"
$script:falhas = 0
$script:total = 0

function Confirmar([bool]$Condicao, [string]$Texto) {
    if (-not $Condicao) { throw "esperado: $Texto" }
}

# Cria um mundo fictício com arquivos variados
function New-Mundo([string]$Pasta) {
    foreach ($sub in 'region', 'data/vazia', 'Construções [1]') { [void][IO.Directory]::CreateDirectory("$Pasta/$sub") }
    $nbt = [byte[]](10, 0, 0, 0)
    $arquivo = [IO.File]::Create("$Pasta/level.dat")
    $gzip = New-Object IO.Compression.GZipStream $arquivo, ([IO.Compression.CompressionMode]::Compress)
    $gzip.Write($nbt, 0, 4); $gzip.Dispose(); $arquivo.Dispose()
    $dados = New-Object byte[] 300000
    (New-Object Random 1).NextBytes($dados)
    [IO.File]::WriteAllBytes("$Pasta/region/r.0.0.mca", $dados)
    [IO.File]::WriteAllText("$Pasta/Construções [1]/anotação.txt", 'olá')
    [IO.File]::WriteAllBytes("$Pasta/region/vazio.mca", (New-Object byte[] 0))
    [IO.File]::WriteAllText("$Pasta/session.lock", 'x')
}

# Muda o mundo, como se tivesse jogado mais uma sessão
function Update-Mundo([string]$Pasta) { [IO.File]::AppendAllText("$Pasta/region/r.0.0.mca", [guid]::NewGuid().ToString()) }

# Impressão digital da pasta inteira, para provar que o original não mudou
function Get-Digital([string]$Pasta) {
    @(foreach ($f in [IO.Directory]::GetFiles($Pasta, '*', 'AllDirectories') | Sort-Object) {
        "$f $((Get-FileHash -LiteralPath $f).Hash) $([IO.File]::GetLastWriteTimeUtc($f).Ticks)" }) -join "`n"
}

# Monta uma situação nova: um mundo, um destino e um config.ini
function New-Cena([int]$Guardar = 3) {
    $pasta = "$base/$([guid]::NewGuid().ToString('N'))"
    New-Mundo "$pasta/saves/Mundo é [bom]"
    [IO.File]::WriteAllText("$pasta/config.ini",
        "; teste`r`n[backup]`r`npastas_dos_saves =`r`n    $pasta/saves`r`n    $pasta/inst/*/saves`r`ndestino = $pasta/copias`r`ncopias_para_guardar = $Guardar`r`n")
    [pscustomobject]@{
        Pasta = $pasta; Mundo = "$pasta/saves/Mundo é [bom]"; Config = "$pasta/config.ini"
        Copias = "$pasta/copias/Mundo é [bom]"
    }
}

function Copiar($Cena, [string]$Motivo = 'manual', [string]$Mundo = '') { Invoke-Backup $Cena.Config $Mundo $Motivo }
function Listar([string]$Pasta) { , @(if ([IO.Directory]::Exists($Pasta)) { Get-Copias $Pasta }) }
function Sobras($Cena) { @([IO.Directory]::GetFiles($Cena.Pasta, '*.parcial', 'AllDirectories')).Count }

# Renomeia uma cópia para uma data escolhida, para simular dias passados
function Set-Data([string]$Copia, [string]$Data) {
    $novo = [IO.Path]::Combine([IO.Path]::GetDirectoryName($Copia), "$Data.zip")
    [IO.File]::Move($Copia, $novo)
}

function Testar([string]$Nome, [scriptblock]$Bloco) {
    $script:total++
    # O bloco roda em área própria: funções trocadas dentro dele somem no fim
    try { & $Bloco 6>$null; Write-Host "ok      $Nome" }
    catch { $script:falhas++; Write-Host "FALHOU  $Nome`n        $($_.Exception.Message) (linha $($_.InvocationInfo.ScriptLineNumber))" }
}

Testar 'cópia fica conferida, completa e o original não muda' {
    $c = New-Cena
    $digital = Get-Digital $c.Mundo
    Confirmar ((Copiar $c) -eq 0) 'código 0'
    $copias = Listar $c.Copias
    Confirmar ($copias.Count -eq 1) 'uma cópia'
    $lida = Test-Copia $copias[0]
    Confirmar ($lida.Arquivos.Count -eq 4) 'quatro arquivos, sem session.lock'
    Confirmar ($lida.Manifesto.mundo -eq 'Mundo é [bom]' -and -not $lida.Manifesto.suspeita) 'manifesto certo'
    Confirmar ((Get-Digital $c.Mundo) -eq $digital) 'original igual'
    # Extrai com a ferramenta padrão do sistema e compara com o original
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::ExtractToDirectory($copias[0], "$($c.Pasta)/extraido")
    $fora = "$($c.Pasta)/extraido/Mundo é [bom]"
    Confirmar ([IO.Directory]::Exists("$fora/data/vazia")) 'pasta vazia mantida'
    foreach ($a in 'level.dat', 'region/r.0.0.mca', 'Construções [1]/anotação.txt') {
        Confirmar ((Get-FileHash -LiteralPath "$fora/$a").Hash -eq (Get-FileHash -LiteralPath "$($c.Mundo)/$a").Hash) "$a igual"
    }
}

Testar 'sem mudança não refaz; no mesmo dia, a mais nova substitui; em outro dia, soma' {
    $c = New-Cena
    [void](Copiar $c); $manha = (Listar $c.Copias)[0]
    Confirmar ((Copiar $c) -eq 0 -and (Listar $c.Copias)[0] -eq $manha) 'continua a mesma'
    Update-Mundo $c.Mundo
    Confirmar ((Copiar $c) -eq 0) 'código 0'
    $noite = Listar $c.Copias
    Confirmar ($noite.Count -eq 1 -and $noite[0] -ne $manha) 'só a da noite'
    Confirmar ([bool](Test-Copia $noite[0])) 'a da noite está íntegra'
    Set-Data $noite[0] '2020-01-01_20-00-00'; Update-Mundo $c.Mundo
    Confirmar ((Copiar $c) -eq 0 -and (Listar $c.Copias).Count -eq 2) 'um por dia, dois dias'
}

# Simula o fechamento do jogo depois de uma sessão
function Jogar($Cena, [double]$Minutos, [string]$Sessao, [string]$Motivo = 'fechamento') {
    Invoke-Backup $Cena.Config '' $Motivo $Minutos $Sessao
}

# Regrava um trecho no meio do arquivo de região, sem mudar o tamanho dele
function Set-Trecho([string]$Mundo, [int]$Bytes, [int]$Semente) {
    $dados = New-Object byte[] $Bytes
    (New-Object Random $Semente).NextBytes($dados)
    $f = New-Object IO.FileStream "$Mundo/region/r.1.0.mca", 'OpenOrCreate', 'ReadWrite'
    try { $f.Write($dados, 0, $Bytes); if ($f.Length -lt 4MB) { $f.SetLength(4MB) } } finally { $f.Dispose() }
}

Testar 'sessões curtas são puladas, mas os minutos se somam sem repetir' {
    $c = New-Cena
    Confirmar ((Jogar $c 2 'a') -eq 0) 'sem cópia boa, copia mesmo em sessão curta'
    $primeira = (Listar $c.Copias)[0]
    Set-Trecho $c.Mundo 2MB 1
    Confirmar ((Jogar $c 6 'b') -eq 4) 'seis minutos: pula'
    Confirmar ((Jogar $c 6 'c') -eq 4) 'sem mexer neste mundo, não soma'
    Confirmar ((Jogar $c 0 'ligou' 'inicializacao') -eq 4) 'ao ligar o PC, o que já foi visto não vira cópia suspeita'
    Set-Trecho $c.Mundo 2MB 2
    Confirmar ((Jogar $c 1 'd') -eq 4) 'sete minutos: pula'
    Set-Trecho $c.Mundo 2MB 3
    Confirmar ((Jogar $c 2 'd') -eq 4) 'a mesma sessão atualiza, não soma: oito minutos'
    Confirmar ((Listar $c.Copias)[0] -eq $primeira) 'a cópia antiga continua'
    Set-Trecho $c.Mundo 2MB 4
    Confirmar ((Jogar $c 3 'e') -eq 0 -and (Listar $c.Copias)[0] -ne $primeira) 'onze minutos: copia'
    Set-Trecho $c.Mundo 2MB 5
    Confirmar ((Jogar $c 5 'f') -eq 4) 'a contagem recomeçou'
}

Testar 'mudança pequena é pulada, mede o conteúdo e se soma' {
    $c = New-Cena
    Set-Trecho $c.Mundo 4MB 1
    Confirmar ((Jogar $c 60 'a') -eq 0) 'primeira'
    Set-Trecho $c.Mundo 600000 2
    Confirmar ((Jogar $c 60 'b') -eq 4) 'meio MB em um arquivo de 4 MB: pula'
    $f = [IO.File]::OpenWrite("$($c.Mundo)/region/r.1.0.mca")
    try { [void]$f.Seek(2MB, 'Begin'); $d = New-Object byte[] 600000; $f.Write($d, 0, $d.Length) } finally { $f.Dispose() }
    Confirmar ((Jogar $c 60 'c') -eq 0) 'somadas passam de 1 MB, com o mesmo tamanho de arquivo: copia'
    [IO.File]::Delete("$($c.Mundo)/region/r.1.0.mca")
    Confirmar ((Jogar $c 60 'd') -eq 0) 'arquivo grande apagado também é mudança'
}

Testar 'a cópia manual ignora os mínimos, e 0 desliga as regras' {
    $c = New-Cena
    [void](Copiar $c); Update-Mundo $c.Mundo
    $antes = (Listar $c.Copias)[0]
    Confirmar ((Jogar $c 1 'a') -eq 4) 'automática pula'
    Confirmar ((Copiar $c) -eq 0 -and (Listar $c.Copias)[0] -ne $antes) 'manual copia'
    [IO.File]::AppendAllText($c.Config, "minutos_minimos = 0`r`nmudanca_minima_mb = 0`r`n")
    Update-Mundo $c.Mundo
    Confirmar ((Jogar $c 1 'b') -eq 0) 'sem regras, copia'
}

Testar 'cópia suspeita não substitui a boa do mesmo dia' {
    $c = New-Cena
    [void](Copiar $c); $boa = (Listar $c.Copias)[0]; Update-Mundo $c.Mundo
    Confirmar ((Copiar $c 'inicializacao') -eq 0) 'código 0'
    Confirmar ((Listar $c.Copias).Count -eq 2 -and [IO.File]::Exists($boa)) 'as duas ficam'
}

Testar 'a lista mostra as cópias da mais nova para a mais antiga' {
    $c = New-Cena
    foreach ($data in '2025-12-31_23-50-00', '2026-01-02_08-05-09') {
        [void](Copiar $c); Set-Data (Listar $c.Copias)[0] $data; Update-Mundo $c.Mundo
    }
    [void][IO.Directory]::CreateDirectory("$($c.Pasta)/copias/Outra pasta")
    [void](Copiar $c 'inicializacao')
    $lista = [IO.File]::ReadAllText("$($c.Pasta)/copias/LISTA DE COPIAS.txt")
    $nova = $lista.IndexOf('02/01/2026 às 08:05:09'); $velha = $lista.IndexOf('31/12/2025 às 23:50:00')
    Confirmar ($nova -gt 0 -and $velha -gt $nova) 'ordem e formato das datas'
    Confirmar ($lista.IndexOf('SUSPEITA') -gt 0 -and $lista.IndexOf('SUSPEITA') -lt $nova) 'suspeita marcada, no topo'
    Confirmar (-not $lista.Contains('Outra pasta')) 'só pastas do programa'
}

if ($noWindows) {
    Testar 'COMECE-AQUI: extraído em pasta nova, cria a configuração, copia e liga o monitor' {
        $c = New-Cena
        $pasta = "$($c.Pasta)\programa novo"
        [void][IO.Directory]::CreateDirectory($pasta)
        foreach ($a in 'COMECE-AQUI.bat', 'backup.ps1', 'comum.ps1') { [IO.File]::Copy("$raizDoProjeto\$a", "$pasta\$a") }
        [IO.File]::Copy($c.Config, "$pasta\config.exemplo.ini")
        # Monitor fictício: só anota que foi chamado, sem mexer no Inicializar do Windows
        [IO.File]::WriteAllText("$pasta\monitor.ps1", 'param($Acao); [IO.File]::WriteAllText("$PSScriptRoot\ligou.txt", $Acao)')
        function Abrir { $texto = '' | & $env:ComSpec /c "`"$pasta\COMECE-AQUI.bat`"" 2>&1; "$texto [$LASTEXITCODE]" }
        $jogo = New-Object IO.FileStream "$($c.Mundo)\session.lock", 'Open', 'ReadWrite', 'ReadWrite'
        $jogo.Lock(0, [long]::MaxValue)
        try { $texto = Abrir } finally { $jogo.Dispose() }
        Confirmar ($texto -match 'Feche o Minecraft.*\[3\]' -and -not [IO.File]::Exists("$pasta\ligou.txt")) "jogo aberto: $texto"
        $texto = Abrir
        Confirmar ($texto -match 'TUDO PRONTO.*\[0\]') "pronto: $texto"
        Confirmar ([IO.File]::Exists("$pasta\config.ini") -and (Listar $c.Copias).Count -eq 1) 'configuração e cópia'
        Confirmar ([IO.File]::ReadAllText("$pasta\ligou.txt") -eq 'Ligar') 'monitor ligado'
        [IO.File]::Delete("$pasta\backup.ps1")
        $texto = Abrir
        Confirmar ($texto -match 'Extrair Tudo.*\[1\]') "dentro do ZIP: $texto"
    }
}

Testar 'cria o config.ini na primeira vez e nunca troca o que existe' {
    $pasta = "$base/primeira"
    [void][IO.Directory]::CreateDirectory($pasta)
    $modelo = "[backup]`npastas_dos_saves = $pasta`ndestino = $pasta/copias`ncopias_para_guardar = 5`nminutos_minimos = 2,5`n"
    [IO.File]::WriteAllText("$pasta/config.exemplo.ini", $modelo)
    Confirmar ((Read-Configuracao "$pasta/config.ini").MinutosMinimos -eq 2.5) 'criado e lido'
    [IO.File]::WriteAllText("$pasta/config.ini", $modelo.Replace('= 5', '= 7'))
    Confirmar ((Read-Configuracao "$pasta/config.ini").CopiasParaGuardar -eq 7) 'o ajuste da pessoa continua'
}

Testar 'guarda só as N mais novas e não toca em outros arquivos' {
    $c = New-Cena 2
    foreach ($dia in '01', '02', '03') {
        [void](Copiar $c); Set-Data (Listar $c.Copias)[0] "2020-01-${dia}_10-00-00"; Update-Mundo $c.Mundo
    }
    [IO.File]::WriteAllText("$($c.Copias)/meu.zip", 'pessoal')
    [void](Copiar $c)
    $nomes = @(foreach ($f in (Listar $c.Copias)) { [IO.Path]::GetFileName($f) })
    Confirmar ($nomes.Count -eq 2 -and $nomes[1] -eq '2020-01-03_10-00-00.zip') 'as duas mais novas'
    Confirmar ([IO.File]::Exists("$($c.Copias)/meu.zip")) 'arquivo pessoal intacto'
}

Testar 'com o Estrato em uso, não apaga nenhuma cópia, nem no destino extra' {
    $c = New-Cena 1
    $extra = "$($c.Pasta)/nuvem"
    [IO.File]::AppendAllText($c.Config, "destino_extra = $extra`r`ncopias_no_extra = 1`r`n")
    $antes = $env:LOCALAPPDATA
    try {
        $env:LOCALAPPDATA = "$($c.Pasta)/local"
        [void][IO.Directory]::CreateDirectory("$env:LOCALAPPDATA/Estrato")
        $ajustes = @{ Destino = "$($c.Pasta)/copias"; DestinoExtra = $extra; CopiaAutomatica = $true }
        [IO.File]::WriteAllText("$env:LOCALAPPDATA/Estrato/ajustes.json", ($ajustes | ConvertTo-Json))
        foreach ($dia in '01', '02') {
            [void](Copiar $c); Update-Mundo $c.Mundo
            foreach ($p in $c.Copias, "$extra/Mundo é [bom]") { Set-Data (Listar $p)[0] "2020-01-${dia}_10-00-00" }
        }
        Confirmar ((Copiar $c) -eq 0) 'a cópia continua funcionando'
        Confirmar ((Listar $c.Copias).Count -eq 3) 'as três ficam'
        Confirmar ((Listar "$extra/Mundo é [bom]").Count -eq 3) 'as da nuvem também'
    }
    finally { $env:LOCALAPPDATA = $antes }
    Update-Mundo $c.Mundo
    [void](Copiar $c)
    Confirmar ((Listar $c.Copias).Count -eq 1) 'sem o Estrato, vale o limite do config.ini'
}

Testar 'o Estrato só impede a limpeza da pasta de que ele cuida' {
    $c = New-Cena 1
    [void][IO.Directory]::CreateDirectory("$($c.Pasta)/copias/Mundo é [bom]")
    $antes = $env:LOCALAPPDATA
    try {
        $env:LOCALAPPDATA = "$($c.Pasta)/local"
        [void][IO.Directory]::CreateDirectory("$env:LOCALAPPDATA/Estrato")
        [void][IO.Directory]::CreateDirectory("$env:LOCALAPPDATA/Programs/Estrato")
        function Cuida($Ajustes) {
            $texto = if ($Ajustes -is [string]) { $Ajustes } else { $Ajustes | ConvertTo-Json }
            [IO.File]::WriteAllText("$env:LOCALAPPDATA/Estrato/ajustes.json", $texto)
            Test-EstratoCuida $c.Copias
        }
        $copias = "$($c.Pasta)/copias"
        Confirmar (Cuida @{ Destino = $copias; DestinoExtra = ''; CopiaAutomatica = $true }) 'é a pasta dele'
        Confirmar (Cuida @{ Destino = "$($c.Pasta)/x"; DestinoExtra = $copias; CopiaAutomatica = $true }) 'é a da nuvem dele'
        Confirmar (-not (Cuida @{ Destino = "$($c.Pasta)/cop"; DestinoExtra = ''; CopiaAutomatica = $true })) 'é outra pasta, de nome parecido'
        Confirmar (Cuida '{ cortado') 'ajustes ilegíveis: não apaga'
        Confirmar (Cuida '{}') 'ajustes incompletos: não apaga'
        $desligado = @{ Destino = $copias; DestinoExtra = ''; CopiaAutomatica = $false }
        Confirmar (-not (Cuida $desligado)) 'removido do Windows'
        [IO.File]::WriteAllText("$env:LOCALAPPDATA/Programs/Estrato/Estrato.exe", 'x')
        Confirmar (Cuida $desligado) 'só a cópia automática está desligada'
    }
    finally { $env:LOCALAPPDATA = $antes }
}

Testar 'cópia ao ligar o PC não apaga nem conta como boa' {
    $c = New-Cena 1
    [void](Copiar $c); Set-Data (Listar $c.Copias)[0] '2020-01-01_10-00-00'; Update-Mundo $c.Mundo
    [void](Copiar $c 'inicializacao')
    Confirmar ((Listar $c.Copias).Count -eq 2) 'a boa antiga continua'
    Confirmar ((Read-Copia (Listar $c.Copias)[0]).Manifesto.suspeita) 'marcada como suspeita'
}

Testar 'level.dat danificado: copia, mas preserva as antigas' {
    foreach ($dano in 'zeros', 'cortado', 'sumiu') {
        $c = New-Cena 1
        [IO.File]::Copy("$($c.Mundo)/level.dat", "$($c.Mundo)/level.dat_old")
        [void](Copiar $c); Set-Data (Listar $c.Copias)[0] '2020-01-01_10-00-00'
        $bom = [IO.File]::ReadAllBytes("$($c.Mundo)/level.dat")
        switch ($dano) {
            'zeros' { [IO.File]::WriteAllBytes("$($c.Mundo)/level.dat", (New-Object byte[] 500)) }
            'cortado' { [IO.File]::WriteAllBytes("$($c.Mundo)/level.dat", $bom[0..($bom.Length - 5)]) }
            'sumiu' { [IO.File]::Delete("$($c.Mundo)/level.dat") }
        }
        Confirmar ((Copiar $c) -eq 0 -and (Listar $c.Copias).Count -eq 2) "preserva a boa ($dano)"
        Confirmar ((Read-Copia (Listar $c.Copias)[0]).Manifesto.suspeita) "marca como suspeita ($dano)"
    }
}

Testar 'erro no meio não deixa cópia nem apaga antigas' {
    $c = New-Cena 1
    [void](Copiar $c); $antiga = (Listar $c.Copias)[0]; Update-Mundo $c.Mundo
    $script:vezes = 0
    function Add-ArquivoAoZip { if (++$script:vezes -ge 2) { throw (New-Object IO.IOException 'disco cheio (simulado)') }; 'x' }
    Confirmar ((Copiar $c) -eq 1) 'código 1'
    Confirmar (((Listar $c.Copias) -join '|') -eq $antiga -and (Sobras $c) -eq 0) 'só a antiga, sem sobras'
}

Testar 'cópia gravada com defeito é recusada' {
    $c = New-Cena 1
    [void](Copiar $c); $antiga = (Listar $c.Copias)[0]; Update-Mundo $c.Mundo
    $original = ${function:Write-Zip}
    function Write-Zip([string]$Caminho, $Mundo, $Inventario, [string]$Motivo, [bool]$Suspeita) {
        & $original $Caminho $Mundo $Inventario $Motivo $Suspeita
        $bytes = [IO.File]::ReadAllBytes($Caminho)   # estraga um trecho do meio
        foreach ($i in 1..20) { $bytes[[int]($bytes.Length / 2) + $i] = $bytes[[int]($bytes.Length / 2) + $i] -bxor 255 }
        [IO.File]::WriteAllBytes($Caminho, $bytes)
    }
    Confirmar ((Copiar $c) -eq 1) 'código 1'
    Confirmar (((Listar $c.Copias) -join '|') -eq $antiga -and (Sobras $c) -eq 0) 'só a antiga, sem sobras'
}

Testar 'mundo alterado durante a cópia é recusado com código 3' {
    $c = New-Cena
    $original = ${function:Write-Zip}
    function Write-Zip([string]$Caminho, $Mundo, $Inventario, [string]$Motivo, [bool]$Suspeita) {
        & $original $Caminho $Mundo $Inventario $Motivo $Suspeita
        Update-Mundo $Mundo.Pasta
    }
    Confirmar ((Copiar $c) -eq 3 -and (Listar $c.Copias).Count -eq 0 -and (Sobras $c) -eq 0) 'nenhuma cópia'
}

Testar 'programa morto no meio (queda de luz) não deixa cópia falsa' {
    $c = New-Cena
    $grande = New-Object byte[] 60MB
    (New-Object Random 2).NextBytes($grande)
    foreach ($i in 1..5) { [IO.File]::WriteAllBytes("$($c.Mundo)/region/r.$i.0.mca", $grande) }
    $digital = Get-Digital $c.Mundo
    $argumentos = '-NoProfile -File "{0}" -Config "{1}"' -f $programa, $c.Config
    if ($noWindows) { $argumentos = "-ExecutionPolicy Bypass $argumentos" }
    $processo = Start-Process $powershell $argumentos -PassThru -RedirectStandardOutput "$($c.Pasta)/saida.txt"
    $limite = (Get-Date).AddSeconds(60)
    while ((Sobras $c) -eq 0 -and -not $processo.HasExited -and (Get-Date) -lt $limite) { Start-Sleep -Milliseconds 20 }
    Confirmar (-not $processo.HasExited) 'ainda copiando'
    $processo.Kill(); $processo.WaitForExit()
    Confirmar ((Listar $c.Copias).Count -eq 0 -and (Sobras $c) -eq 1) 'só o provisório'
    Confirmar ((Get-Digital $c.Mundo) -eq $digital) 'original igual'
    Confirmar ((Copiar $c) -eq 0 -and (Listar $c.Copias).Count -eq 1 -and (Sobras $c) -eq 0) 'a próxima limpa e copia'
}

Testar 'destino extra recebe a cópia, guarda só as N e se recupera de falha' {
    $c = New-Cena 5
    $extra = "$($c.Pasta)/nuvem"
    [IO.File]::AppendAllText($c.Config, "destino_extra = $extra`r`ncopias_no_extra = 1`r`n")
    [IO.File]::WriteAllText($extra, 'x')   # um arquivo no lugar da pasta simula a nuvem fora do ar
    Confirmar ((Copiar $c) -eq 1 -and (Listar $c.Copias).Count -eq 1) 'principal boa e código 1'
    [IO.File]::Delete($extra)
    Confirmar ((Copiar $c) -eq 0) 'a próxima leva a que faltou'
    $la = Listar "$extra/Mundo é [bom]"
    Confirmar ($la.Count -eq 1 -and (Test-Copia $la[0]).Arquivos.Count -eq 4) 'extra conferida'
    Update-Mundo $c.Mundo
    Confirmar ((Copiar $c) -eq 0 -and (Listar $c.Copias).Count -eq 1) 'principal: uma por dia'
    Confirmar ((Listar "$extra/Mundo é [bom]").Count -eq 1 -and (Sobras $c) -eq 0) 'extra guarda uma'
}

Testar 'mundos de mesmo nome em modpacks diferentes não se misturam' {
    $c = New-Cena
    foreach ($pack in 'A', 'B') { New-Mundo "$($c.Pasta)/inst/$pack/saves/Igual" }
    foreach ($vez in 1, 2) { Confirmar ((Copiar $c) -eq 0) 'código 0' }
    $origens = @(foreach ($p in 'Igual', 'Igual (2)') {
        $l = Listar "$($c.Pasta)/copias/$p"; Confirmar ($l.Count -eq 1) "uma cópia em $p"; (Read-Copia $l[0]).Manifesto.origem })
    Confirmar ($origens[0] -ne $origens[1]) 'origens diferentes'
}

Testar 'pasta que já existia no destino não é usada' {
    $c = New-Cena
    [void][IO.Directory]::CreateDirectory($c.Copias)
    [IO.File]::WriteAllText("$($c.Copias)/2020-01-01_10-00-00.zip", 'cópia feita à mão')
    Confirmar ((Copiar $c) -eq 0 -and (Listar "$($c.Copias) (2)").Count -eq 1 -and (Listar $c.Copias).Count -eq 1) 'usa outra pasta'
}

Testar 'o mesmo mundo visto por um atalho de pasta entra uma vez só' {
    $c = New-Cena
    [void][IO.Directory]::CreateDirectory("$($c.Pasta)/inst/atalho")
    $tipo = 'SymbolicLink'; if ($noWindows) { $tipo = 'Junction' }
    [void](New-Item -ItemType $tipo -Path "$($c.Pasta)/inst/atalho/saves" -Value "$($c.Pasta)/saves")
    Confirmar (@(Get-Mundos (Read-Configuracao $c.Config)).Count -eq 1) 'um mundo'
}

Testar 'atalho dentro do mundo é recusado, não ignorado' {
    $c = New-Cena
    $tipo = 'SymbolicLink'; if ($noWindows) { $tipo = 'Junction' }
    [void](New-Item -ItemType $tipo -Path "$($c.Pasta)/saves/x" -Value $c.Pasta)
    [IO.Directory]::Move("$($c.Pasta)/saves/x", "$($c.Mundo)/atalho")
    Confirmar ((Copiar $c) -eq 1 -and (Listar $c.Copias).Count -eq 0) 'código 1'
}

Testar 'configuração errada devolve código 2' {
    $c = New-Cena
    $bom = [IO.File]::ReadAllText($c.Config)
    $ruins = @(
        $bom.Replace('guardar = 3', 'guardar = 0'), "${bom}minutos_minimos = -1`r`n", $bom.Replace('destino', 'outra'),
        $bom.Replace("destino = $($c.Pasta)/copias", 'destino = copias'),
        $bom.Replace("$($c.Pasta)/copias", "$($c.Mundo)/copias"))
    foreach ($ruim in $ruins) {
        [IO.File]::WriteAllText($c.Config, $ruim)
        $codigo = 0
        try { [void](Copiar $c) } catch { $codigo = $_.Exception.Data['Codigo'] }
        Confirmar ($codigo -eq 2) 'código 2'
    }
}

Testar 'o modelo de configuração é válido' {
    if (-not $noWindows) { $env:APPDATA = '/x'; $env:USERPROFILE = '/x' }
    $o = Read-Configuracao (Join-Path $raizDoProjeto 'config.exemplo.ini')
    Confirmar ($o.PastasDosSaves.Count -eq 1 -and $o.CopiasParaGuardar -eq 5) 'opções lidas'
    # Tirar o ; reativa o CurseForge
    [void][IO.Directory]::CreateDirectory($base)
    $texto = [IO.File]::ReadAllText((Join-Path $raizDoProjeto 'config.exemplo.ini')).Replace('; %USERPROFILE%', '%USERPROFILE%')
    [IO.File]::WriteAllText("$base/reativado.ini", $texto)
    Confirmar ((Read-Configuracao "$base/reativado.ini").PastasDosSaves.Count -eq 2) 'CurseForge reativado'
    Confirmar ($o.MinutosMinimos -eq 10 -and $o.MudancaMinimaMB -eq 1 -and $o.EsperaLauncher -eq 0) 'regras lidas'
}

Testar 'duas cópias ao mesmo tempo: a segunda sai com código 3' {
    $c = New-Cena
    [void](Copiar $c)
    $trava = New-Object IO.FileStream "$($c.Pasta)/copias/.backup.lock", 'Open', 'ReadWrite', 'None'
    try { $codigo = 0; try { [void](Copiar $c) } catch { $codigo = $_.Exception.Data['Codigo'] } } finally { $trava.Dispose() }
    Confirmar ($codigo -eq 3) 'código 3'
}

if ($noWindows) {
    Testar 'mundo aberto no jogo é recusado com código 3' {
        $c = New-Cena
        $jogo = New-Object IO.FileStream "$($c.Mundo)/session.lock", 'Open', 'ReadWrite', 'ReadWrite'
        $jogo.Lock(0, [long]::MaxValue)   # a mesma trava que o Minecraft usa
        try { Confirmar ((Copiar $c) -eq 3 -and (Listar $c.Copias).Count -eq 0) 'código 3' } finally { $jogo.Dispose() }
        Confirmar ((Copiar $c) -eq 0) 'depois de fechar, copia'
    }
}

Testar 'o programa chamado de verdade devolve os códigos certos' {
    $c = New-Cena
    $extra = @(); if ($noWindows) { $extra = '-ExecutionPolicy', 'Bypass' }
    [void](& $powershell -NoProfile @extra -File $programa -Config $c.Config -Motivo fechamento)
    Confirmar ($LASTEXITCODE -eq 0 -and (Listar $c.Copias).Count -eq 1) 'código 0'
    [void](& $powershell -NoProfile @extra -File $programa -Config $c.Config -Mundo 'não existe')
    Confirmar ($LASTEXITCODE -eq 2) 'código 2'
}

try { Remove-Item -LiteralPath $base -Recurse -Force } catch { Write-Host "Aviso: sobrou a pasta de teste $base" }
Write-Host "`n$($script:total - $script:falhas) de $($script:total) testes passaram."
if ($script:falhas) { exit 1 }
exit 0
