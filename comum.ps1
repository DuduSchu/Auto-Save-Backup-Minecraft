# comum.ps1 - Funções usadas por mais de um programa do projeto.
# Este arquivo não faz nada sozinho: os outros o carregam no início.
# Feito para o Windows PowerShell 5.1, que já vem no Windows.

Set-StrictMode -Version 2
$ErrorActionPreference = 'Stop'   # qualquer erro interrompe, em vez de seguir em silêncio
Add-Type -AssemblyName System.IO.Compression

# Cópias prontas têm exatamente este formato de nome: 2026-01-31_20-15-00.zip
$NomeDeCopia = '^\d{4}-\d{2}-\d{2}_\d{2}-\d{2}-\d{2}\.zip$'

# Cria um erro com código de saída: 1 = falha, 2 = configuração, 3 = tente mais tarde
function New-Falha([string]$Mensagem, [int]$Codigo = 1) {
    $erro = New-Object System.Exception $Mensagem
    $erro.Data['Codigo'] = $Codigo
    return $erro
}

# Na primeira vez, cria o config.ini a partir do modelo que fica ao lado dele.
# Nunca altera um config.ini que já existe.
function Initialize-Configuracao([string]$Caminho) {
    if ([IO.File]::Exists($Caminho)) { return }
    $modelo = [IO.Path]::Combine([IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($Caminho)), 'config.exemplo.ini')
    if (-not [IO.File]::Exists($modelo)) {
        throw (New-Falha "Não achei a configuração '$Caminho' nem o modelo config.exemplo.ini. Baixe o programa de novo." 2)
    }
    try { [IO.File]::Copy($modelo, $Caminho, $false) }
    catch { throw (New-Falha "Não consegui criar a configuração '$Caminho': $($_.Exception.GetBaseException().Message)" 2) }
    Write-Host "Primeira vez: criei a configuração $Caminho. Para mudar algo, abra-a no Bloco de Notas."
}

# Lê um número a partir de zero; aceita vírgula ou ponto. Sem a opção, usa o padrão.
function Read-Numero($Secao, [string]$Nome, [double]$Padrao) {
    if (-not $Secao[$Nome]) { return $Padrao }
    $numero = 0.0
    $texto = $Secao[$Nome].Replace(',', '.')
    if (-not [double]::TryParse($texto, 'AllowDecimalPoint', [Globalization.CultureInfo]::InvariantCulture, [ref]$numero)) {
        throw (New-Falha "'$Nome' precisa ser um número a partir de 0." 2)
    }
    return $numero
}

# Lê o config.ini. As linhas recuadas continuam a opção de cima.
function Read-Configuracao([string]$Caminho) {
    Initialize-Configuracao $Caminho
    $texto = [IO.File]::ReadAllText($Caminho, [Text.Encoding]::UTF8)
    if ($texto.Contains([string][char]0xFFFD)) {
        throw (New-Falha 'O config.ini tem acentos em outro formato. No Bloco de Notas, use Salvar como > Codificação: UTF-8.' 2)
    }
    $secoes = @{}
    $secao = ''
    $chave = ''
    foreach ($linha in ($texto -split '\r?\n')) {
        $limpa = $linha.Trim()
        if ($limpa -eq '' -or $limpa[0] -eq ';' -or $limpa[0] -eq '#') { continue }
        if ($limpa -match '^\[(.+)\]$') {
            $secao = $Matches[1].Trim().ToLowerInvariant()
            $chave = ''
            if (-not $secoes.ContainsKey($secao)) { $secoes[$secao] = @{} }
        }
        elseif ($linha -match '^\s' -and $chave) {
            $secoes[$secao][$chave] += "`n$limpa"
        }
        elseif ($secao -and $limpa -match '^([^=]+)=(.*)$') {
            $chave = $Matches[1].Trim().ToLowerInvariant()
            $secoes[$secao][$chave] = $Matches[2].Trim()
        }
        else { throw (New-Falha "Não entendi esta linha do config.ini: $limpa" 2) }
    }

    $backup = $secoes['backup']
    foreach ($nome in 'pastas_dos_saves', 'destino', 'copias_para_guardar') {
        if ($null -eq $backup -or -not $backup[$nome]) {
            throw (New-Falha "Falta preencher '$nome' na seção [backup] do config.ini." 2)
        }
    }
    $guardar = 0
    if (-not [int]::TryParse($backup['copias_para_guardar'], [ref]$guardar) -or $guardar -lt 1) {
        throw (New-Falha "'copias_para_guardar' precisa ser um número a partir de 1." 2)
    }
    $pastas = @($backup['pastas_dos_saves'] -split "`n" | Where-Object { $_ } |
        ForEach-Object { [Environment]::ExpandEnvironmentVariables($_) })
    $destino = [Environment]::ExpandEnvironmentVariables($backup['destino'])
    # Opcional: segundo lugar para as cópias, como a pasta do Google Drive
    $extra = ''
    if ($backup['destino_extra']) { $extra = [Environment]::ExpandEnvironmentVariables($backup['destino_extra']) }
    $guardarExtra = 3
    if ($backup['copias_no_extra'] -and
        (-not [int]::TryParse($backup['copias_no_extra'], [ref]$guardarExtra) -or $guardarExtra -lt 1)) {
        throw (New-Falha "'copias_no_extra' precisa ser um número a partir de 1." 2)
    }
    foreach ($pasta in @($pastas) + $destino + @($extra | Where-Object { $_ })) {
        # "D:pasta" e "\pasta" dependem de onde o programa foi aberto: exige caminho completo
        if ($pasta -notmatch '^([A-Za-z]:[\\/]|\\\\|/)') {
            throw (New-Falha "Use o caminho completo, começando pela letra do disco: $pasta" 2)
        }
    }
    return [pscustomobject]@{
        PastasDosSaves    = $pastas
        Destino           = $destino
        CopiasParaGuardar = $guardar
        DestinoExtra      = $extra    # vazio = não usa
        CopiasNoExtra     = $guardarExtra
        # Regras da cópia automática; 0 desliga cada uma
        MinutosMinimos    = Read-Numero $backup 'minutos_minimos' 10
        MudancaMinimaMB   = Read-Numero $backup 'mudanca_minima_mb' 1
        EsperaLauncher    = Read-Numero $backup 'espera_launcher_minutos' 0   # 0 = espera o tempo que for
        Secoes            = $secoes   # para as opções de outros programas, como [monitor]
    }
}

