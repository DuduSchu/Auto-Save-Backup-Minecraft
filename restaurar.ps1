<#
Restaura um mundo de Minecraft Java a partir de uma cópia feita pelo backup.ps1.

Uso:
  powershell -ExecutionPolicy Bypass -File restaurar.ps1           lista, pergunta e restaura
  powershell -ExecutionPolicy Bypass -File restaurar.ps1 -Listar   só mostra as cópias

O save atual nunca é apagado: ele é movido para a pasta "restauracao_de_saves",
que fica ao lado da pasta de saves.
#>
param(
    [string]$Config = (Join-Path $PSScriptRoot 'config.ini'),
    [switch]$Listar
)

Set-StrictMode -Version 2
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem

$PastaDeTrabalho = 'restauracao_de_saves'
$Diario = 'em_andamento.json'    # anota a troca, para desfazê-la após uma queda de luz
$FormatoData = 'yyyy-MM-dd_HH-mm-ss'

# Mostra só a causa do erro, sem o texto técnico que o PowerShell acrescenta.
function Obter-Causa($Erro) { $Erro.Exception.GetBaseException().Message }

# --------------------------------------------------------------- configuração

# Troca cada "*" do caminho pelas pastas que existem (ex.: instâncias do CurseForge).
function Expandir-Pastas([string]$Caminho) {
    $raiz = [IO.Path]::GetPathRoot($Caminho)
    if (-not $raiz) { throw "Use o caminho completo no config.ini: $Caminho" }
    $achadas = @($raiz)
    foreach ($parte in $Caminho.Substring($raiz.Length).Split('\/'.ToCharArray(), [StringSplitOptions]::RemoveEmptyEntries)) {
        $achadas = @(foreach ($base in $achadas) {
            if ($parte.Contains('*')) { [IO.Directory]::GetDirectories($base, $parte) }
            else {
                $pasta = [IO.Path]::Combine($base, $parte)
                if ([IO.Directory]::Exists($pasta)) { $pasta }
            }
        })
    }
    $achadas
}

# Lê a seção [backup] do config.ini. Linhas recuadas continuam o valor anterior.
function Ler-Config([string]$Caminho) {
    if (-not [IO.File]::Exists($Caminho)) { throw "Não encontrei a configuração: $Caminho" }
    $valores = @{}
    $secao = ''
    $chave = ''
    foreach ($linha in [IO.File]::ReadAllLines($Caminho)) {
        $texto = $linha.Trim()
        if (-not $texto -or $texto -match '^[;#]') { continue }
        if ($texto -match '^\[(.+)\]$') { $secao = $Matches[1]; $chave = ''; continue }
        if ($secao -ne 'backup') { continue }
        if ($linha -match '^\s' -and $chave) { $valores[$chave] += $texto; continue }
        $nome, $valor = $texto -split '=', 2
        if ($null -eq $valor) { throw "Linha inválida no config.ini: $texto" }
        $chave = $nome.Trim()
        $valores[$chave] = @($valor.Trim() | Where-Object { $_ })
    }
    foreach ($obrigatoria in 'destino', 'pastas_dos_saves') {
        if (-not $valores[$obrigatoria]) { throw "Falta '$obrigatoria' no config.ini." }
    }
    $destino = [Environment]::ExpandEnvironmentVariables($valores['destino'][0])
    if (-not [IO.Path]::IsPathRooted($destino) -or -not [IO.Directory]::Exists($destino)) {
        throw "A pasta das cópias não existe ou está desconectada: $destino"
    }
    [pscustomobject]@{
        Destino = $destino
        Saves   = @($valores['pastas_dos_saves'] | ForEach-Object {
            Expandir-Pastas ([Environment]::ExpandEnvironmentVariables($_))
        })
    }
}

# --------------------------------------------------------- listar e conferir

