# backup.ps1 - Copia os mundos de Minecraft Java para arquivos .zip conferidos.
# O mundo original só é lido, nunca alterado.
#
# Uso:  powershell -ExecutionPolicy Bypass -File backup.ps1 [-Mundo "Nome"] [-Motivo manual]
# Saída: 0 = tudo certo (ou nada mudou)     1 = algum mundo falhou
#        2 = configuração ou destino errado 3 = mundo em uso, tente mais tarde
param(
    [string]$Config = '',                       # padrão: config.ini ao lado deste arquivo
    [string]$Mundo = '',                        # vazio = todos os mundos
    [ValidateSet('fechamento', 'inicializacao', 'manual')]
    [string]$Motivo = 'manual'                  # inicializacao = cópia ao ligar o PC
)

. (Join-Path $PSScriptRoot 'comum.ps1')

# Lista os arquivos do mundo com tamanho e data. Serve para saber o que copiar
# e para perceber se algo mudou durante a cópia.
function Get-Inventario([string]$Pasta) {
    $arquivos = New-Object 'Collections.Generic.SortedDictionary[string,object]' ([StringComparer]::Ordinal)
    $vazias = New-Object Collections.Generic.List[string]
    $total = [long]0
    $fila = New-Object Collections.Generic.Queue[object]
    $fila.Enqueue(@($Pasta, ''))
    while ($fila.Count -gt 0) {
        $caminho, $relativo = $fila.Dequeue()
        $itens = (New-Object IO.DirectoryInfo $caminho).GetFileSystemInfos()
        if ($itens.Count -eq 0 -and $relativo) { $vazias.Add($relativo) }
        foreach ($item in $itens) {
            $nome = $relativo + $item.Name
            if ($nome -eq 'session.lock') { continue }   # o jogo recria este arquivo
            if (Get-AlvoDoAtalho $item.FullName) {
                throw (New-Falha "Há um atalho dentro do mundo e não sei se devo segui-lo: $nome")
            }
            if ($item -is [IO.DirectoryInfo]) { $fila.Enqueue(@($item.FullName, "$nome/")); continue }
            $item.Refresh()   # garante tamanho e data atuais
            $arquivos[$nome] = [pscustomobject]@{
                Caminho = $item.FullName; Tamanho = $item.Length; Ticks = $item.LastWriteTimeUtc.Ticks
            }
            $total += $item.Length
        }
    }
    $resumo = @(foreach ($par in $arquivos.GetEnumerator()) {
        '{0}|{1}|{2}' -f $par.Value.Tamanho, $par.Value.Ticks, $par.Key
    }) -join "`n"
    return [pscustomobject]@{ Arquivos = $arquivos; Vazias = $vazias; Total = $total; Resumo = $resumo }
}

# Confere se o level.dat (arquivo principal do mundo) está legível.
# Após queda de luz ele pode ficar vazio ou cheio de zeros.
function Test-LevelDat([string]$Pasta) {
    $caminho = [IO.Path]::Combine($Pasta, 'level.dat')
    if (-not [IO.File]::Exists($caminho)) { return $false }
    $entrada = $null; $gzip = $null
    $saida = New-Object IO.MemoryStream
    try {
        $entrada = New-Object IO.FileStream $caminho, 'Open', 'Read', 'ReadWrite, Delete'
        if ($entrada.Length -lt 18) { return $false }
        # Os 4 últimos bytes guardam o tamanho original: revelam arquivo cortado
        [void]$entrada.Seek(-4, 'End')
        $fim = New-Object byte[] 4
        foreach ($i in 0..3) { $fim[$i] = $entrada.ReadByte() }
        [void]$entrada.Seek(0, 'Begin')
        $gzip = New-Object IO.Compression.GZipStream $entrada, ([IO.Compression.CompressionMode]::Decompress), $true
        $gzip.CopyTo($saida)
        return ($saida.Length -gt 0 -and $saida.GetBuffer()[0] -eq 10 -and
            $saida.Length -eq [BitConverter]::ToUInt32($fim, 0))
    }
    catch [IO.InvalidDataException] { return $false }
    finally {
        if ($gzip) { $gzip.Dispose() }
        if ($entrada) { $entrada.Dispose() }
        $saida.Dispose()
    }
}