# Segue atalhos de pasta (junctions) para saber onde os arquivos ficam de verdade
function Resolve-CaminhoReal([string]$Caminho, [int]$Nivel = 0) {
    if ($Nivel -gt 20) { throw (New-Falha "Atalhos de pasta em círculo: $Caminho") }
    $completo = [IO.Path]::GetFullPath($Caminho)
    $atual = [IO.Path]::GetPathRoot($completo)
    foreach ($parte in ($completo.Substring($atual.Length) -split '[\\/]' | Where-Object { $_ })) {
        $pai = $atual
        $atual = [IO.Path]::Combine($atual, $parte)
        if (-not ([IO.Directory]::Exists($atual) -or [IO.File]::Exists($atual))) { continue }
        $alvo = Get-AlvoDoAtalho $atual
        if ($alvo) { $atual = Resolve-CaminhoReal ([IO.Path]::Combine($pai, $alvo)) ($Nivel + 1) }
    }
    return $atual
}

# Devolve para onde um atalho de pasta aponta, ou nada se for um item comum
function Get-AlvoDoAtalho([string]$Caminho) {
    if (([IO.File]::GetAttributes($Caminho) -band [IO.FileAttributes]::ReparsePoint) -eq 0) { return $null }
    $alvos = @((Get-Item -LiteralPath $Caminho -Force).Target | Where-Object { $_ })
    if ($alvos.Count -eq 0) { return $null }   # por exemplo, arquivo do OneDrive
    return [string]$alvos[0]
}

# Troca cada * do caminho pelas pastas que existem
function Expand-Pasta([string]$Caminho) {
    if (-not $Caminho.Contains('*')) {
        if ([IO.Directory]::Exists($Caminho)) { return $Caminho }
        return
    }
    $raiz = [IO.Path]::GetPathRoot($Caminho)
    $achadas = @($raiz)
    foreach ($parte in ($Caminho.Substring($raiz.Length) -split '[\\/]' | Where-Object { $_ })) {
        $achadas = @(foreach ($pasta in $achadas) {
            if ($parte.Contains('*')) {
                if ([IO.Directory]::Exists($pasta)) { [IO.Directory]::GetDirectories($pasta, $parte) }
            }
            else { [IO.Path]::Combine($pasta, $parte) }
        })
    }
    $achadas | Where-Object { [IO.Directory]::Exists($_) }
}

