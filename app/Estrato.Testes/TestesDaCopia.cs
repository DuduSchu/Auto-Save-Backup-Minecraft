using System.IO.Compression;
using System.Text;
using Estrato.Core;
using Xunit;

namespace Estrato.Testes;

public sealed class TestesDaCopia : IDisposable
{
    readonly Fabrica f = new();
    public void Dispose() => f.Dispose();

    [Fact]
    public void Copia_e_nao_altera_o_mundo()
    {
        var mundo = f.Mundo();
        var antes = Fabrica.Foto(mundo);
        var r = Assert.Single(f.Copiar());
        Assert.Equal(Situacao.Copiou, r.Situacao);
        Assert.Equal(antes, Fabrica.Foto(mundo));
        var c = Assert.Single(f.Copias());
        Assert.True(c.Boa);
        Assert.Equal("1.21.11", c.Manifesto.versao);
        Assert.Equal(0, c.Manifesto.danos);
        FormatoDaCopia.Conferir(c.Arquivo);
        Assert.Contains(c.Nome, File.ReadAllText(Path.Combine(f.Destino, "LISTA DE COPIAS.txt")));
    }

    [Fact]
    public void Sem_mudanca_nao_faz_outra()
    {
        f.Mundo();
        f.Copiar();
        Assert.Equal(Situacao.Igual, f.Copiar()[0].Situacao);
        Assert.Single(f.Copias());
    }

    [Fact]
    public void A_nova_do_mesmo_dia_substitui_a_anterior()
    {
        var mundo = f.Mundo();
        f.Copiar();
        Fabrica.Jogar(mundo, 7);
        f.Copiar();
        Assert.Single(f.Copias());
    }

    [Fact]
    public void Guarda_os_ultimos_dias_e_preserva_as_fixadas()
    {
        var mundo = f.Mundo();
        for (var dia = 8; dia >= 1; dia--)
        {
            Fabrica.Jogar(mundo, dia);
            f.Copiar();
            var nova = f.Copias().First(c => !c.Fixada && c.Data.Date == DateTime.Today);
            var velha = Fabrica.Envelhecer(nova, DateTime.Today.AddDays(-dia).AddHours(12));
            if (dia == 8) Deposito.Procurar(f.Destino, mundo)!.Fixar(f.Copias().First(c => c.Arquivo == velha), true);
        }
        Fabrica.Jogar(mundo, 99);
        f.Copiar();
        var copias = f.Copias();
        Assert.Equal(5, copias.Count(c => !c.Fixada));
        Assert.Equal(DateTime.Today.AddDays(-8), Assert.Single(copias, c => c.Fixada).Data.Date);
    }

    [Theory]
    [InlineData(4, true)]     // sessão curta: pula
    [InlineData(30, false)]
    public void Sessao_curta_nao_gera_copia(double minutos, bool pula)
    {
        var mundo = f.Mundo();
        f.Copiar();
        Fabrica.Jogar(mundo, 5);
        Assert.Equal(pula ? Situacao.Pulou : Situacao.Copiou, f.Copiar(Motivo.Fechamento, minutos, "s1")[0].Situacao);
    }

    [Fact]
    public void Sessoes_curtas_se_somam_mas_a_mesma_nao_conta_duas_vezes()
    {
        var mundo = f.Mundo();
        f.Copiar();
        Fabrica.Jogar(mundo, 1); Assert.Equal(Situacao.Pulou, f.Copiar(Motivo.Fechamento, 6, "a")[0].Situacao);
        Fabrica.Jogar(mundo, 2); Assert.Equal(Situacao.Pulou, f.Copiar(Motivo.Fechamento, 7, "a")[0].Situacao);
        Fabrica.Jogar(mundo, 3); Assert.Equal(Situacao.Copiou, f.Copiar(Motivo.Fechamento, 5, "b")[0].Situacao);
    }

    [Fact]
    public void Mudanca_pequena_nao_gera_copia_automatica()
    {
        var mundo = f.Mundo();
        f.Copiar();
        File.WriteAllText(Path.Combine(mundo, "nota.txt"), "pouca coisa");
        Assert.Equal(Situacao.Pulou, f.Copiar(Motivo.Fechamento, 60, "a")[0].Situacao);
        Assert.Equal(Situacao.Copiou, f.Copiar()[0].Situacao);   // a manual copia sempre que algo mudou
    }