# Escolhe a pasta das cópias do mundo. O origem.json diz de onde o mundo veio, para
# que dois mundos de mesmo nome (de modpacks diferentes) não se misturem.
function Get-PastaDeCopias([string]$Destino, $Mundo) {
    for ($n = 1; ; $n++) {
        $nome = $Mundo.Nome
        if ($n -gt 1) { $nome = "$nome ($n)" }
        $pasta = [IO.Path]::Combine($Destino, $nome)
        $marca = [IO.Path]::Combine($pasta, 'origem.json')
        if ([IO.File]::Exists($marca)) {
            try { $origem = ([IO.File]::ReadAllText($marca) | ConvertFrom-Json).origem } catch { $origem = $null }
            if ($origem -eq $Mundo.Pasta) { return $pasta }
            continue
        }
        # Pasta que já tinha outras coisas não é nossa: não mexe nela
        if ([IO.Directory]::Exists($pasta) -and [IO.Directory]::GetFileSystemEntries($pasta).Count -gt 0) { continue }
        [void][IO.Directory]::CreateDirectory($pasta)
        [IO.File]::WriteAllText($marca, (@{ origem = $Mundo.Pasta } | ConvertTo-Json))
        return $pasta
    }
}

# Cópias prontas, da mais nova para a mais velha
function Get-Copias([string]$Pasta) {
    [IO.Directory]::GetFiles($Pasta) | Where-Object { [IO.Path]::GetFileName($_) -match $NomeDeCopia } |
        Sort-Object -Descending
}

# Avisa sobre falta de espaço antes de começar
function Assert-Espaco([string]$Pasta, $Inventario) {
    if ($Pasta.StartsWith('\\')) { return }   # pasta de rede: o Windows não informa por aqui
    $disco = New-Object IO.DriveInfo ([IO.Path]::GetPathRoot($Pasta))
    $folga = 50MB
    if ($disco.AvailableFreeSpace -lt $Inventario.Total + $folga) {
        throw (New-Falha ('Falta espaço no destino: preciso de {0:N0} MB e há {1:N0} MB livres.' -f
                (($Inventario.Total + $folga) / 1MB), ($disco.AvailableFreeSpace / 1MB)))
    }
}

# Põe um arquivo no zip e devolve o SHA-256 do que foi lido do original
function Add-ArquivoAoZip($Zip, [string]$Nome, $Arquivo) {
    $item = $Zip.CreateEntry($Nome, [IO.Compression.CompressionLevel]::Fastest)
    $data = New-Object DateTime $Arquivo.Ticks, 'Utc'
    if ($data.Year -gt 1980 -and $data.Year -lt 2107) {   # limites do formato zip
        $item.LastWriteTime = New-Object DateTimeOffset $data.ToLocalTime()
    }
    $sha = [Security.Cryptography.SHA256]::Create()
    $entrada = $null; $saida = $null
    try {
        # Abre só para leitura e sem impedir o jogo de usar o arquivo
        $entrada = New-Object IO.FileStream $Arquivo.Caminho, 'Open', 'Read', 'ReadWrite, Delete'
        $saida = $item.Open()
        $bloco = New-Object byte[] 1MB
        while (($lidos = $entrada.Read($bloco, 0, $bloco.Length)) -gt 0) {
            $saida.Write($bloco, 0, $lidos)
            [void]$sha.TransformBlock($bloco, 0, $lidos, $null, 0)
        }
        [void]$sha.TransformFinalBlock($bloco, 0, 0)
        return [BitConverter]::ToString($sha.Hash).Replace('-', '').ToLowerInvariant()
    }
    finally {
        if ($saida) { $saida.Dispose() }
        if ($entrada) { $entrada.Dispose() }
        $sha.Dispose()
    }
}