# Lista os mundos: pastas com level.dat (ou level.dat_old) dentro das pastas de saves
function Get-Mundos($Config) {
    $vistos = @{}
    foreach ($configurada in $Config.PastasDosSaves) {
        foreach ($saves in @(Expand-Pasta $configurada)) {
            foreach ($pasta in [IO.Directory]::GetDirectories($saves)) {
                if (-not ([IO.File]::Exists([IO.Path]::Combine($pasta, 'level.dat')) -or
                        [IO.File]::Exists([IO.Path]::Combine($pasta, 'level.dat_old')))) { continue }
                # O mesmo mundo visto por dois caminhos (atalho) entra uma vez só
                $real = Resolve-CaminhoReal $pasta
                if ($vistos.ContainsKey($real)) { continue }
                $vistos[$real] = $true
                [pscustomobject]@{ Nome = [IO.Path]::GetFileName($pasta); Pasta = $real }
            }
        }
    }
}

# O Minecraft Java trava o session.lock enquanto o mundo está aberto.
# Versões antigas (como a 1.7.10) não travam, então $false não é garantia.
function Test-MundoAberto([string]$Pasta) {
    $arquivo = [IO.Path]::Combine($Pasta, 'session.lock')
    if (-not [IO.File]::Exists($arquivo)) { return $false }
    $leitor = $null
    try {
        $leitor = New-Object IO.FileStream $arquivo, 'Open', 'Read', 'ReadWrite, Delete'
        [void]$leitor.ReadByte()
        return $false
    }
    catch [IO.IOException] { return $true }
    finally { if ($leitor) { $leitor.Dispose() } }
}

# Lê um texto pequeno de dentro do zip
function Read-TextoDoZip($Zip, [string]$Nome) {
    $item = $Zip.GetEntry($Nome)
    if ($null -eq $item) { throw (New-Falha "A cópia está incompleta: falta $Nome.") }
    $leitor = New-Object IO.StreamReader $item.Open(), ([Text.Encoding]::UTF8)
    try { return $leitor.ReadToEnd() } finally { $leitor.Dispose() }
}

# Lê o manifesto e a lista de arquivos, sem conferir o conteúdo (rápido)
function Read-Copia([string]$Caminho) {
    $fluxo = New-Object IO.FileStream $Caminho, 'Open', 'Read', 'Read'
    $zip = $null
    try {
        $zip = New-Object IO.Compression.ZipArchive $fluxo, 'Read', $true, ([Text.Encoding]::UTF8)
        $manifesto = Read-TextoDoZip $zip 'manifesto.json' | ConvertFrom-Json
        if ($manifesto.formato -ne 1) { throw (New-Falha 'Formato de cópia desconhecido.') }
        $arquivos = @(foreach ($linha in ((Read-TextoDoZip $zip 'arquivos.tsv') -split "`n")) {
            if (-not $linha) { continue }
            $campos = $linha -split "`t", 4
            [pscustomobject]@{
                Sha256 = $campos[0]; Tamanho = [long]$campos[1]; Ticks = [long]$campos[2]; Relativo = $campos[3]
            }
        })
        return [pscustomobject]@{ Manifesto = $manifesto; Arquivos = $arquivos }
    }
    finally {
        if ($zip) { $zip.Dispose() }
        $fluxo.Dispose()
    }
}

# Confere a cópia inteira: relê cada arquivo e compara tamanho e SHA-256
# (uma "impressão digital" do conteúdo). Dá erro se algo não bater.
function Test-Copia([string]$Caminho) {
    $copia = Read-Copia $Caminho
    $fluxo = New-Object IO.FileStream $Caminho, 'Open', 'Read', 'Read'
    $zip = $null
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        $zip = New-Object IO.Compression.ZipArchive $fluxo, 'Read', $true, ([Text.Encoding]::UTF8)
        $noZip = @($zip.Entries | Where-Object { -not $_.FullName.EndsWith('/') }).Count
        if ($noZip -ne $copia.Arquivos.Count + 2) { throw (New-Falha 'A cópia tem arquivos a mais ou a menos.') }
        foreach ($arquivo in $copia.Arquivos) {
            $item = $zip.GetEntry("$($copia.Manifesto.mundo)/$($arquivo.Relativo)")
            if ($null -eq $item) { throw (New-Falha "Falta na cópia: $($arquivo.Relativo)") }
            $leitor = $item.Open()
            try { $hash = [BitConverter]::ToString($sha.ComputeHash($leitor)).Replace('-', '').ToLowerInvariant() }
            finally { $leitor.Dispose() }
            if ($item.Length -ne $arquivo.Tamanho -or $hash -ne $arquivo.Sha256) {
                throw (New-Falha "Conteúdo diferente do original: $($arquivo.Relativo)")
            }
        }
    }
    finally {
        $sha.Dispose()
        if ($zip) { $zip.Dispose() }
        $fluxo.Dispose()
    }
    return $copia
}
