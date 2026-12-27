using System.Text.Json;
using Estrato.Core;
using Xunit;

namespace Estrato.Testes;

/// <summary>O Windows foi formatado, e o usuário agora tem outro nome. As cópias precisam achar o caminho de volta.</summary>
public sealed class TestesDoReencontro : IDisposable
{
    const string PerfilAntigo = @"C:\Users\Estrato Antigo";
    readonly Fabrica f = new();
    readonly Restauracao r = new(() => false);
    public TestesDoReencontro() => f.Ajustes.Perfil = f.Raiz;   // os mundos ficam em <perfil>/jogo/saves
    public void Dispose() => f.Dispose();

    static string Antigo(string nome) => $@"{PerfilAntigo}\jogo\saves\{nome}";
    string Nuvem => Path.Combine(f.Raiz, "nuvem");

    /// <summary>Faz parecer que as cópias vieram de outro Windows: o endereço muda no depósito, e o das cópias fica entre os antigos.</summary>
    static void Formatar(string destino, string pasta, string mundo, string? origem = null) =>
        File.WriteAllText(Path.Combine(destino, pasta, "origem.json"), JsonSerializer.Serialize(new { origem = origem ?? Antigo(Path.GetFileName(mundo)), antigas = new[] { mundo } }));

    (string Mundo, Dictionary<string, string> Foto) Perder(string nome = "Consolidado")
    {
        var mundo = f.Mundo(nome);
        var foto = Fabrica.Foto(mundo);
        f.Copiar();
        Directory.Delete(mundo, true);
        Formatar(f.Destino, nome, mundo);
        return (mundo, foto);
    }

    Copia CopiaDe(string pasta) => Deposito.Listar(f.Destino).Single(d => Path.GetFileName(d.Pasta) == pasta).Copias()[0];

    [Fact]
    public void Acha_o_lugar_de_hoje()
    {
        Reencontro.Lugar Onde(string origem, bool outra = false, Func<string, bool>? existe = null) => Reencontro.Localizar(origem, f.Ajustes, outra, existe);
        Assert.Equal(new(Path.Combine(f.Saves, "A"), false, false), Onde(Path.Combine(f.Saves, "A")));
        Assert.Equal(new(Path.Combine(f.Saves, "A"), true, false), Onde(Antigo("A")));
        Assert.Equal(new(Path.Combine(f.Saves, "A"), true, false), Onde(@"d:/users/Outro/JOGO/Saves/A"));

        // Só a pasta do usuário pode ser diferente
        foreach (var estranho in new[] { @"C:\Users\Antigo\outro\jogo\saves\A", @"C:\Users\Antigo\jogo\A", @"D:\jogo\saves\A", @"C:\Users\Antigo\jogo\x\..\saves\A", "/etc/A" })
            Assert.Throws<Falha>(() => { Onde(estranho); });
        Assert.Throws<Falha>(() => { Onde($@"{PerfilAntigo}\jogo\saves\.."); });

        // A conta antiga ainda existe neste PC: o mundo é dela, e só dá para fazer um separado
        Assert.Contains("outra conta", Assert.Throws<Falha>(() => { Onde(Antigo("A"), existe: p => p == PerfilAntigo); }).Message);
        Assert.True(Onde(Antigo("A"), outra: true, existe: _ => true).Realocado);
    }

    [Fact]
    public void Perfil_de_launcher_so_vale_se_a_pasta_existe()
    {
        f.Ajustes.Fontes = [new Fonte { Nome = "CurseForge", Caminho = Path.Combine(f.Raiz, "curse", "*", "saves") }];
        const string origem = @"C:\Users\Antigo\curse\Pacote\saves\Cidade";
        Assert.Throws<Falha>(() => { Reencontro.Localizar(origem, f.Ajustes); });
        var saves = Directory.CreateDirectory(Path.Combine(f.Raiz, "curse", "Pacote", "saves")).FullName;
        Assert.Equal(Path.Combine(saves, "Cidade"), Reencontro.Localizar(origem, f.Ajustes).Mundo);
        Assert.Throws<Falha>(() => { Reencontro.Localizar(origem.Replace("Pacote", "Pacote 2"), f.Ajustes); });
    }