# Recusa nomes que gravariam fora da pasta do mundo ou que o Windows não aceita.
function Validar-Caminho([string]$Caminho) {
    foreach ($parte in $Caminho.Split('/')) {
        if ($parte -in '', '.', '..' -or $parte -match '[\\:*?"<>|\x00-\x1f]|[. ]$' -or
            $parte -match '^(con|prn|aux|nul|com[1-9]|lpt[1-9])(\..*)?$') {
            throw "nome de arquivo não permitido: '$Caminho'"
        }
    }
}

function Ler-Texto($Pacote, [string]$Nome) {
    $item = $Pacote.GetEntry($Nome)
    if (-not $item) { throw "falta $Nome" }
    $leitor = New-Object IO.StreamReader($item.Open(), [Text.Encoding]::UTF8)
    try { $leitor.ReadToEnd() } finally { $leitor.Dispose() }
}

function Ler-Manifesto($Pacote) {
    $manifesto = Ler-Texto $Pacote 'manifesto.json' | ConvertFrom-Json
    if ($manifesto.formato -ne 1) { throw "formato $($manifesto.formato) não é conhecido" }
    Validar-Caminho $manifesto.mundo
    if ($manifesto.mundo.Contains('/') -or -not [IO.Path]::IsPathRooted($manifesto.origem)) {
        throw 'mundo ou origem inválidos'
    }
    $manifesto
}

# Lista as cópias, da mais nova para a mais antiga.
function Listar-Copias([string]$Destino) {
    $copias = foreach ($arquivo in [IO.Directory]::GetFiles($Destino, '*.zip', 'AllDirectories')) {
        $data = [DateTime]::MinValue
        # Outros nomes, como .zip.parcial, não são cópias prontas.
        if ([IO.Path]::GetExtension($arquivo) -ne '.zip' -or
            -not [DateTime]::TryParseExact([IO.Path]::GetFileNameWithoutExtension($arquivo), $FormatoData,
                [Globalization.CultureInfo]::InvariantCulture, 'None', [ref]$data)) { continue }
        $copia = [pscustomobject]@{
            Arquivo = $arquivo; Data = $data; Origem = ''; Suspeita = $false; Problema = ''
            Mundo = [IO.Path]::GetFileName([IO.Path]::GetDirectoryName($arquivo))
        }
        try {
            $pacote = [IO.Compression.ZipFile]::OpenRead($arquivo)
            try { $manifesto = Ler-Manifesto $pacote } finally { $pacote.Dispose() }
            $copia.Mundo = $manifesto.mundo
            $copia.Origem = $manifesto.origem
            $copia.Suspeita = [bool]$manifesto.suspeita
        } catch { $copia.Problema = Obter-Causa $_ }    # uma cópia ruim não esconde as boas
        $copia
    }
    @($copias | Sort-Object Data -Descending)
}

# Lê os dados até o fim, confere tamanho e SHA-256 ("impressão digital") e, se houver saída, grava.
function Conferir-Dados($Dados, $Esperado, $Saida) {
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        $bloco = New-Object byte[] 1MB
        [long]$tamanho = 0
        while (($lidos = $Dados.Read($bloco, 0, $bloco.Length)) -gt 0) {
            [void]$sha.TransformBlock($bloco, 0, $lidos, $null, 0)
            if ($Saida) { $Saida.Write($bloco, 0, $lidos) }
            $tamanho += $lidos
        }
        [void]$sha.TransformFinalBlock($bloco, 0, 0)
        $soma = [BitConverter]::ToString($sha.Hash).Replace('-', '')
    } finally { $sha.Dispose() }
    if ($tamanho -ne $Esperado.Tamanho -or $soma -ne $Esperado.Sha256) {
        throw "conteúdo alterado: $($Esperado.Caminho)"
    }
}

