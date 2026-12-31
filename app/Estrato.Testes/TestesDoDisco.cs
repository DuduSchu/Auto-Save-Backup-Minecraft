using Estrato.Core;
using Xunit;

namespace Estrato.Testes;

/// <summary>O espaço que sobra e o disco que volta com outra letra. Aqui, cada "disco" é uma pasta.</summary>
public sealed class TestesDoDisco : IDisposable
{
    readonly Fabrica f = new();
    readonly List<Volume> ligados = [];
    public void Dispose() => f.Dispose();

    string Disco(string letra) => Path.Combine(f.Raiz, letra);
    string Copias(string letra) => Path.Combine(Disco(letra), "Backups Minecraft");
    string Ficha => Path.Combine(f.Raiz, "dados", "discos.json");
    DiscoDasCopias Novo() => new(Ficha, () => ligados);

    void Ligar(string letra, string serie)
    {
        Directory.CreateDirectory(Disco(letra));
        ligados.Add(new(Disco(letra), serie));
    }

    void Desligar(string letra) => ligados.RemoveAll(v => v.Raiz == Disco(letra));

    void MudarDeLetra(string de, string para)
    {
        var serie = ligados.Single(v => v.Raiz == Disco(de)).Serie;
        Desligar(de);
        Directory.Move(Disco(de), Disco(para));
        ligados.Add(new(Disco(para), serie));
    }

    /// <summary>Um disco em E com uma cópia, já conhecido pelo Estrato.</summary>
    string ComCopiaEmE()
    {
        Ligar("C", "1111");
        Ligar("E", "AAAA");
        f.Ajustes.Destino = Copias("E");
        var mundo = f.Mundo();
        f.Copiar();
        Assert.Equal((Paradeiro.NoLugar, Copias("E")), Novo().Procurar(Copias("E")));
        return mundo;
    }

    [Fact]
    public void Acha_o_disco_que_voltou_com_outra_letra()
    {
        ComCopiaEmE();
        MudarDeLetra("E", "F");
        Assert.Equal((Paradeiro.Mudou, Copias("F")), Novo().Procurar(Copias("E")));
        // Outra troca, a partir do endereço novo, e a volta para a letra de antes
        Novo().Acompanhar([(Copias("E"), Copias("F"))], [Copias("F")]);
        Assert.Equal((Paradeiro.NoLugar, Copias("F")), Novo().Procurar(Copias("F")));
        MudarDeLetra("F", "E");
        Assert.Equal((Paradeiro.Mudou, Copias("E")), Novo().Procurar(Copias("F")));
    }

    [Fact]
    public void Acha_mesmo_se_outro_disco_pegou_a_letra()
    {
        ComCopiaEmE();
        MudarDeLetra("E", "F");
        Ligar("E", "BBBB");
        Assert.Equal((Paradeiro.Mudou, Copias("F")), Novo().Procurar(Copias("E")));
    }

    [Fact]
    public void Na_duvida_nao_troca()
    {
        ComCopiaEmE();
        Desligar("E");
        Directory.Move(Disco("E"), Disco("guardado"));
        Assert.Equal((Paradeiro.Fora, Copias("E")), Novo().Procurar(Copias("E")));

        // A mesma pasta em outro disco não é o disco das cópias
        Directory.CreateDirectory(Disco("G"));
        Directory.Move(Copias("guardado"), Copias("G"));
        ligados.Add(new(Disco("G"), "CCCC"));
        Assert.Equal(Paradeiro.Fora, Novo().Procurar(Copias("E")).Paradeiro);

        // O disco certo, mas sem as cópias
        Ligar("H", "AAAA");
        Directory.CreateDirectory(Copias("H"));
        Assert.Equal(Paradeiro.Fora, Novo().Procurar(Copias("E")).Paradeiro);

        // Dois discos iguais, porque um foi clonado do outro
        ligados.RemoveAll(v => v.Raiz == Disco("G"));
        ligados.Add(new(Disco("G"), "AAAA"));
        Assert.Equal(Copias("G"), Novo().Procurar(Copias("E")).Pasta);
        foreach (var arquivo in Directory.GetFiles(Copias("G"), "*", SearchOption.AllDirectories))
        {
            var alvo = Path.Combine(Copias("H"), Path.GetRelativePath(Copias("G"), arquivo));
            Directory.CreateDirectory(Path.GetDirectoryName(alvo)!);
            File.Copy(arquivo, alvo);
        }
        Assert.Equal(Paradeiro.Fora, Novo().Procurar(Copias("E")).Paradeiro);
    }