    [Fact]
    public void Mundo_volta_com_outro_usuario_e_as_copias_continuam_na_mesma_pasta()
    {
        f.Ajustes.DestinoExtra = Nuvem;
        var (mundo, foto) = Perder();
        Formatar(Nuvem, "Consolidado", mundo);
        Assert.Equal(Protecoes.Apagado, Assert.Single(Acervo.Listar(f.Ajustes)).Protecao);

        var volta = Assert.Single(Reencontro.Trazer(f.Ajustes, () => false));
        Assert.Equal(("Consolidado", ""), (volta.Nome, volta.Problema));
        Assert.Equal(foto, Fabrica.Foto(mundo));
        Assert.Empty(Reencontro.Procurar(f.Ajustes));
        var item = Assert.Single(Acervo.Listar(f.Ajustes));
        Assert.Equal((mundo, Protecoes.Protegido, 1), (item.Pasta, item.Protecao, item.Copias.Count));
        Assert.Equal([Antigo("Consolidado")], Deposito.Procurar(f.Destino, mundo)!.Antigas);

        // Nada mudou, então não copia de novo. Depois de jogar, a cópia cai na mesma pasta, aqui e na nuvem
        Assert.Equal(Situacao.Igual, Assert.Single(f.Copiar()).Situacao);
        Assert.Equal(mundo, Assert.Single(Deposito.Listar(Nuvem)).Origem);
        Fabrica.Jogar(mundo, 7);
        Assert.Equal("", Assert.Single(f.Copiar()).FalhaExtra);
        foreach (var destino in new[] { f.Destino, Nuvem }) Assert.Equal(["Consolidado"], Directory.GetDirectories(destino).Select(Path.GetFileName));

        // As cópias de antes, que trazem o endereço velho, continuam servindo
        Assert.NotNull(r.Restaurar(f.Copias()[^1].Arquivo, f.Ajustes));
    }

    [Fact]
    public void Pasta_do_launcher_oficial_que_ainda_nao_existe_e_criada()
    {
        var (mundo, foto) = Perder();
        Directory.Delete(Path.Combine(f.Raiz, "jogo"), true);
        Assert.Equal("", Assert.Single(Reencontro.Trazer(f.Ajustes, () => false)).Problema);
        Assert.Equal(foto, Fabrica.Foto(mundo));

        // O mesmo com o mesmo nome de usuário
        Directory.Delete(Path.Combine(f.Raiz, "jogo"), true);
        Assert.Equal("", Assert.Single(Reencontro.Trazer(f.Ajustes, () => false)).Problema);
        Assert.Equal(foto, Fabrica.Foto(mundo));

        // Uma pasta avulsa que sumiu pode ser um disco desligado: não cria nada
        Directory.Delete(Path.Combine(f.Raiz, "jogo"), true);
        f.Ajustes.Fontes[0].Nome = Launchers.PastaAvulsa;
        Assert.Contains("Não sei onde colocar", Assert.Single(Reencontro.Procurar(f.Ajustes)).Motivo);
        Assert.Throws<Falha>(() => { r.Restaurar(CopiaDe("Consolidado").Arquivo, f.Ajustes); });
        Assert.False(Directory.Exists(Path.Combine(f.Raiz, "jogo")));
    }