# Lê a cópia inteira e compara com a lista gravada nela. Não grava nada no disco.
function Conferir-Copia([string]$Arquivo) {
    try {
        $pacote = [IO.Compression.ZipFile]::OpenRead($Arquivo)
        try {
            $manifesto = Ler-Manifesto $pacote
            # O Windows não diferencia maiúsculas: "A.dat" e "a.dat" seriam o mesmo arquivo.
            $semCaixa = [StringComparer]::OrdinalIgnoreCase
            $esperados = New-Object 'Collections.Generic.Dictionary[string,object]' $semCaixa
            foreach ($linha in (Ler-Texto $pacote 'arquivos.tsv') -split '\r?\n') {
                if (-not $linha) { continue }
                $sha, $tamanho, $ticks, $caminho = $linha -split "`t", 4
                Validar-Caminho $caminho
                $esperados.Add($caminho, [pscustomobject]@{
                    Caminho = $caminho; Sha256 = $sha; Tamanho = [long]$tamanho
                    Data = New-Object DateTime([long]$ticks, [DateTimeKind]::Utc)
                })
            }
            $prefixo = $manifesto.mundo + '/'
            $vistos = New-Object 'Collections.Generic.HashSet[string]' $semCaixa
            $pastas = New-Object 'Collections.Generic.List[string]'
            $conferidos = 0
            foreach ($item in $pacote.Entries) {
                $nome = $item.FullName
                if ($nome -in 'manifesto.json', 'arquivos.tsv') { continue }
                if (-not $nome.StartsWith($prefixo, [StringComparison]::Ordinal)) { throw "item inesperado: '$nome'" }
                $relativo = $nome.Substring($prefixo.Length)
                if (-not $relativo) { continue }    # a própria pasta do mundo
                $ehPasta = $relativo.EndsWith('/')
                $relativo = $relativo -replace '/$', ''
                Validar-Caminho $relativo
                if (-not $vistos.Add($relativo)) { throw "item repetido: $relativo" }
                if ($ehPasta) { $pastas.Add($relativo); continue }
                if (-not $esperados.ContainsKey($relativo)) { throw "arquivo fora da lista: $relativo" }
                $dados = $item.Open()
                try { Conferir-Dados $dados $esperados[$relativo] $null } finally { $dados.Dispose() }
                $conferidos++
            }
            if ($conferidos -ne $esperados.Count) { throw "faltam $($esperados.Count - $conferidos) arquivo(s)" }
            if (-not $esperados.ContainsKey('level.dat')) { throw 'não há level.dat, o arquivo principal do mundo' }
        } finally { $pacote.Dispose() }
    } catch {    # um zip estragado pode falhar de muitas formas
        throw "Cópia com problema, nada foi alterado: $(Obter-Causa $_)"
    }
    [pscustomobject]@{ Manifesto = $manifesto; Arquivos = $esperados; Pastas = $pastas }
}

# --------------------------------------------------------------- jogo aberto

# Devolve a linha de comando de cada processo Java em execução.
function Obter-ProcessosJava {
    Get-CimInstance Win32_Process -Filter "Name='java.exe' OR Name='javaw.exe'" |
        ForEach-Object { "java $($_.CommandLine)".Trim() }
}

# O Minecraft trava o session.lock enquanto o mundo está aberto.
function Testar-MundoEmUso([string]$Mundo) {
    $trava = [IO.Path]::Combine($Mundo, 'session.lock')
    if (-not [IO.File]::Exists($trava)) { return $false }
    try {
        $arquivo = [IO.File]::Open($trava, 'Open', 'ReadWrite', 'ReadWrite')
        try { $arquivo.Lock(0, 1); $arquivo.Unlock(0, 1) } finally { $arquivo.Dispose() }
        $false
    } catch { $true }    # na dúvida, considera aberto
}

# Interrompe se o Minecraft estiver aberto ou se não der para saber.
function Exigir-JogoFechado([string]$Mundo) {
    try { $processos = @(Obter-ProcessosJava) }
    catch { throw "Não consegui verificar se o jogo está fechado: $(Obter-Causa $_)" }
    # "java" sozinho: o Windows não deixou ver o comando, então pode ser o jogo.
    $aberto = @($processos | Where-Object { $_ -match 'minecraft' -or $_ -eq 'java' }).Count -gt 0
    if ($aberto -or ($Mundo -and (Testar-MundoEmUso $Mundo))) {
        throw 'O Minecraft parece estar aberto. Feche o jogo e tente de novo.'
    }
}