    [Fact]
    public void Terreno_danificado_nao_apaga_a_copia_boa_do_dia()
    {
        var mundo = f.Mundo();
        f.Copiar();
        var boa = f.Copias()[0];
        // Queda de luz: o meio do arquivo vira zeros
        var regiao = Path.Combine(mundo, "region", "r.0.-1.mca");
        var bytes = File.ReadAllBytes(regiao);
        bytes.AsSpan(16384, 40960).Clear();
        File.WriteAllBytes(regiao, bytes);

        var r = f.Copiar()[0];
        Assert.Equal(Situacao.Copiou, r.Situacao);
        Assert.Contains("10 pedaços", r.Aviso);
        var copias = f.Copias();
        Assert.Equal(2, copias.Count);
        Assert.False(copias[0].Boa);
        Assert.True(copias[1].Fixada);
        Assert.Equal(boa.Nome, copias[1].Nome);
        Assert.Contains("terreno", copias[1].Nota);

        // O dano já conhecido não marca as próximas como suspeitas para sempre
        Fabrica.Jogar(mundo, 1);
        bytes.CopyTo(bytes, 0);
        File.WriteAllBytes(Path.Combine(mundo, "region", "r.1.-1.mca"), bytes);
        f.Copiar();
        Assert.True(f.Copias()[0].Boa);
    }

    [Fact]
    public void Level_zerado_gera_copia_suspeita_e_fixa_a_boa()
    {
        var mundo = f.Mundo();
        f.Copiar();
        File.WriteAllBytes(Path.Combine(mundo, "level.dat"), new byte[2000]);
        var r = f.Copiar()[0];
        Assert.Contains("level.dat", r.Aviso);
        Assert.Equal([false, true], f.Copias().Select(c => c.Boa));
        Assert.True(f.Copias()[1].Fixada);
    }

    [Fact]
    public void Atualizacao_do_jogo_fixa_a_ultima_copia_da_versao_anterior()
    {
        var mundo = f.Mundo();
        f.Copiar();
        Fabrica.Level(mundo, "Consolidado", "26.1", 4790);
        var r = f.Copiar()[0];
        Assert.Contains("26.1", r.Aviso);
        var copias = f.Copias();
        Assert.Equal(2, copias.Count);
        Assert.True(copias[1].Fixada);
        Assert.Equal("Última cópia antes de atualizar para 26.1", copias[1].Nota);
    }

    [Fact]
    public void Copia_apos_queda_e_suspeita_e_nao_apaga_nada()
    {
        var mundo = f.Mundo();
        f.Copiar();
        Fabrica.Jogar(mundo, 3);
        f.Copiar(Motivo.Inicializacao);
        Assert.Equal([false, true], f.Copias().Select(c => c.Boa));
    }

    [Fact]
    public void Conferencia_percebe_um_byte_trocado()
    {
        f.Mundo();
        f.Copiar();
        var arquivo = f.Copias()[0].Arquivo;
        var bytes = File.ReadAllBytes(arquivo);
        bytes[bytes.Length / 2] ^= 0x55;
        File.WriteAllBytes(arquivo, bytes);
        Assert.Throws<Falha>(() => { FormatoDaCopia.Conferir(arquivo); });
    }

    [Fact]
    public void Zip_com_muitos_arquivos_e_arquivo_grande()
    {
        // Mais de 65 mil itens exige o índice de 64 bits; o grande usa a gravação aos poucos
        var caminho = Path.Combine(f.Raiz, "muitos.zip");
        var grande = new byte[3 << 20];
        new Random(5).NextBytes(grande.AsSpan(0, 1 << 20));
        using (var fluxo = File.Create(caminho))
        using (var zip = new EscritorDeZip(fluxo))
        {
            zip.GravarAosPoucos("São João/grande.dat", DateTime.Now, gravar => { gravar(grande.AsMemory(0, 1 << 21)); gravar(grande.AsMemory(1 << 21)); return grande.Length; });
            for (var i = 0; i < 70000; i++) zip.Texto($"a/{i}.txt", i.ToString());
            zip.Pasta("vazia/");
        }
        using var lido = ZipFile.OpenRead(caminho);
        Assert.Equal(70002, lido.Entries.Count);
        using var m = new MemoryStream();
        using (var d = lido.GetEntry("São João/grande.dat")!.Open()) d.CopyTo(m);
        Assert.Equal(grande, m.ToArray());
        using var t = new StreamReader(lido.GetEntry("a/69999.txt")!.Open());
        Assert.Equal("69999", t.ReadToEnd());
    }