    [Fact]
    public void Mundo_com_o_mesmo_nome_nunca_e_trocado()
    {
        var (mundo, _) = Perder();
        f.Mundo();
        Fabrica.Jogar(mundo, 40);
        var atual = Fabrica.Foto(mundo);
        var arquivo = CopiaDe("Consolidado").Arquivo;
        Assert.True(Reencontro.NomeOcupado(arquivo, f.Ajustes));
        Assert.Contains("já existe outro", Assert.Single(Reencontro.Trazer(f.Ajustes, () => false)).Problema);
        Assert.Throws<Falha>(() => { r.Restaurar(arquivo, f.Ajustes); });
        Assert.Equal(atual, Fabrica.Foto(mundo));

        // Com outro nome, vem sem mexer no atual nem adotar as cópias
        Restauracao.AbrirComoNovo(arquivo, "Consolidado de antes", f.Ajustes);
        Assert.True(Mundos.LevelLegivel(Path.Combine(f.Saves, "Consolidado de antes")));
        Assert.Equal(atual, Fabrica.Foto(mundo));
        Assert.NotNull(Deposito.Procurar(f.Destino, Antigo("Consolidado")));

        // O mundo daqui também some, mas tem as próprias cópias: juntar os dois esconderia um deles
        f.Copiar();
        Directory.Delete(mundo, true);
        Assert.Throws<Falha>(() => { r.Restaurar(arquivo, f.Ajustes); });
        var (nomes, voltam) = (Reencontro.Procurar(f.Ajustes), Reencontro.Procurar(f.Ajustes).Where(p => p.Motivo == ""));
        Assert.Equal(2, nomes.Count);
        Assert.Contains("Consolidado (2)", Assert.Single(voltam).Melhor!.Arquivo);
    }