function Add-TextoAoZip($Zip, [string]$Nome, [string]$Texto) {
    $bytes = (New-Object Text.UTF8Encoding $false).GetBytes($Texto)
    $saida = $Zip.CreateEntry($Nome).Open()
    try { $saida.Write($bytes, 0, $bytes.Length) } finally { $saida.Dispose() }
}

# Grava o zip inteiro no arquivo provisório
function Write-Zip([string]$Caminho, $Mundo, $Inventario, [string]$Motivo, [bool]$Suspeita) {
    $fluxo = New-Object IO.FileStream $Caminho, 'CreateNew', 'ReadWrite', 'None'
    try {
        $zip = New-Object IO.Compression.ZipArchive $fluxo, 'Create', $true, ([Text.Encoding]::UTF8)
        try {
            foreach ($vazia in $Inventario.Vazias) { [void]$zip.CreateEntry("$($Mundo.Nome)/$vazia") }
            $lista = New-Object Text.StringBuilder
            foreach ($par in $Inventario.Arquivos.GetEnumerator()) {
                $hash = Add-ArquivoAoZip $zip "$($Mundo.Nome)/$($par.Key)" $par.Value
                [void]$lista.Append("$hash`t$($par.Value.Tamanho)`t$($par.Value.Ticks)`t$($par.Key)`n")
            }
            Add-TextoAoZip $zip 'arquivos.tsv' $lista.ToString()
            Add-TextoAoZip $zip 'manifesto.json' ([ordered]@{
                    formato = 1; mundo = $Mundo.Nome; origem = $Mundo.Pasta
                    criado_em = (Get-Date).ToString('o'); motivo = $Motivo; suspeita = $Suspeita
                } | ConvertTo-Json)
        }
        finally { $zip.Dispose() }
        $fluxo.Flush($true)   # força a gravação no disco, não só na memória
    }
    finally { $fluxo.Dispose() }
}

# Apaga as cópias mais velhas que as N boas mais recentes.
# Cópias suspeitas não contam entre as N, para não empurrar as boas para fora.
function Remove-CopiasAntigas([string]$Pasta, [string]$Nova, [int]$Guardar) {
    $copias = @(Get-Copias $Pasta)
    if ($copias[0] -ne $Nova) {
        Write-Host '  Aviso: há cópia com data futura (o relógio mudou?). Não apaguei nenhuma antiga.'
        return
    }
    $boas = 0
    foreach ($copia in $copias) {
        if ($boas -ge $Guardar) {
            [IO.File]::Delete($copia)
            Write-Host "  Cópia antiga removida: $([IO.Path]::GetFileName($copia))"
            continue
        }
        try { if (-not (Read-Copia $copia).Manifesto.suspeita) { $boas++ } }
        catch { Write-Host "  Aviso: não consegui ler $([IO.Path]::GetFileName($copia)); ela não conta como boa." }
    }
}

