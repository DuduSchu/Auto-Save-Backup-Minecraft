# Testes da restauração. Usam só um mundo fictício em uma pasta temporária.
# Uso: powershell -ExecutionPolicy Bypass -File tests\testar-restauracao.ps1
Set-StrictMode -Version 2
$ErrorActionPreference = 'Stop'
. (Join-Path (Split-Path $PSScriptRoot) 'restaurar.ps1')

$noWindows = [IO.Path]::DirectorySeparatorChar -eq '\'
$consultaReal = ${function:Obter-ProcessosJava}
$utf8 = New-Object Text.UTF8Encoding $false
$script:falhas = 0
$script:total = 0
$nomeMundo = 'Mundo Fictício [1]'
$dataFixa = New-Object DateTime(2026, 1, 2, 3, 4, 6, [DateTimeKind]::Utc)
$antigo = [ordered]@{ 'level.dat' = 'nivel antigo'; 'region/r.0.0.mca' = 'terreno antigo ' * 5000 }
$atual = [ordered]@{ 'level.dat' = 'nivel atual'; 'region/r.0.0.mca' = 'terreno atual'; 'novo.dat' = 'x' }

# Os testes não dependem dos programas abertos no PC. Um teste pode trocar esta
# função, e as demais, criando outra igual dentro dele: a troca some quando ele acaba.
function Obter-ProcessosJava { }
function Start-Sleep { }

function Afirmar($Condicao, [string]$Texto) { if (-not $Condicao) { throw "esperava: $Texto" } }

function Afirmar-Erro([string]$Padrao, [scriptblock]$Acao) {
    $mensagem = $null
    try { [void](& $Acao) } catch { $mensagem = $_.Exception.Message }
    Afirmar ($null -ne $mensagem) "um erro com '$Padrao'"
    Afirmar ($mensagem -match $Padrao) "'$Padrao' em '$mensagem'"
}

# Cria um zip no formato do backup.ps1; os parâmetros permitem estragá-lo.
function Criar-Copia([string]$Nome = '2026-01-02_03-04-05', $Arquivos = $antigo, $Gravados = $Arquivos,
                     [string[]]$Extras = @(), [int]$Formato = 1, [string]$Origem = $mundo, [bool]$Suspeita = $false) {
    $caminho = Join-Path (Join-Path $destino $nomeMundo) "$Nome.zip"
    [void][IO.Directory]::CreateDirectory((Split-Path $caminho))
    [IO.File]::Delete($caminho)
    $sha = [Security.Cryptography.SHA256]::Create()
    $lista = foreach ($n in $Arquivos.Keys) {
        $b = $utf8.GetBytes($Arquivos[$n])
        "$([BitConverter]::ToString($sha.ComputeHash($b)).Replace('-', '').ToLower())`t$($b.Length)`t$($dataFixa.Ticks)`t$n"
    }
    $itens = [ordered]@{ "$nomeMundo/vazia/" = '' }
    foreach ($n in $Gravados.Keys) { $itens["$nomeMundo/$n"] = $Gravados[$n] }
    foreach ($n in $Extras) { $itens[$n] = 'extra' }
    $itens['arquivos.tsv'] = ($lista -join "`n") + "`n"
    $itens['manifesto.json'] = @{
        formato = $Formato; mundo = $nomeMundo; origem = $Origem
        criado_em = '2026-01-02T03:04:05'; motivo = 'manual'; suspeita = $Suspeita
    } | ConvertTo-Json
    $pacote = [IO.Compression.ZipFile]::Open($caminho, 'Create')
    try {
        foreach ($n in $itens.Keys) {
            $saida = $pacote.CreateEntry($n).Open()
            $b = $utf8.GetBytes($itens[$n])
            $saida.Write($b, 0, $b.Length)
            $saida.Dispose()
        }
    } finally { $pacote.Dispose() }
    $caminho
}

function Restaurar([string]$Arquivo = $zip) { Restaurar-Copia $Arquivo @($saves) { $true } }

function Afirmar-Conteudo([string]$Pasta, $Esperado) {
    $achados = @(Get-ChildItem -LiteralPath $Pasta -Recurse -File -Force)
    Afirmar ($achados.Count -eq $Esperado.Count) "$($Esperado.Count) arquivos em $Pasta, há $($achados.Count)"
    foreach ($n in $Esperado.Keys) {
        Afirmar ([IO.File]::ReadAllText([IO.Path]::Combine($Pasta, $n)) -ceq $Esperado[$n]) "conteúdo certo em $n"
    }
}