    [Fact]
    public void Disco_novo_com_copias_na_mesma_letra_passa_a_valer()
    {
        ComCopiaEmE();
        ligados[1] = ligados[1] with { Serie = "DDDD" };   // trocou o disco e trouxe as cópias
        Assert.Equal(Paradeiro.NoLugar, Novo().Procurar(Copias("E")).Paradeiro);
        MudarDeLetra("E", "F");
        Assert.Equal((Paradeiro.Mudou, Copias("F")), Novo().Procurar(Copias("E")));
    }

    [Fact]
    public void Sem_saber_qual_era_o_disco_nada_muda()
    {
        ComCopiaEmE();
        MudarDeLetra("E", "F");
        File.Delete(Ficha);
        Assert.Equal((Paradeiro.NoLugar, Copias("E")), Novo().Procurar(Copias("E")));
        File.WriteAllText(Ficha, "estragado");
        Assert.Equal((Paradeiro.NoLugar, Copias("E")), Novo().Procurar(Copias("E")));
        // Pasta de rede: não está na lista de discos
        Assert.Equal(Paradeiro.NoLugar, Novo().Procurar(Path.Combine(f.Raiz, "rede")).Paradeiro);
    }

    [Fact]
    public async Task O_programa_continua_as_mesmas_copias_na_letra_nova()
    {
        var mundo = ComCopiaEmE();
        f.Ajustes.DestinoExtra = Path.Combine(Disco("E"), "Segunda");
        f.Copiar();
        f.Ajustes.Configurado = true;
        f.Ajustes.DiasGuardados = 9;
        var dados = Path.Combine(f.Raiz, "dados");
        f.Ajustes.Gravar(Path.Combine(dados, "ajustes.json"));
        var central = new Central(dados, () => ligados);
        var avisos = new List<string>();
        central.Avisos.Avisou += (titulo, texto, _) => avisos.Add($"{titulo}|{texto}");
        Assert.True(central.ProcurarDiscos());
        Assert.Empty(avisos);

        MudarDeLetra("E", "F");
        Fabrica.Jogar(mundo, 5);
        var r = Assert.Single(await central.Copiar(Motivo.Manual));   // acha o disco antes de copiar
        Assert.Equal((Situacao.Copiou, ""), (r.Situacao, r.FalhaExtra));
        Assert.StartsWith(Copias("F"), r.Arquivo);
        Assert.Equal((Copias("F"), Path.Combine(Disco("F"), "Segunda"), 9), (central.Ajustes.Destino, central.Ajustes.DestinoExtra, central.Ajustes.DiasGuardados));
        Assert.Equal(Copias("F"), Ajustes.Ler(Path.Combine(dados, "ajustes.json")).Destino);
        Assert.False(Directory.Exists(Disco("E")));   // nada foi criado na letra antiga
        Assert.Equal(["Consolidado"], Directory.GetDirectories(Copias("F")).Select(Path.GetFileName));
        Assert.Equal(2, avisos.Count(a => a.StartsWith("Achei o disco das cópias|")));

        MudarDeLetra("F", "E");
        Assert.True(central.ProcurarDiscos());
        Assert.Equal(Copias("E"), central.Ajustes.Destino);
    }

    Central Configurada(Func<IReadOnlyList<Volume>>? volumes = null)
    {
        f.Ajustes.Configurado = true;
        var dados = Path.Combine(f.Raiz, "dados");
        f.Ajustes.Gravar(Path.Combine(dados, "ajustes.json"));
        return new Central(dados, volumes ?? (() => ligados));
    }

    [Fact]
    public void A_escolha_da_pessoa_vale_mais_que_o_disco_que_estava_na_letra()
    {
        ComCopiaEmE();
        var central = Configurada();
        MudarDeLetra("E", "F");
        Assert.True(central.ProcurarDiscos());
        Assert.Equal(Copias("F"), central.Ajustes.Destino);
        Ligar("E", "NOVO");
        central.Mudar(a => a.Destino = Copias("E"));
        Assert.True(central.ProcurarDiscos());
        Assert.Equal(Copias("E"), central.Ajustes.Destino);
    }