# Faz a cópia de um mundo, do início ao fim
function Backup-Mundo($Mundo, [string]$Destino, [int]$Guardar, [string]$Motivo) {
    $emUso = 'o mundo está aberto ou sendo gravado. Feche o jogo e tente de novo.'
    if (Test-MundoAberto $Mundo.Pasta) { throw (New-Falha $emUso 3) }
    $antes = Get-Inventario $Mundo.Pasta
    $pasta = Get-PastaDeCopias $Destino $Mundo

    # Restos de uma cópia interrompida (queda de luz, por exemplo)
    foreach ($resto in [IO.Directory]::GetFiles($pasta, '*.zip.parcial')) { [IO.File]::Delete($resto) }

    # Nada mudou desde a última? Então não gasta espaço nem empurra cópias antigas
    $ultima = @(Get-Copias $pasta) | Select-Object -First 1
    if ($ultima) {
        try {
            $resumo = @(foreach ($a in (Read-Copia $ultima).Arquivos) {
                '{0}|{1}|{2}' -f $a.Tamanho, $a.Ticks, $a.Relativo }) -join "`n"
            if ($resumo -ceq $antes.Resumo) { Write-Host '  Nada mudou desde a última cópia.'; return }
        }
        catch { Write-Host '  Aviso: a última cópia não pôde ser lida. Vou fazer outra.' }
    }

    Assert-Espaco $pasta $antes
    $levelBom = Test-LevelDat $Mundo.Pasta
    $suspeita = (-not $levelBom) -or $Motivo -eq 'inicializacao'
    if (-not $levelBom) { Write-Host '  ATENÇÃO: o level.dat parece danificado. Vou copiar, mas sem apagar cópias antigas.' }

    $final = [IO.Path]::Combine($pasta, (Get-Date).ToString('yyyy-MM-dd_HH-mm-ss', [Globalization.CultureInfo]::InvariantCulture) + '.zip')
    while ([IO.File]::Exists($final)) {
        Start-Sleep -Milliseconds 1100
        $final = [IO.Path]::Combine($pasta, (Get-Date).ToString('yyyy-MM-dd_HH-mm-ss', [Globalization.CultureInfo]::InvariantCulture) + '.zip')
    }

    # Tudo é feito com nome provisório. Só depois de conferida a cópia vira .zip
    $parcial = "$final.parcial"
    try {
        Write-Zip $parcial $Mundo $antes $Motivo $suspeita
        if ((Test-MundoAberto $Mundo.Pasta) -or (Get-Inventario $Mundo.Pasta).Resumo -cne $antes.Resumo) {
            throw (New-Falha $emUso 3)
        }
        [void](Test-Copia $parcial)
        [IO.File]::Move($parcial, $final)
    }
    catch {
        try { [IO.File]::Delete($parcial) } catch { Write-Host "  Aviso: sobrou o arquivo provisório $parcial" }
        throw
    }
    Write-Host ('  Cópia conferida: {0} ({1:N1} MB)' -f $final, ((New-Object IO.FileInfo $final).Length / 1MB))
    if (-not $suspeita) { Remove-CopiasAntigas $pasta $final $Guardar }
}

# Leva a cópia mais nova para o segundo destino, também com nome provisório e conferência.
# Se falhou antes (sem internet ou disco desconectado), a próxima execução tenta de novo.
function Sync-Extra($Mundo, [string]$Destino, [string]$Extra, [int]$Guardar) {
    $ultima = @(Get-Copias (Get-PastaDeCopias $Destino $Mundo)) | Select-Object -First 1
    $raiz = [IO.Path]::GetPathRoot([IO.Path]::GetFullPath($Extra))
    if (-not [IO.Directory]::Exists($raiz)) { throw (New-Falha "o disco $raiz não está disponível. O Google Drive está aberto?") }
    [void][IO.Directory]::CreateDirectory($Extra)
    $pasta = Get-PastaDeCopias $Extra $Mundo
    foreach ($resto in [IO.Directory]::GetFiles($pasta, '*.zip.parcial')) { [IO.File]::Delete($resto) }
    $final = [IO.Path]::Combine($pasta, [IO.Path]::GetFileName($ultima))
    if ([IO.File]::Exists($final)) { return }

    Assert-Espaco $pasta ([pscustomobject]@{ Total = (New-Object IO.FileInfo $ultima).Length })
    $parcial = "$final.parcial"
    try {
        [IO.File]::Copy($ultima, $parcial)
        $copia = Test-Copia $parcial
        [IO.File]::Move($parcial, $final)
    }
    catch {
        try { [IO.File]::Delete($parcial) } catch { Write-Host "  Aviso: sobrou o arquivo provisório $parcial" }
        throw
    }
    Write-Host "  Cópia extra conferida: $final"
    if (-not $copia.Manifesto.suspeita) { Remove-CopiasAntigas $pasta $final $Guardar }
}

# Número do disco físico, ou nada se o Windows não informar
function Get-DiscoFisico([string]$Caminho) {
    try { return (Get-Partition -DriveLetter $Caminho[0] -ErrorAction Stop).DiskNumber } catch { return $null }
}