# O save atual está no lugar e não sobrou nada pela metade.
function Afirmar-Intacto {
    Afirmar-Conteudo $mundo $atual
    Afirmar (@(Get-ChildItem -LiteralPath $saves -Force).Count -eq 1) 'só o mundo na pasta de saves'
    if (Test-Path -LiteralPath $trabalho) {
        Afirmar (@(Get-ChildItem -LiteralPath $trabalho -Force).Count -eq 0) 'pasta de trabalho vazia'
    }
}

# Prepara um mundo fictício novo, roda o teste e apaga a pasta temporária.
function Testar([string]$Nome, [scriptblock]$Teste) {
    $script:total++
    $raiz = Join-Path (Resolve-CaminhoReal ([IO.Path]::GetTempPath())) "teste-restauracao-$([Guid]::NewGuid().ToString('N'))"
    $saves = [IO.Path]::Combine($raiz, 'jogo', 'saves')
    $mundo = [IO.Path]::Combine($saves, $nomeMundo)
    $trabalho = [IO.Path]::Combine($raiz, 'jogo', $PastaDeTrabalho)
    $destino = [IO.Path]::Combine($raiz, 'copias')
    try {
        foreach ($n in $atual.Keys) {
            $alvo = [IO.Path]::Combine($mundo, $n)
            [void][IO.Directory]::CreateDirectory((Split-Path $alvo))
            [IO.File]::WriteAllText($alvo, $atual[$n], $utf8)
        }
        $zip = Criar-Copia
        & $Teste
        Write-Host "ok     $Nome"
    } catch {
        $script:falhas++
        Write-Host "FALHOU $Nome`n       $($_.Exception.Message)`n$($_.ScriptStackTrace)"
    } finally { if (Test-Path -LiteralPath $raiz) { Remove-Item -LiteralPath $raiz -Recurse -Force } }
}

# --------------------------------------------------------------- caso normal

Testar 'restaura e guarda o save atual' {
    $r = Restaurar
    Afirmar-Conteudo $r.Mundo $antigo
    Afirmar-Conteudo $r.Guardado $atual
    Afirmar ([IO.Directory]::Exists([IO.Path]::Combine($mundo, 'vazia'))) 'pasta vazia recriada'
    Afirmar ([IO.File]::GetLastWriteTimeUtc([IO.Path]::Combine($mundo, 'level.dat')) -eq $dataFixa) 'data original do arquivo'
    Afirmar (@(Get-ChildItem -LiteralPath $trabalho -Force).Count -eq 1) 'só o save guardado na pasta de trabalho'
}
Testar 'restaura um mundo excluído' {
    [IO.Directory]::Delete($mundo, $true)
    $r = Restaurar
    Afirmar-Conteudo $mundo $antigo
    Afirmar ($null -eq $r.Guardado) 'nenhum save guardado'
}
Testar 'sem confirmação não altera nada' {
    Afirmar-Erro 'cancelada' { Restaurar-Copia $zip @($saves) { $false } }
    Afirmar-Intacto
}
Testar 'recusa origem fora da configuração' {
    $outra = Criar-Copia -Origem ([IO.Path]::Combine($raiz, 'outra', $nomeMundo))
    Afirmar-Erro 'config.ini' { Restaurar $outra }
    Afirmar-Intacto
}
Testar 'segue atalho (junction) da pasta de saves' {
    $atalho = [IO.Path]::Combine($raiz, 'atalho')
    $tipo = if ($noWindows) { 'Junction' } else { 'SymbolicLink' }
    [void](New-Item -ItemType $tipo -Path $atalho -Target $saves)
    try {
        $r = Restaurar-Copia $zip @($atalho) { $true }
        Afirmar ($r.Mundo -eq $mundo) 'pasta verdadeira'
        Afirmar-Conteudo $mundo $antigo
    } finally { [IO.Directory]::Delete($atalho) }
}

# ---------------------------------------------------------- cópia corrompida