# --------------------------------------------------------------- restauração

# Se a pasta for um atalho (junction), devolve a pasta verdadeira.
function Resolver-Atalho([string]$Pasta) {
    $item = Get-Item -LiteralPath $Pasta -Force
    if ($item.LinkType -in 'Junction', 'SymbolicLink') { return [string]@($item.Target)[0] }
    $item.FullName
}

# Fica fora de "saves" para o jogo não mostrar o save guardado como outro mundo.
function Obter-Trabalho([string]$Saves) {
    [IO.Path]::Combine([IO.Path]::GetDirectoryName($Saves.TrimEnd('\/'.ToCharArray())), $PastaDeTrabalho)
}

# Move uma pasta no mesmo disco, sem nunca sobrescrever outra.
function Mover-Pasta([string]$De, [string]$Para) {
    for ($tentativa = 1; ; $tentativa++) {
        try { [IO.Directory]::Move($De, $Para); return }
        catch { if ($tentativa -eq 5) { throw } }
        Start-Sleep -Milliseconds 300    # o antivírus pode segurar a pasta por instantes
    }
}

# Garante que os dados saíram da memória e chegaram ao disco.
function Gravar-NoDisco($Saida) { $Saida.Flush($true) }

# Extrai a cópia em uma pasta provisória e confere o que foi gravado.
function Extrair-Copia([string]$Arquivo, $Copia, [string]$Pasta) {
    [void][IO.Directory]::CreateDirectory($Pasta)
    foreach ($relativo in $Copia.Pastas) { [void][IO.Directory]::CreateDirectory([IO.Path]::Combine($Pasta, $relativo)) }
    $pacote = [IO.Compression.ZipFile]::OpenRead($Arquivo)
    try {
        foreach ($esperado in $Copia.Arquivos.Values) {
            $alvo = [IO.Path]::Combine($Pasta, $esperado.Caminho)
            [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($alvo))
            $dados = $pacote.GetEntry("$($Copia.Manifesto.mundo)/$($esperado.Caminho)").Open()
            try {
                $saida = [IO.File]::Open($alvo, 'CreateNew')
                try { Conferir-Dados $dados $esperado $saida; Gravar-NoDisco $saida } finally { $saida.Dispose() }
            } finally { $dados.Dispose() }
            [IO.File]::SetLastWriteTimeUtc($alvo, $esperado.Data)
        }
    } finally { $pacote.Dispose() }
    # Segunda leitura, agora do disco: pega erro de gravação.
    foreach ($esperado in $Copia.Arquivos.Values) {
        $dados = [IO.File]::OpenRead([IO.Path]::Combine($Pasta, $esperado.Caminho))
        try { Conferir-Dados $dados $esperado $null } finally { $dados.Dispose() }
    }
}

# Se uma troca parou no meio, devolve o save anterior ao lugar. Responde se precisou devolver.
function Desfazer-Pendencia([string]$Trabalho) {
    $anotacao = [IO.Path]::Combine($Trabalho, $Diario)
    if (-not [IO.File]::Exists($anotacao)) { return $false }
    try {
        $dados = [IO.File]::ReadAllText($anotacao) | ConvertFrom-Json
        $guardado = [IO.Path]::Combine($Trabalho, [IO.Path]::GetFileName($dados.guardado))
        $preparo = [IO.Path]::Combine($Trabalho, [IO.Path]::GetFileName($dados.preparo))
        if (-not [IO.Path]::IsPathRooted($dados.mundo) -or
            [IO.Path]::GetFileName($preparo) -notlike 'preparando_*') { throw 'conteúdo inválido' }
    } catch {
        throw "Uma restauração anterior parou no meio e a anotação está ilegível: $anotacao. Nada foi alterado. Confira os saves guardados em $Trabalho."
    }
    $devolver = -not [IO.Directory]::Exists($dados.mundo) -and [IO.Directory]::Exists($guardado)
    if ($devolver) { Mover-Pasta $guardado $dados.mundo }
    # Só a pasta provisória é apagada; ela saiu da cópia, que continua intacta.
    if ([IO.Directory]::Exists($preparo)) { [IO.Directory]::Delete($preparo, $true) }
    [IO.File]::Delete($anotacao)
    $devolver
}

