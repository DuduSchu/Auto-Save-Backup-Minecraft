# Testa o Estrato.exe de verdade: abre, clica em "Proteger meus mundos", simula o jogo e uma queda de luz.
# Só roda no GitHub Actions, porque instala o programa e mexe na conta do Windows.
# Com -Anterior, começa pela versão já publicada e depois atualiza para a nova.
param([Parameter(Mandatory)][string]$Programa, [string]$Anterior)
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true') { Write-Host 'Pulado: só roda no GitHub Actions.'; exit 0 }
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes

function Esperar([string]$O_que, [int]$Segundos, [scriptblock]$Pronto) {
    $relogio = [Diagnostics.Stopwatch]::StartNew()
    while ($relogio.Elapsed.TotalSeconds -lt $Segundos) {
        try { $r = & $Pronto } catch { $r = $null }
        if ($r) { Write-Host ('ok  {0} ({1:N1} s)' -f $O_que, $relogio.Elapsed.TotalSeconds); return $r }
        Start-Sleep -Milliseconds 300
    }
    Write-Host "Diário:"; Get-Content "$env:LOCALAPPDATA\Estrato\diario.log" -Encoding UTF8 -ErrorAction SilentlyContinue | Write-Host
    throw "Não aconteceu a tempo: $O_que"
}
function Janela { Get-Process Estrato -ErrorAction SilentlyContinue | Where-Object MainWindowHandle -ne 0 | Select-Object -First 1 }
function Itens { [Windows.Automation.AutomationElement]::FromHandle((Janela).MainWindowHandle).FindAll('Descendants', [Windows.Automation.Condition]::TrueCondition) }
function Clicar([string]$Botao, [int]$Segundos) {
    $b = Esperar "o botão '$Botao' aparece" $Segundos {
        Itens | Where-Object { $_.Current.Name -eq $Botao -and $_.Current.ControlType -eq [Windows.Automation.ControlType]::Button } | Select-Object -First 1
    }
    $b.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
}
function Diario([string]$Texto) { (Get-Content "$env:LOCALAPPDATA\Estrato\diario.log" -Raw -Encoding UTF8) -match $Texto }

# Mundo fictício, feito com um level.dat mínimo e um terreno de 6 MB
$saves = "$env:APPDATA\.minecraft\saves"
$mundo = "$saves\Mundo de teste"
[void][IO.Directory]::CreateDirectory("$mundo\region")
$nbt = [byte[]](10,0,0, 10,0,4) + [Text.Encoding]::ASCII.GetBytes('Data') + [byte[]](1,0,1,97,1, 0,0)
$f = [IO.File]::Create("$mundo\level.dat"); $g = New-Object IO.Compression.GZipStream $f, ([IO.Compression.CompressionMode]::Compress)
$g.Write($nbt, 0, $nbt.Length); $g.Dispose(); $f.Dispose()
function Jogar([int]$Semente) {
    $b = New-Object byte[] 6MB; (New-Object Random $Semente).NextBytes($b)
    [Array]::Clear($b, 0, 8192)   # índice vazio: um terreno válido, sem chunks
    [IO.File]::WriteAllBytes("$mundo\region\r.0.0.mca", $b)
}
Jogar 1
$original = (Get-FileHash "$mundo\region\r.0.0.mca").Hash
# Um "jogo" de mentira: um programa chamado javaw.exe com a opção que o Minecraft usa
$java = "$env:RUNNER_TEMP\javaw.exe"; Copy-Item "$env:SystemRoot\System32\cmd.exe" $java
function Abrir-Jogo([int]$Segundos) { Start-Process $java "/c ping -n $Segundos 127.0.0.1 >nul & rem --gameDir teste" -WindowStyle Hidden -PassThru }

$primeiro = if ($Anterior) { $Anterior } else { $Programa }
Start-Process $primeiro
$p = Esperar 'a janela abre' 60 { Janela }
$raiz = [Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
$nome = New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::NameProperty), 'Proteger meus mundos'
$botao = Esperar 'o botão aparece' 20 { $raiz.FindFirst('Descendants', $nome) }
$botao.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()