Testar 'recusa bytes trocados dentro do zip' {
    $dados = [IO.File]::ReadAllBytes($zip)
    # O maior arquivo fica no meio do zip; altera um trecho dele.
    $nome = $utf8.GetBytes('r.0.0.mca')
    for ($i = 0; $i -lt $dados.Length; $i++) {
        if (-not (Compare-Object $nome $dados[$i..($i + $nome.Length - 1)] -SyncWindow 0)) { break }
    }
    foreach ($j in 5..25) { $k = $i + $nome.Length + $j; $dados[$k] = $dados[$k] -bxor 255 }
    [IO.File]::WriteAllBytes($zip, $dados)
    Afirmar-Erro 'Cópia com problema' { Restaurar }
    Afirmar-Intacto
}
Testar 'recusa zip cortado' {
    $dados = [IO.File]::ReadAllBytes($zip)
    [IO.File]::WriteAllBytes($zip, $dados[0..([int]($dados.Length / 2))])
    Afirmar-Erro 'Cópia com problema' { Restaurar }
    Afirmar-Intacto
}
Testar 'recusa conteúdo diferente da lista' {
    $g = [ordered]@{ 'level.dat' = 'nivel trocad'; 'region/r.0.0.mca' = $antigo['region/r.0.0.mca'] }
    $c = Criar-Copia -Gravados $g
    Afirmar-Erro 'conteúdo alterado: level.dat' { Restaurar $c }
    Afirmar-Intacto
}
Testar 'recusa arquivo faltando ou sobrando' {
    $c = Criar-Copia -Gravados ([ordered]@{ 'level.dat' = $antigo['level.dat'] })
    Afirmar-Erro 'faltam 1' { Restaurar $c }
    $c = Criar-Copia -Extras "$nomeMundo/sobra.dat"
    Afirmar-Erro 'fora da lista' { Restaurar $c }
    Afirmar-Intacto
}
Testar 'recusa cópia sem level.dat ou de formato desconhecido' {
    $c = Criar-Copia -Arquivos ([ordered]@{ 'outro.dat' = '1' })
    Afirmar-Erro 'level.dat' { Restaurar $c }
    $c = Criar-Copia -Formato 2
    Afirmar-Erro 'formato 2' { Restaurar $c }
    Afirmar-Intacto
}
Testar 'recusa caminhos perigosos' {
    foreach ($ruim in '../fora.dat', 'C:/fora.dat', 'a\..\b', 'NUL', 'fim.') {
        $c = Criar-Copia -Arquivos ([ordered]@{ 'level.dat' = 'n'; $ruim = '1' })
        Afirmar-Erro 'não permitido' { Restaurar $c }
        $c = Criar-Copia -Extras "$nomeMundo/$ruim"
        Afirmar-Erro 'não permitido' { Restaurar $c }
    }
    $c = Criar-Copia -Extras 'fora.dat'
    Afirmar-Erro 'item inesperado' { Restaurar $c }
    Afirmar-Intacto
}

# ------------------------------------------------------------- falha no meio

Testar 'falha ao extrair mantém o save' {
    function Gravar-NoDisco { throw 'disco cheio' }
    Afirmar-Erro 'mantido: disco cheio' { Restaurar }
    Afirmar-Intacto
}
Testar 'falha ao guardar o save atual' {
    function Mover-Pasta { throw 'falha simulada' }
    Afirmar-Erro 'falha simulada' { Restaurar }
    Afirmar-Intacto
}
Testar 'falha depois de tirar o save do lugar devolve o save' {
    function Mover-Pasta($De, $Para) {
        if ($De -like '*preparando_*') { throw 'falha simulada' }
        [IO.Directory]::Move($De, $Para)
    }
    Afirmar-Erro 'mantido: falha simulada' { Restaurar }
    Afirmar-Intacto
}
Testar 'se nem desfazer funcionar, a próxima execução recupera' {
    & {
        function Mover-Pasta($De, $Para) {
            if ($Para -notlike '*_antes_*') { throw 'falha simulada' }
            [IO.Directory]::Move($De, $Para)
        }
        Afirmar-Erro 'não foi apagado' { Restaurar }
    }
    # É o mesmo estado que uma queda de luz deixaria: save fora do lugar e anotação gravada.
    Afirmar (-not [IO.Directory]::Exists($mundo)) 'mundo fora do lugar'
    Afirmar (Desfazer-Pendencia $trabalho) 'save devolvido'
    Afirmar-Intacto
}
Testar 'queda de luz depois da troca mantém o mundo restaurado' {
    $r = Restaurar
    @{ mundo = $mundo; guardado = $r.Guardado; preparo = "$trabalho/preparando_x" } | ConvertTo-Json |
        ForEach-Object { [IO.File]::WriteAllText([IO.Path]::Combine($trabalho, $Diario), $_, $utf8) }
    Afirmar (-not (Desfazer-Pendencia $trabalho)) 'nada a devolver'
    Afirmar-Conteudo $mundo $antigo
    Afirmar-Conteudo $r.Guardado $atual
}
Testar 'anotação ilegível não altera nada' {
    [void][IO.Directory]::CreateDirectory($trabalho)
    [IO.File]::WriteAllText([IO.Path]::Combine($trabalho, $Diario), 'lixo')
    Afirmar-Erro 'ilegível' { Restaurar }
    Afirmar-Conteudo $mundo $atual
}