# Só aceita restaurar dentro das pastas de saves que estão na configuração.
function Localizar-Mundo($Manifesto, [string[]]$PastasDosSaves) {
    $pai = [IO.Path]::GetDirectoryName($Manifesto.origem)
    $saves = $PastasDosSaves | Where-Object {
        [IO.Path]::GetFullPath($_).TrimEnd('\/'.ToCharArray()) -eq [IO.Path]::GetFullPath($pai).TrimEnd('\/'.ToCharArray())
    } | Select-Object -First 1
    if (-not $saves) { throw "A pasta de saves desta cópia não existe ou não está no config.ini: $pai" }
    $nome = [IO.Path]::GetFileName($Manifesto.origem)
    Validar-Caminho $nome
    $mundo = [IO.Path]::Combine((Resolver-Atalho $saves), $nome)
    if ([IO.Directory]::Exists($mundo) -and (Get-Item -LiteralPath $mundo -Force).LinkType) {
        throw "A pasta do mundo é um atalho para outro lugar e não será trocada: $mundo"
    }
    $mundo
}

# Restaura a cópia. $Confirmar recebe o manifesto e a pasta e responde verdadeiro ou falso.
function Restaurar-Copia([string]$Arquivo, [string[]]$PastasDosSaves, [scriptblock]$Confirmar) {
    $copia = Conferir-Copia $Arquivo
    $mundo = Localizar-Mundo $copia.Manifesto $PastasDosSaves
    Exigir-JogoFechado $mundo
    if (-not (& $Confirmar $copia.Manifesto $mundo)) { throw 'Restauração cancelada. Nada foi alterado.' }

    $trabalho = Obter-Trabalho ([IO.Path]::GetDirectoryName($mundo))
    [void][IO.Directory]::CreateDirectory($trabalho)
    [void](Desfazer-Pendencia $trabalho)
    $marca = Get-Date -Format "$FormatoData-fff"
    $preparo = [IO.Path]::Combine($trabalho, "preparando_$marca")
    $guardado = [IO.Path]::Combine($trabalho, "$([IO.Path]::GetFileName($mundo))_antes_$marca")
    $anotacao = [IO.Path]::Combine($trabalho, $Diario)
    $terminou = $false
    $causa = 'interrompida'
    try {
        # 1. Prepara tudo à parte; o save atual ainda não foi tocado.
        Extrair-Copia $Arquivo $copia $preparo
        # 2. Confere de novo, porque o jogo pode ter sido aberto nesse meio-tempo.
        Exigir-JogoFechado $mundo
        # 3. Anota a troca antes de começar.
        $texto = @{ mundo = $mundo; guardado = $guardado; preparo = $preparo } | ConvertTo-Json
        $bytes = [Text.Encoding]::UTF8.GetBytes($texto)
        $saida = [IO.File]::Open($anotacao, 'CreateNew')
        try { $saida.Write($bytes, 0, $bytes.Length); Gravar-NoDisco $saida } finally { $saida.Dispose() }
        # 4. Troca: guarda o save atual e coloca a cópia no lugar.
        $haviaSave = [IO.Directory]::Exists($mundo)
        if ($haviaSave) { Mover-Pasta $mundo $guardado }
        Mover-Pasta $preparo $mundo
        $terminou = $true
    } catch {
        $causa = Obter-Causa $_
        throw "A restauração falhou e o save anterior foi mantido: $causa"
    } finally {
        # O "finally" roda também com Ctrl+C, que o "catch" não percebe.
        if (-not $terminou) {
            try {
                [void](Desfazer-Pendencia $trabalho)
                if ([IO.Directory]::Exists($preparo)) { [IO.Directory]::Delete($preparo, $true) }
            } catch {
                throw "A restauração falhou ($causa) e não consegui desfazer tudo ($(Obter-Causa $_)). Seu save não foi apagado: está em $guardado ou em $mundo. Rode este programa de novo para recolocá-lo."
            }
        }
    }
    # A troca terminou; se a anotação não sair agora, a próxima execução a limpa.
    try { [IO.File]::Delete($anotacao) } catch { Write-Warning "Não consegui apagar $anotacao" }
    [pscustomobject]@{ Mundo = $mundo; Guardado = $(if ($haviaSave) { $guardado }) }
}