    [Fact]
    public void Mundo_criado_durante_a_extracao_tambem_nao_e_trocado()
    {
        var (mundo, _) = Perder();
        var arquivo = CopiaDe("Consolidado").Arquivo;
        var vezes = 0;
        Assert.Throws<Falha>(() => { new Restauracao(() => { if (++vezes == 2) f.Mundo(regioes: 1); return false; }).Restaurar(arquivo, f.Ajustes); });
        Assert.Single(Directory.GetFiles(Path.Combine(mundo, "region")));
        Assert.Equal(Antigo("Consolidado"), Assert.Single(Deposito.Listar(f.Destino)).Origem);
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(f.Raiz, "jogo", Restauracao.PastaDeTrabalho)));
    }

    [Fact]
    public void Queda_de_luz_entre_adotar_e_mover_nao_perde_nem_duplica()
    {
        var (mundo, foto) = Perder();
        Assert.Single(Deposito.Listar(f.Destino)).Adotar(mundo);   // parou exatamente aqui
        Assert.Equal("", Assert.Single(Reencontro.Procurar(f.Ajustes)).Motivo);
        Assert.Equal("", Assert.Single(Reencontro.Trazer(f.Ajustes, () => false)).Problema);
        Assert.Equal(foto, Fabrica.Foto(mundo));
        Fabrica.Jogar(mundo, 5);
        f.Copiar();
        Assert.Single(Directory.GetDirectories(f.Destino));
    }

    [Fact]
    public void Traz_todos_e_conta_os_que_ficaram()
    {
        Perder("Bom");
        Perder("Estragado");
        var (suspeito, _) = Perder("Suspeito");
        var (fora, _) = Perder("Fora");
        f.Ajustes.TirarDaProtecao(Antigo(Path.GetFileName(fora)));
        // Duas instalações antigas com o mesmo mundo: vem o de cópia mais nova
        Perder("Repetido");
        var pasta = Path.Combine(f.Destino, "Repetido");
        Directory.CreateDirectory(pasta + " (2)");
        File.Copy(CopiaDe("Repetido").Arquivo, Path.Combine(pasta + " (2)", "2020-01-01_10-00-00.zip"));
        Formatar(f.Destino, "Repetido (2)", Path.Combine(f.Saves, "Repetido"), @"C:\Users\Estrato Mais Antigo\jogo\saves\Repetido");

        var ruim = CopiaDe("Estragado").Arquivo;
        var bytes = File.ReadAllBytes(ruim);
        bytes[bytes.Length / 3] ^= 1;
        File.WriteAllBytes(ruim, bytes);
        // O "Suspeito" só tem uma cópia feita depois de uma queda de luz
        f.Mundo("Suspeito");
        foreach (var c in Deposito.Procurar(f.Destino, Antigo("Suspeito"))!.Copias()) File.Delete(c.Arquivo);
        Formatar(f.Destino, "Suspeito", suspeito, suspeito);
        f.Copiar(Motivo.Inicializacao);
        Directory.Delete(suspeito, true);
        Formatar(f.Destino, "Suspeito", suspeito);

        var voltas = Reencontro.Trazer(f.Ajustes, () => false);
        Assert.Equal(["Bom", "Repetido"], voltas.Where(v => v.Problema == "").Select(v => v.Nome).Order());
        Assert.Equal(["Estragado", "Repetido", "Suspeito"], voltas.Where(v => v.Problema != "").Select(v => v.Nome).Order());
        Assert.Equal(["Bom", "Repetido"], Directory.GetDirectories(f.Saves).Select(Path.GetFileName).Order());
        Assert.Contains("nenhuma cópia", voltas.Single(v => v.Nome == "Suspeito").Problema);
        Assert.Equal(DateTime.Today, voltas.Single(v => v is { Nome: "Repetido", Problema: "" }).Copia!.Data.Date);

        // Mundos de uma conta que ainda existe neste PC não entram
        Assert.DoesNotContain(Reencontro.Procurar(f.Ajustes, p => p == PerfilAntigo), p => p.Nome is "Estragado" or "Suspeito");
    }

    [Fact]
    public void Copia_de_outro_mundo_colocada_na_pasta_nao_troca_o_dono()
    {
        var a = f.Mundo("A");
        var b = f.Mundo("B", regioes: 1);
        f.Copiar();
        var intruso = Path.Combine(f.Destino, "A", "2026-01-01_10-00-00.zip");
        File.Copy(f.Copias("B")[0].Arquivo, intruso);
        var antes = Fabrica.Foto(a);
        r.Restaurar(intruso, f.Ajustes);
        Assert.Equal(antes, Fabrica.Foto(a));
        Assert.NotNull(Restauracao.UltimoGuardado(b));
    }

    [Fact]
    public void Prefere_o_disco_que_ja_tem_copias()
    {
        string Disco(string nome, string? copia, string? origem = "x")
        {
            var pasta = Directory.CreateDirectory(Path.Combine(f.Raiz, nome, "Backups Minecraft", "Mundo")).FullName;
            if (origem is not null) File.WriteAllText(Path.Combine(pasta, "origem.json"), JsonSerializer.Serialize(new { origem = Antigo("Mundo") }));
            if (copia is not null) File.WriteAllText(Path.Combine(pasta, copia), "");
            return Path.Combine(f.Raiz, nome);
        }
        string[] discos = [Disco("vazio", null), Disco("alheio", "2026-12-26_10-00-00.zip", null), Disco("velho", "2026-01-01_10-00-00.zip"), Disco("novo", "2026-12-24_10-00-00.zip"), Path.Combine(f.Raiz, "nada")];
        Assert.Equal(Path.Combine(f.Raiz, "novo", "Backups Minecraft"), Launchers.PastaComCopias(discos));
        Assert.Null(Launchers.PastaComCopias([discos[0], discos[1], discos[4]]));
        Assert.Equal(["Mundo"], Reencontro.ComCopias(Path.Combine(f.Raiz, "novo", "Backups Minecraft")).Select(m => m.Nome));
    }

    [Fact]
    public void O_perfil_nao_vai_para_o_arquivo()
    {
        Assert.Equal(f.Raiz, f.Ajustes.Clonar().Perfil);
        var arquivo = Path.Combine(f.Raiz, "ajustes.json");
        f.Ajustes.Gravar(arquivo);
        Assert.DoesNotContain("Perfil", File.ReadAllText(arquivo));
    }

    [Fact]
    public void Conta_que_ha_uma_copia_mais_nova_com_problema()
    {
        var mundo = f.Mundo();
        f.Copiar();
        Fabrica.Envelhecer(f.Copias()[0], DateTime.Today.AddDays(-2));
        Fabrica.Jogar(mundo, 7);
        f.Copiar();
        Directory.Delete(mundo, true);
        Assert.Null(Assert.Single(Reencontro.Procurar(f.Ajustes)).Preterida);
        var copias = f.Copias();
        Deposito.DoArquivo(copias[0].Arquivo)!.AnotarConferencia(copias[0].Nome, "estragada", DateTime.Now);
        var p = Assert.Single(Reencontro.Procurar(f.Ajustes));
        Assert.Equal((copias[1].Nome, copias[0].Nome), (p.Melhor!.Nome, p.Preterida!.Nome));
    }
}