    [Theory]
    [InlineData("../fora.txt")]
    [InlineData("C:/x")]
    [InlineData("a/../../b")]
    [InlineData("con.txt")]
    [InlineData("nome ")]
    public void Recusa_nomes_perigosos(string nome) => Assert.Throws<Falha>(() => FormatoDaCopia.ValidarNome(nome));

    [Fact]
    public void Segundo_destino_recebe_e_limpa()
    {
        f.Ajustes.DestinoExtra = Path.Combine(f.Raiz, "nuvem");
        var mundo = f.Mundo();
        f.Copiar();
        Fabrica.Jogar(mundo, 4);
        var r = f.Copiar()[0];
        Assert.Equal("", r.FalhaExtra);
        var extra = Assert.Single(Deposito.Listar(f.Ajustes.DestinoExtra));
        Assert.Equal(f.Copias()[0].Nome, Assert.Single(extra.Copias()).Nome);
    }

    [Fact]
    public void Dois_mundos_de_mesmo_nome_nao_se_misturam()
    {
        var mundo = f.Mundo();
        f.Copiar();
        var outra = Path.Combine(f.Raiz, "modpack", "saves");
        Directory.CreateDirectory(outra);
        Directory.Move(mundo, Path.Combine(outra, "Consolidado"));
        f.Mundo(regioes: 1);
        f.Ajustes.Fontes.Add(new Fonte { Nome = "Outra pasta", Caminho = outra, Ativa = true });
        f.Copiar();
        Assert.Equal(["Consolidado", "Consolidado (2)"], Deposito.Listar(f.Destino).Select(d => Path.GetFileName(d.Pasta)));
    }

    [Fact]
    public void Pasta_que_ja_tinha_coisas_da_pessoa_nao_e_usada()
    {
        f.Mundo();
        var minha = Path.Combine(f.Destino, "Consolidado");
        Directory.CreateDirectory(minha);
        File.WriteAllText(Path.Combine(minha, "2020-01-01_00-00-00.zip"), "cópia feita à mão");
        f.Copiar();
        Assert.Equal("cópia feita à mão", File.ReadAllText(Path.Combine(minha, "2020-01-01_00-00-00.zip")));
        Assert.Single(f.Copias());
    }

    [Fact]
    public void Destino_dentro_dos_saves_e_recusado()
    {
        f.Mundo();
        f.Ajustes.Destino = Path.Combine(f.Saves, "copias");
        Assert.Equal(TipoDeFalha.Configuracao, Assert.Throws<Falha>(() => { f.Copiar(); }).Tipo);
    }

    [Fact]
    public void Outra_copia_em_andamento_so_adia()
    {
        f.Mundo();
        Directory.CreateDirectory(f.Destino);
        using var trava = Trava.Pegar(f.Destino);
        Assert.Equal(TipoDeFalha.EmUso, Assert.Throws<Falha>(() => { f.Copiar(); }).Tipo);
    }

    [Fact]
    public void Cancelar_nao_deixa_restos()
    {
        f.Mundo();
        using var parar = new CancellationTokenSource();
        var progresso = new Imediato(_ => parar.Cancel());
        Assert.ThrowsAny<OperationCanceledException>(() => { new Protecao(f.Ajustes).Copiar(Motivo.Manual, progresso: progresso, parar: parar.Token); });
        Assert.Empty(Directory.GetFiles(f.Destino, "*.zip*", SearchOption.AllDirectories));
    }

    sealed class Imediato(Action<Progresso> acao) : IProgress<Progresso> { public void Report(Progresso p) => acao(p); }

    [Fact]
    public void Ficha_do_mundo()
    {
        var ficha = Mundos.LerFicha(f.Mundo());
        Assert.Equal(("Consolidado", "1.21.11", "Sobrevivência", 342L, 87.0), (ficha.Titulo, ficha.Versao, ficha.Modo, ficha.Dia!.Value, ficha.HorasJogadas!.Value));
        Assert.Equal("", Mundos.LerFicha(f.Raiz).Versao);   // pasta sem level.dat não dá erro
    }