$instalado = "$env:LOCALAPPDATA\Programs\Estrato\Estrato.exe"
[void](Esperar 'o programa se instala' 30 { Test-Path $instalado })
[void](Esperar 'inicia com o Windows' 10 { (Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run').Estrato -like '*--segundo-plano' })
[void](Esperar 'cria o atalho no menu Iniciar' 10 { (New-Object -ComObject WScript.Shell).CreateShortcut("$([Environment]::GetFolderPath('Programs'))\Estrato.lnk").TargetPath -eq $instalado })
$ajustes = Esperar 'grava os ajustes' 10 { Get-Content "$env:LOCALAPPDATA\Estrato\ajustes.json" -Raw -Encoding UTF8 | ConvertFrom-Json }
Write-Host "    destino escolhido: $($ajustes.Destino)"
$copias = "$($ajustes.Destino)\Mundo de teste"
[void](Esperar 'faz a primeira cópia' 60 { Get-ChildItem $copias -Filter *.zip })

if ($Anterior) {
    # Quem já usa: basta abrir o arquivo novo. Ele fecha o antigo, troca o programa e mantém ajustes e cópias
    $versao = (Get-Item $Programa).VersionInfo.FileVersion
    Start-Sleep 5
    Start-Process $Programa
    [void](Esperar "atualiza de $((Get-Item $instalado).VersionInfo.FileVersion) para $versao" 60 { (Get-Item $instalado).VersionInfo.FileVersion -eq $versao -and (Janela).Path -eq $instalado })
    $depois = Get-Content "$env:LOCALAPPDATA\Estrato\ajustes.json" -Raw -Encoding UTF8 | ConvertFrom-Json
    if (-not $depois.Configurado -or $depois.Destino -ne $ajustes.Destino) { throw 'A atualização perdeu os ajustes.' }
    if (@(Get-ChildItem $copias -Filter *.zip).Count -ne 1) { throw 'A atualização mexeu nas cópias.' }
    Write-Host 'ok  a atualização manteve os ajustes e as cópias'
}

# Abrir de novo não cria um segundo programa
Start-Process $Programa -Wait
if (@(Get-Process Estrato).Count -ne 1) { throw 'Há mais de um Estrato aberto.' }
Write-Host 'ok  só um programa por vez'

# Sessão curta: percebe o jogo abrir e fechar, e não gera cópia
Start-Sleep 20
$jogo = Abrir-Jogo 15
[void](Esperar 'percebe o jogo aberto' 20 { Diario 'Minecraft aberto' })
Jogar 2
[void](Esperar 'percebe o jogo fechado' 40 { Diario 'Minecraft fechado' })
[void](Esperar 'pula a sessão curta' 60 { Diario 'sem cópia nova' })

# Queda de luz: programa e jogo somem de repente
$antes = @(Select-String -Path "$env:LOCALAPPDATA\Estrato\diario.log" -Pattern 'Minecraft aberto').Count
$jogo = Abrir-Jogo 300
[void](Esperar 'percebe o jogo aberto de novo' 20 { @(Select-String -Path "$env:LOCALAPPDATA\Estrato\diario.log" -Pattern 'Minecraft aberto').Count -gt $antes })
Jogar 3
Get-Process Estrato | Stop-Process -Force
Stop-Process -Id $jogo.Id -Force; Get-Process ping -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Process $instalado '--segundo-plano'
[void](Esperar 'depois da queda, guarda outra cópia sem apagar a boa' 90 { @(Get-ChildItem $copias -Filter *.zip).Count -eq 2 })
if (Janela) { throw 'Abriu a janela ao iniciar em segundo plano.' }
Write-Host 'ok  inicia sem janela, ao lado do relógio'
$m = [Math]::Round((Get-Process Estrato).WorkingSet64 / 1MB); $c = (Get-Process Estrato).TotalProcessorTime.TotalSeconds
Start-Sleep 20
Write-Host ('    parado: {0} MB de memória, {1:N2} s de processador em 20 s' -f $m, ((Get-Process Estrato).TotalProcessorTime.TotalSeconds - $c))

# PC formatado: sem o programa, sem os ajustes e sem a pasta do jogo. As cópias dizem que vieram de outro usuário.
$fechar = @(Get-Process Estrato); $fechar | Stop-Process -Force; $fechar | Wait-Process -Timeout 30 -ErrorAction SilentlyContinue
Start-Sleep 2
Remove-Item "$env:APPDATA\.minecraft", "$env:LOCALAPPDATA\Estrato", (Split-Path $instalado) -Recurse -Force
Remove-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name Estrato
$origem = @{ origem = 'C:\Users\Nome antigo\AppData\Roaming\.minecraft\saves\Mundo de teste'; antigas = @($mundo) }
[IO.File]::WriteAllText("$copias\origem.json", ($origem | ConvertTo-Json))
$antigas = @(Get-ChildItem $copias -Filter *.zip | ForEach-Object Name)
Start-Process $Programa
[void](Esperar 'a primeira tela mostra as cópias de antes' 60 { Itens | Where-Object { $_.Current.Name -like 'Achei cópias de 1 mundo em*Mundo de teste*' } })
Clicar 'Proteger meus mundos' 20
Clicar 'Trazer de volta' 60
[void](Esperar 'o mundo volta para o jogo' 60 { (Get-FileHash "$mundo\region\r.0.0.mca").Hash -eq $original -and (Test-Path "$mundo\level.dat") })
Clicar 'Entendi' 60
[void](Esperar 'a próxima cópia fica pronta' 90 { Get-ChildItem $copias -Filter *.zip | Where-Object { $antigas -notcontains $_.Name } })
if (Test-Path "$copias (2)") { throw 'O mundo que voltou ganhou uma segunda pasta de cópias.' }
if (([IO.File]::ReadAllText("$copias\origem.json") | ConvertFrom-Json).origem -ne $mundo) { throw 'A pasta das cópias não acompanhou o mundo.' }
Write-Host 'ok  as cópias continuam na mesma pasta depois de formatar o PC'
# Deu ruim!: com o jogo aberto, um clique fixa a última cópia boa. Quando ele fecha, o Estrato pergunta se é para voltar
$bom = (Get-FileHash "$mundo\region\r.0.0.mca").Hash
[IO.File]::WriteAllBytes("$mundo\session.lock", [byte[]](0xE2, 0x98, 0x83))
$aberto = [IO.File]::Open("$mundo\session.lock", 'Open', 'ReadWrite', 'ReadWrite'); $aberto.Lock(0, 3)   # como o jogo faz
$jogo = Abrir-Jogo 300
Clicar 'Deu ruim!' 40
[void](Esperar 'fixa a última cópia boa com o jogo aberto' 30 { Get-ChildItem "$copias\Fixadas" -Filter *.zip })
Jogar 4
$aberto.Dispose()
Stop-Process -Id $jogo.Id -Force; Get-Process ping -ErrorAction SilentlyContinue | Stop-Process -Force
Clicar 'Voltar' 60
[void](Esperar 'o mundo volta a ser o de antes do estrago' 60 { (Get-FileHash "$mundo\region\r.0.0.mca").Hash -eq $bom })
Clicar 'Entendi' 60

# Cadê o disco?: as cópias ficam em um disco de verdade (virtual), que muda da letra R: para a S: com o Estrato aberto
$fechar = @(Get-Process Estrato); $fechar | Stop-Process -Force; $fechar | Wait-Process -Timeout 30 -ErrorAction SilentlyContinue
$vhd = "$env:RUNNER_TEMP\copias.vhd"
[IO.File]::WriteAllLines("$env:RUNNER_TEMP\disco.txt", [string[]]("create vdisk file=`"$vhd`" maximum=300 type=expandable", "select vdisk file=`"$vhd`"", 'attach vdisk', 'create partition primary', 'format fs=ntfs quick', 'assign letter=R'))
diskpart /s "$env:RUNNER_TEMP\disco.txt" | Out-Null
[void](Esperar 'o disco R: fica pronto' 30 { Test-Path 'R:\' })
Copy-Item (Split-Path $copias) 'R:\Backups Minecraft' -Recurse
$arquivo = "$env:LOCALAPPDATA\Estrato\ajustes.json"
$ajustes = Get-Content $arquivo -Raw -Encoding UTF8 | ConvertFrom-Json
$ajustes.Destino = 'R:\Backups Minecraft'
[IO.File]::WriteAllText($arquivo, ($ajustes | ConvertTo-Json -Depth 5))
Start-Process $instalado
[void](Esperar 'guarda qual é o disco das cópias' 60 { (Get-Content "$env:LOCALAPPDATA\Estrato\discos.json" -Raw) -match 'R:' })
Start-Sleep 40   # ao abrir, o Estrato confere os mundos uma vez: espera terminar, para não trocar a letra no meio
Set-Partition -DriveLetter R -NewDriveLetter S
[void](Esperar 'reconhece o disco na letra nova' 60 { (Get-Content $arquivo -Raw -Encoding UTF8 | ConvertFrom-Json).Destino -eq 'S:\Backups Minecraft' })
$antigas = @(Get-ChildItem 'S:\Backups Minecraft' -Filter *.zip -Recurse | ForEach-Object Name)
Jogar 5
Clicar 'Copiar agora' 30
[void](Esperar 'a próxima cópia vai para o disco certo' 60 { Get-ChildItem 'S:\Backups Minecraft\Mundo de teste' -Filter *.zip | Where-Object { $antigas -notcontains $_.Name } })
if (Test-Path 'S:\Backups Minecraft\Mundo de teste (2)') { throw 'O mundo ganhou uma segunda pasta de cópias no disco que mudou de letra.' }
Get-Process Estrato | Stop-Process -Force
Write-Host 'TUDO CERTO'