# --------------------------------------------------------------- jogo aberto

Testar 'recusa com o Minecraft aberto' {
    foreach ($linha in 'java C:\Users\x\.minecraft\runtime\javaw.exe -Xmx2G', 'java') {
        function Obter-ProcessosJava { $linha }
        Afirmar-Erro 'aberto' { Restaurar }
    }
    Afirmar-Intacto
}
Testar 'outro programa Java não atrapalha' {
    function Obter-ProcessosJava { 'java -jar outro-programa.jar' }
    [void](Restaurar)
    Afirmar-Conteudo $mundo $antigo
}
Testar 'recusa se não der para verificar' {
    function Obter-ProcessosJava { throw 'sem acesso' }
    Afirmar-Erro 'Não consegui verificar' { Restaurar }
    Afirmar-Intacto
}
Testar 'recusa se o jogo abrir durante a extração' {
    $script:consultas = 0
    function Obter-ProcessosJava { if (++$script:consultas -gt 1) { 'java minecraft' } }
    Afirmar-Erro 'aberto' { Restaurar }
    Afirmar-Intacto
}
if ($noWindows) {    # no Linux, a trava não impede a leitura
Testar 'percebe o session.lock travado por outro programa' {
    $trava = [IO.Path]::Combine($mundo, 'session.lock')
    [IO.File]::WriteAllText($trava, 'x')
    Afirmar (-not (Test-MundoAberto $mundo)) 'mundo livre'
    # Outro processo segura a trava, como o jogo faz.
    $sinal = [IO.Path]::Combine($raiz, 'travado')
    $codigo = "`$f=[IO.File]::Open('$trava','Open','ReadWrite','ReadWrite'); `$f.Lock(0,1); [IO.File]::WriteAllText('$sinal','1'); [Threading.Thread]::Sleep(60000)"
    $codificado = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($codigo))
    $outro = Start-Process (Get-Process -Id $PID).Path "-NoProfile -EncodedCommand $codificado" -PassThru
    try {
        for ($i = 0; $i -lt 300 -and -not [IO.File]::Exists($sinal); $i++) { [Threading.Thread]::Sleep(100) }
        Afirmar (Test-MundoAberto $mundo) 'mundo em uso'
    } finally { $outro.Kill(); $outro.WaitForExit() }
}
    Testar 'consulta real de processos funciona no Windows' { [void](& $consultaReal) }
}

# ------------------------------------------------------------------ programa

function Criar-Config {
    # O "*" imita as instâncias do CurseForge; o BOM imita o Bloco de Notas.
    $c = [IO.Path]::Combine($raiz, 'config.ini')
    [IO.File]::WriteAllText($c, "[backup]`r`n; comentário`r`npastas_dos_saves =`r`n    $raiz/nao-existe`r`n    $raiz/*/saves`r`ndestino = $destino`r`ncopias_para_guardar = 10`r`n", (New-Object Text.UTF8Encoding $true))
    $c
}