# -------------------------------------------------------------------- telas

function Perguntar([string]$Texto) { Read-Host $Texto }

function Mostrar-Copias($Copias) {
    $numero = 0
    foreach ($copia in $Copias) {
        $numero++
        $aviso = ''
        if ($copia.Suspeita) { $aviso = '  [SUSPEITA: feita ao ligar o PC ou com level.dat danificado]' }
        if ($copia.Problema) { $aviso = "  [COM PROBLEMA: $($copia.Problema)]" }
        Write-Host ('{0,3}. {1:dd/MM/yyyy HH:mm:ss}  {2}{3}' -f $numero, $copia.Data, $copia.Mundo, $aviso)
        if ($copia.Origem) { Write-Host "     $($copia.Origem)" }
    }
}

function Confirmar-Restauracao($Manifesto, [string]$Mundo) {
    Write-Host "`nA cópia está íntegra."
    if ($Manifesto.suspeita) { Write-Host 'ATENÇÃO: esta cópia está marcada como suspeita; prefira outra, se houver.' }
    Write-Host "Mundo: $($Manifesto.mundo)`nPasta: $Mundo"
    Write-Host "O save atual será guardado em: $(Obter-Trabalho ([IO.Path]::GetDirectoryName($Mundo)))"
    (Perguntar 'Digite RESTAURAR para continuar').Trim() -ceq 'RESTAURAR'
}

# Devolve 0 se deu certo e 1 se falhou ou foi cancelado.
function Iniciar-Programa([string]$Config, [bool]$SoListar) {
    try {
        $configuracao = Ler-Config $Config
        if (-not $SoListar) {
            # Primeiro resolve uma restauração anterior interrompida, se houver.
            foreach ($saves in $configuracao.Saves) {
                $trabalho = Obter-Trabalho (Resolver-Atalho $saves)
                if ([IO.File]::Exists([IO.Path]::Combine($trabalho, $Diario))) {
                    Exigir-JogoFechado
                    if (Desfazer-Pendencia $trabalho) {
                        Write-Host 'Uma restauração anterior parou no meio; o save foi recolocado.'
                    }
                }
            }
        }
        $copias = @(Listar-Copias $configuracao.Destino)
        if (-not $copias) { throw "Nenhuma cópia encontrada em $($configuracao.Destino)" }
        Mostrar-Copias $copias
        if ($SoListar) { return 0 }

        $resposta = (Perguntar 'Número da cópia (Enter cancela)').Trim()
        if (-not $resposta) { throw 'Restauração cancelada. Nada foi alterado.' }
        if ($resposta -notmatch '^[0-9]{1,6}$' -or [int]$resposta -lt 1 -or [int]$resposta -gt $copias.Count) {
            throw 'Número inválido. Nada foi alterado.'
        }
        Write-Host 'Conferindo a cópia...'
        $resultado = Restaurar-Copia $copias[[int]$resposta - 1].Arquivo $configuracao.Saves ${function:Confirmar-Restauracao}
        Write-Host "`nPronto! Mundo restaurado em: $($resultado.Mundo)"
        if ($resultado.Guardado) { Write-Host "Save anterior guardado em: $($resultado.Guardado)" }
        0
    } catch {
        Write-Host "`nERRO: $(Obter-Causa $_)" -ForegroundColor Red
        1
    }
}

# Com ". restaurar.ps1" (usado nos testes), só carrega as funções.
if ($MyInvocation.InvocationName -ne '.') { exit (Iniciar-Programa $Config $Listar.IsPresent) }