    [Fact]
    public void Nbt_estragado_nao_trava()
    {
        var mundo = f.Mundo();
        var bom = File.ReadAllBytes(Path.Combine(mundo, "level.dat"));
        var r = new Random(1);
        for (var i = 0; i < 500; i++)
        {
            var ruim = bom[..r.Next(bom.Length)];
            if (ruim.Length > 20) ruim[r.Next(10, ruim.Length)] ^= (byte)r.Next(1, 255);
            File.WriteAllBytes(Path.Combine(mundo, "level.dat"), ruim);
            Mundos.LevelLegivel(mundo);
            Mundos.LerFicha(mundo);
        }
    }

    [Fact]
    public void Mapa_compara_o_mundo_com_a_copia()
    {
        var mundo = f.Mundo();
        f.Copiar();
        Fabrica.Jogar(mundo, 0, 5000);
        var agora = Mapa.DoMundo(mundo, Dimensao.Superficie);
        var antes = Mapa.DaCopia(f.Copias()[0].Arquivo, Dimensao.Superficie);
        Assert.Equal(1364, agora.Chunks);
        Assert.Equal(682, Mapa.Mudados(agora, antes));
        Assert.Equal(0, Mapa.DoMundo(mundo, Dimensao.Nether).Chunks);
    }

    [Theory]
    [InlineData("region/r.0.0.mca", Dimensao.Superficie)]
    [InlineData("dimensions/minecraft/overworld/region/r.0.0.mca", Dimensao.Superficie)]
    [InlineData("DIM-1/region/r.0.0.mca", Dimensao.Nether)]
    [InlineData("dimensions/minecraft/the_end/region/r.0.0.mca", Dimensao.End)]
    [InlineData("entities/r.0.0.mca", null)]
    public void Reconhece_as_dimensoes_antigas_e_novas(string caminho, Dimensao? esperada) => Assert.Equal(esperada, Dimensoes.De(caminho));

    [Fact]
    public void Aproveita_o_config_ini_da_ferramenta_antiga()
    {
        var ini = Path.Combine(f.Raiz, "config.ini");
        File.WriteAllText(ini, """
            ; comentário
            [backup]
            pastas_dos_saves =
                %APPDATA%\.minecraft\saves
                ; %USERPROFILE%\curseforge\minecraft\Instances\*\saves
            destino = E:\Backups Minecraft
            copias_para_guardar = 7
            minutos_minimos = 10
            mudanca_minima_mb = 1,5
            [monitor]
            intervalo = 5
            """);
        var a = Ajustes.DoConfigIni(ini);
        Assert.Equal((@"E:\Backups Minecraft", 7, 1.5, ""), (a.Destino, a.DiasGuardados, a.MudancaMinimaMB, a.DestinoExtra));
        Assert.Equal(@"%APPDATA%\.minecraft\saves", Assert.Single(a.Fontes).Caminho);

        // O caminho do config.ini vem do atalho que o monitor antigo criou
        var atalho = Path.Combine(f.Raiz, "monitor.lnk");
        File.WriteAllBytes(atalho, [1, 2, 3, .. Encoding.Unicode.GetBytes($"-NoProfile -File \"x\" -Config \"{ini}\" -PastaDados \"y\"")]);
        Assert.Equal(ini, FerramentaAntiga.AcharConfig(atalho));
    }

    [Fact]
    public void Ajustes_estragados_sao_guardados_a_parte()
    {
        var arquivo = Path.Combine(f.Raiz, "ajustes.json");
        f.Ajustes.Gravar(arquivo);
        Assert.Equal(f.Destino, Ajustes.Ler(arquivo).Destino);
        File.WriteAllText(arquivo, "{ cortado");
        Assert.False(Ajustes.Ler(arquivo).Configurado);
        Assert.True(File.Exists(arquivo + ".ilegivel"));
    }

    [Theory]
    [InlineData(@"javaw.exe -cp x net.minecraft.client.main.Main --gameDir C:\x", true)]
    [InlineData("javaw.exe -cp NewLaunch.jar org.prismlauncher.EntryPoint", true)]
    [InlineData("javaw.exe -jar planilha.jar", false)]
    [InlineData(null, true)]
    public void Diferencia_o_jogo_de_outros_programas_Java(string? linha, bool jogo) => Assert.Equal(jogo, SondaDoWindows.PareceJogo(linha));
}