    [Fact]
    public void Dois_discos_de_copias_que_trocam_de_letra_nao_trocam_de_papel()
    {
        ComCopiaEmE();
        Ligar("F", "BBBB");
        f.Ajustes.DestinoExtra = Copias("F");
        f.Copiar();
        var central = Configurada();
        Assert.True(central.ProcurarDiscos());
        Assert.Contains(Deposito.Listar(Copias("F")), d => d.TemCopias);
        Directory.Move(Disco("E"), Disco("x"));
        Directory.Move(Disco("F"), Disco("E"));
        Directory.Move(Disco("x"), Disco("F"));
        ligados.RemoveAll(v => v.Serie != "1111");
        ligados.AddRange([new(Disco("E"), "BBBB"), new(Disco("F"), "AAAA")]);
        foreach (var _ in new[] { 1, 2 })   // e não fica trocando de volta
        {
            Assert.True(central.ProcurarDiscos());
            Assert.Equal((Copias("F"), Copias("E")), (central.Ajustes.Destino, central.Ajustes.DestinoExtra));
        }
    }

    [Fact]
    public async Task Um_erro_na_procura_nao_impede_a_copia()
    {
        f.Mundo();
        var central = Configurada(() => throw new InvalidOperationException("defeito"));
        Assert.Equal(Situacao.Copiou, Assert.Single(await central.Copiar(Motivo.Manual)).Situacao);
        File.WriteAllText(Ficha, "[null, {}]");
        Assert.Equal(Paradeiro.NoLugar, Novo().Procurar(f.Destino).Paradeiro);
    }

    [Fact]
    public void Copias_na_raiz_do_disco()
    {
        Ligar("E", "AAAA");
        f.Ajustes.Destino = Disco("E");
        f.Mundo();
        f.Copiar();
        Novo().Procurar(Disco("E"));
        MudarDeLetra("E", "F");
        Assert.Equal((Paradeiro.Mudou, Disco("F")), Novo().Procurar(Disco("E")));
    }

    [Fact]
    public void Outro_disco_na_letra_avisa_uma_vez_e_nao_muda_o_endereco()
    {
        ComCopiaEmE();
        f.Ajustes.Configurado = true;
        var dados = Path.Combine(f.Raiz, "dados");
        f.Ajustes.Gravar(Path.Combine(dados, "ajustes.json"));
        var central = new Central(dados, () => ligados);
        var avisos = new List<string>();
        central.Avisos.Avisou += (titulo, _, _) => avisos.Add(titulo);
        Directory.Move(Disco("E"), Disco("guardado"));
        Desligar("E");
        Ligar("E", "BBBB");
        Assert.False(central.ProcurarDiscos());
        Assert.False(central.ProcurarDiscos());
        Assert.Equal(["Este é outro disco"], avisos);
        Assert.Equal(Copias("E"), central.Ajustes.Destino);
    }

    [Fact]
    public void Conta_quantas_camadas_cabem_como_a_copia_vai_exigir()
    {
        const long MB = 1 << 20;
        Assert.Equal(0, Discos.Cabem(livre: 549 * MB, mundo: 500 * MB, copia: 100 * MB));   // 500 do mundo + 50 de folga
        Assert.Equal(1, Discos.Cabem(550 * MB, 500 * MB, 100 * MB));
        Assert.Equal(3, Discos.Cabem(750 * MB, 500 * MB, 100 * MB));
        Assert.True(Discos.Cabem(long.MaxValue, 1, 0) > 0);
        Assert.True(Discos.Livre(f.Raiz) > 0);
        Assert.Null(Discos.Livre(@"\\servidor\pasta"));
        Assert.Null(Discos.Livre(""));
    }

    [Fact]
    public void Le_o_numero_de_serie_dos_discos_de_verdade()
    {
        if (!OperatingSystem.IsWindows()) { Assert.Empty(Discos.Volumes()); return; }
        var sistema = Path.GetPathRoot(Environment.SystemDirectory)!;
        var c = Assert.Single(Discos.Volumes(), v => v.Raiz == sistema);
        using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c vol {sistema[..2]}") { RedirectStandardOutput = true })!;
        Assert.Contains(c.Serie, p.StandardOutput.ReadToEnd().Replace("-", ""));
        Assert.Equal($"no disco {sistema[..2]}", Discos.NoDisco(sistema + "pasta"));
    }
}