Testar 'lista por data, mostra avisos e ignora cópias parciais' {
    [void](Criar-Copia '2026-05-01_00-00-00' -Suspeita $true)
    $ruim = Criar-Copia '2026-03-01_00-00-00'
    [IO.File]::WriteAllText($ruim, 'lixo')
    [IO.File]::WriteAllText($ruim.Replace('03-01', '06-01') + '.parcial', '')
    $lista = @(Listar-Copias $destino)
    Afirmar (($lista | ForEach-Object { $_.Data.Month }) -join ',' -eq '5,3,1') 'ordem 5,3,1'
    Afirmar ($lista[0].Suspeita -and $lista[1].Problema -and -not $lista[2].Problema) 'avisos certos'
    Afirmar ((Iniciar-Programa (Criar-Config) $true) -eq 0) 'código 0'
    Afirmar-Intacto
}
Testar 'fluxo completo com confirmação digitada' {
    function Perguntar($Texto) { if ($Texto -like 'Número*') { '1' } else { 'RESTAURAR' } }
    Afirmar ((Iniciar-Programa (Criar-Config) $false) -eq 0) 'código 0'
    Afirmar-Conteudo $mundo $antigo
}
Testar 'respostas que não confirmam deixam tudo como está' {
    foreach ($caso in @('', ''), @('9', ''), @('abc', ''), @('1', 'sim')) {
        function Perguntar($Texto) { if ($Texto -like 'Número*') { $caso[0] } else { $caso[1] } }
        Afirmar ((Iniciar-Programa (Criar-Config) $false) -eq 1) 'código 1'
        Afirmar-Intacto
    }
}
Testar 'ao abrir, recoloca o save de uma restauração interrompida' {
    [void][IO.Directory]::CreateDirectory($trabalho)
    [IO.Directory]::Move($mundo, [IO.Path]::Combine($trabalho, 'guardado'))
    [IO.File]::WriteAllText([IO.Path]::Combine($trabalho, $Diario),
        (@{ mundo = $mundo; guardado = 'guardado'; preparo = 'preparando_x' } | ConvertTo-Json), $utf8)
    function Perguntar { '' }
    [void](Iniciar-Programa (Criar-Config) $false)
    Afirmar-Intacto
}
Testar 'recusa enquanto uma cópia está em andamento' {
    $trava = [IO.File]::Open([IO.Path]::Combine($destino, '.backup.lock'), 'OpenOrCreate', 'ReadWrite', 'None')
    try { Afirmar ((Iniciar-Programa (Criar-Config) $false) -eq 1) 'código 1' } finally { $trava.Dispose() }
    Afirmar-Intacto
}
Testar 'restaura uma cópia feita pelo backup.ps1, também com a pasta em outro lugar por atalho' {
    # .minecraft pode ser um atalho para outro disco: a configuração aponta para o atalho.
    $atalho = [IO.Path]::Combine($raiz, 'atalho')
    $tipo = if ($noWindows) { 'Junction' } else { 'SymbolicLink' }
    [void](New-Item -ItemType $tipo -Path $atalho -Target ([IO.Path]::GetDirectoryName($saves)))
    [IO.Directory]::Delete($destino, $true)
    [void][IO.Directory]::CreateDirectory($destino)
    [void][IO.Directory]::CreateDirectory([IO.Path]::Combine($mundo, 'vazia'))
    $c = [IO.Path]::Combine($raiz, 'config.ini')
    [IO.File]::WriteAllText($c, "[backup]`npastas_dos_saves = $atalho/saves`ndestino = $destino`ncopias_para_guardar = 10`n", $utf8)
    try {
        & (Get-Process -Id $PID).Path -NoProfile -ExecutionPolicy Bypass -File (Join-Path (Split-Path $PSScriptRoot) 'backup.ps1') -Config $c | Out-Host
        Afirmar ($LASTEXITCODE -eq 0) 'backup.ps1 terminou bem'
        # Estraga o mundo e depois restaura.
        [IO.File]::WriteAllText([IO.Path]::Combine($mundo, 'level.dat'), 'estragado')
        [IO.Directory]::Delete([IO.Path]::Combine($mundo, 'region'), $true)
        [IO.Directory]::Delete([IO.Path]::Combine($mundo, 'vazia'))
        function Perguntar($Texto) { if ($Texto -like 'Número*') { '1' } else { 'RESTAURAR' } }
        Afirmar ((Iniciar-Programa $c $false) -eq 0) 'código 0'
        Afirmar-Conteudo $mundo $atual
        Afirmar ([IO.Directory]::Exists([IO.Path]::Combine($mundo, 'vazia'))) 'pasta vazia recriada'
    } finally { [IO.Directory]::Delete($atalho) }
}
Testar 'usa o destino extra se o principal estiver desconectado' {
    $extra = [IO.Path]::Combine($raiz, 'nuvem')
    $c = Criar-Config
    [IO.File]::AppendAllText($c, "destino_extra = $extra`r`n")
    [IO.Directory]::Move($destino, $extra)
    function Perguntar($Texto) { if ($Texto -like 'Número*') { '1' } else { 'RESTAURAR' } }
    Afirmar ((Iniciar-Programa $c $false) -eq 0) 'código 0'
    Afirmar-Conteudo $mundo $antigo
}
Testar 'configuração ausente gera erro claro' {
    Afirmar-Erro 'Não achei a configuração' { Read-Configuracao ([IO.Path]::Combine($raiz, 'nada.ini')) }
}

Write-Host "`n$($script:total - $script:falhas) de $($script:total) testes passaram."
exit [int]($script:falhas -gt 0)