function Invoke-Backup([string]$Config, [string]$Mundo, [string]$Motivo) {
    $opcoes = Read-Configuracao $Config
    $raiz = [IO.Path]::GetPathRoot([IO.Path]::GetFullPath($opcoes.Destino))
    if (-not [IO.Directory]::Exists($raiz)) {
        throw (New-Falha "O disco do destino não está disponível: $raiz. Se for pendrive ou HD externo, conecte-o." 2)
    }
    $destino = Resolve-CaminhoReal $opcoes.Destino
    $extra = ''
    if ($opcoes.DestinoExtra) { $extra = Resolve-CaminhoReal $opcoes.DestinoExtra }
    if ($extra -eq $destino) { throw (New-Falha 'O destino_extra é igual ao destino. Use outro lugar.' 2) }
    $codigo = 0

    # Os destinos não podem ficar dentro da pasta dos mundos
    $sep = [string][IO.Path]::DirectorySeparatorChar
    foreach ($configurada in $opcoes.PastasDosSaves) {
        $achadas = @(Expand-Pasta $configurada)
        if ($achadas.Count -eq 0) {
            Write-Host "Aviso: não achei a pasta de saves: $configurada"
            if (-not $configurada.Contains('*')) { $codigo = 1 }
        }
        foreach ($saves in $achadas) {
            $real = (Resolve-CaminhoReal $saves).TrimEnd($sep) + $sep
            foreach ($d in @($destino, $extra | Where-Object { $_ })) {
                if (($d.TrimEnd($sep) + $sep).StartsWith($real, [StringComparison]::OrdinalIgnoreCase)) {
                    throw (New-Falha "O destino não pode ficar dentro da pasta dos saves: $d" 2)
                }
            }
        }
    }

    $mundos = @(Get-Mundos $opcoes)
    if ($Mundo) { $mundos = @($mundos | Where-Object { $_.Nome -eq $Mundo }) }
    if ($mundos.Count -eq 0) { throw (New-Falha 'Nenhum mundo encontrado. Confira pastas_dos_saves e o nome do mundo.' 2) }

    [void][IO.Directory]::CreateDirectory($destino)
    # Trava: impede duas cópias ao mesmo tempo. O Windows a solta mesmo se o programa cair
    try { $trava = New-Object IO.FileStream ([IO.Path]::Combine($destino, '.backup.lock')), 'OpenOrCreate', 'ReadWrite', 'None' }
    catch [IO.IOException] { throw (New-Falha 'Outra cópia já está em andamento.' 3) }
    try {
        $discoDestino = Get-DiscoFisico $destino
        foreach ($m in $mundos) {
            Write-Host "$($m.Nome)  [$($m.Pasta)]"
            $mesmaLetra = [IO.Path]::GetPathRoot($m.Pasta) -eq [IO.Path]::GetPathRoot($destino)
            if ($mesmaLetra -or ($null -ne $discoDestino -and (Get-DiscoFisico $m.Pasta) -eq $discoDestino)) {
                Write-Host '  Aviso: a cópia fica no mesmo disco do mundo. Se o disco falhar, perdem-se os dois.'
            }
            try { Backup-Mundo $m $destino $opcoes.CopiasParaGuardar $Motivo }
            catch {
                # Um mundo com problema não impede a cópia dos outros
                Write-Host "  FALHOU: $($_.Exception.Message)"
                if ($_.Exception.Data['Codigo'] -eq 3 -and $codigo -ne 1) { $codigo = 3 } else { $codigo = 1 }
                continue
            }
            if ($extra) {
                try { Sync-Extra $m $destino $extra $opcoes.CopiasNoExtra }
                catch { Write-Host "  FALHOU a cópia extra (a principal está boa): $($_.Exception.Message)"; $codigo = 1 }
            }
        }
    }
    finally { $trava.Dispose() }
    return $codigo
}

# Os testes carregam este arquivo com "." só para usar as funções, sem copiar nada
if ($MyInvocation.InvocationName -ne '.') {
    if (-not $Config) { $Config = Join-Path $PSScriptRoot 'config.ini' }
    try { $saida = Invoke-Backup $Config $Mundo $Motivo }
    catch {
        Write-Host "FALHOU: $($_.Exception.Message)"
        $saida = 1
        if ($_.Exception.Data['Codigo']) { $saida = $_.Exception.Data['Codigo'] }
    }
    exit $saida
}
