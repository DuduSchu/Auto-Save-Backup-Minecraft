using System.Text.Json;
using Estrato.Core;
using Xunit;

namespace Estrato.Testes;

public sealed class TestesDaRestauracao : IDisposable
{
    readonly Fabrica f = new();
    readonly Restauracao r = new(() => false);
    public void Dispose() => f.Dispose();
    string Trabalho => Path.Combine(f.Raiz, "jogo", Restauracao.PastaDeTrabalho);

    [Fact]
    public void Restaura_identico_e_guarda_o_atual()
    {
        var mundo = f.Mundo();
        var original = Fabrica.Foto(mundo);
        f.Copiar();
        Fabrica.Jogar(mundo, 50);
        var estragado = Fabrica.Foto(mundo);
        var guardado = r.Restaurar(f.Copias()[0].Arquivo, f.Ajustes);
        Assert.Equal(Datas(original), Datas(Fabrica.Foto(mundo)));
        Assert.Equal(estragado, Fabrica.Foto(guardado!));

        // E dá para desfazer
        Assert.Equal(guardado, Restauracao.UltimoGuardado(mundo)!.Value.Pasta);
        r.Voltar(mundo, guardado!);
        Assert.Equal(estragado, Fabrica.Foto(mundo));
        Assert.Equal(Datas(original), Datas(Fabrica.Foto(Restauracao.UltimoGuardado(mundo)!.Value.Pasta)));
        Assert.Empty(Directory.GetFiles(Trabalho));
    }

    static Dictionary<string, string> Datas(Dictionary<string, string> foto) => foto;

    [Fact]
    public void Recupera_mundo_apagado()
    {
        var mundo = f.Mundo();
        var original = Fabrica.Foto(mundo);
        f.Copiar();
        Directory.Delete(mundo, true);
        Assert.Null(r.Restaurar(f.Copias()[0].Arquivo, f.Ajustes));
        Assert.Equal(original, Fabrica.Foto(mundo));
    }

    [Fact]
    public void Abre_a_copia_como_outro_mundo_com_o_nome_escolhido()
    {
        var mundo = f.Mundo();
        File.Copy(Path.Combine(mundo, "level.dat"), Path.Combine(mundo, "level.dat_old"));
        f.Copiar();
        var antes = Fabrica.Foto(mundo);
        var arquivo = f.Copias()[0].Arquivo;
        const string nome = "Vila do Açaí 🏰";
        Assert.Equal(nome, Restauracao.AbrirComoNovo(arquivo, $"  {nome} ", f.Ajustes));
        var novo = Path.Combine(f.Saves, nome);
        Assert.Equal(antes, Fabrica.Foto(mundo));
        Assert.Empty(Directory.GetDirectories(Trabalho));

        // Só o título muda; o resto do mundo e dos dados dele é igual
        static Dictionary<string, string> SemLevel(Dictionary<string, string> foto) => foto.Where(p => !p.Key.StartsWith("level.dat")).ToDictionary();
        Assert.Equal(SemLevel(antes), SemLevel(Fabrica.Foto(novo)));
        foreach (var level in new[] { "level.dat", "level.dat_old" })
        {
            var (velho, atual) = (Abrir(Path.Combine(mundo, level)), Abrir(Path.Combine(novo, level)));
            // O Java exige o emoji em dois pedaços de 3 bytes
            byte[] titulo = [.. "Vila do Açaí "u8, 0xED, 0xA0, 0xBC, 0xED, 0xBF, 0xB0];
            Assert.Equal(Trocar(velho, "Consolidado"u8.ToArray(), titulo), atual);
        }
        Assert.Equal(Mundos.LerFicha(mundo) with { Titulo = nome }, Mundos.LerFicha(novo));
        Assert.True(Mundos.LevelLegivel(novo));

        // Repetir o nome, mesmo com outras maiúsculas, não sobrescreve nada
        var criado = Fabrica.Foto(novo);
        Assert.Throws<Falha>(() => Restauracao.AbrirComoNovo(arquivo, nome, f.Ajustes));
        Assert.Throws<Falha>(() => Restauracao.AbrirComoNovo(arquivo, "CONSOLIDADO", f.Ajustes));
        Assert.Equal(criado, Fabrica.Foto(novo));
        Assert.Equal(antes, Fabrica.Foto(mundo));

        static byte[] Abrir(string caminho)
        {
            using var g = new System.IO.Compression.GZipStream(File.OpenRead(caminho), System.IO.Compression.CompressionMode.Decompress);
            using var m = new MemoryStream();
            g.CopyTo(m);
            return m.ToArray();
        }
        static byte[] Trocar(byte[] tudo, byte[] de, byte[] para)
        {
            var i = tudo.AsSpan().IndexOf(de);
            return [.. tudo[..(i - 2)], 0, (byte)para.Length, .. para, .. tudo[(i + de.Length)..]];
        }
    }

    [Fact]
    public void Nome_do_mundo_novo_e_conferido()
    {
        f.Mundo();
        var ilha = f.Mundo("Ilha perdida");
        f.Copiar();
        Directory.Delete(ilha, true);
        var usados = Restauracao.NomesUsados(f.Saves, f.Ajustes);
        foreach (var ruim in new[] { "", ".", "..", "a/b", "a\\b", "../fora", "C:mundo", "o quê?", "fim.", "CON", "nul.txt", "a\tb", new string('a', 101), "consolidado" })
            Assert.NotNull(Restauracao.ProblemaNoNome(ruim, usados));
        foreach (var bom in new[] { "Consolidado 2", "Mundo do João (teste)", "v1.21 - redstone", "世界", new string('a', 100) })
            Assert.Null(Restauracao.ProblemaNoNome(bom, usados));
        // As cópias de um mundo que saiu do jogo não podem se misturar às de um novo
        Assert.NotNull(Restauracao.ProblemaNoNome("Ilha Perdida", usados));

        var data = new DateTime(2026, 12, 25, 18, 31, 0);
        var sugestao = Restauracao.SugerirNome("Consolidado", data, usados);
        Assert.Equal("Consolidado (cópia de 2026-12-25 18-31)", sugestao);
        usados.Add(sugestao);
        Assert.Equal(sugestao + " 2", Restauracao.SugerirNome("Consolidado", data, usados));
        Assert.Null(Restauracao.ProblemaNoNome(Restauracao.SugerirNome(new string('m', 200), data, usados), usados));
    }

    [Fact]
    public void Copia_estragada_nao_toca_no_mundo()
    {
        var mundo = f.Mundo();
        f.Copiar();
        var arquivo = f.Copias()[0].Arquivo;
        Fabrica.Jogar(mundo, 9);
        var antes = Fabrica.Foto(mundo);
        var bytes = File.ReadAllBytes(arquivo);
        bytes[bytes.Length / 3] ^= 1;
        File.WriteAllBytes(arquivo, bytes);
        Assert.Throws<Falha>(() => { r.Restaurar(arquivo, f.Ajustes); });
        Assert.Equal(antes, Fabrica.Foto(mundo));
        Assert.Empty(Directory.GetFileSystemEntries(Trabalho));
    }

    [Fact]
    public void Com_o_jogo_aberto_recusa()
    {
        var mundo = f.Mundo();
        f.Copiar();
        var antes = Fabrica.Foto(mundo);
        Assert.Throws<Falha>(() => { new Restauracao(() => true).Restaurar(f.Copias()[0].Arquivo, f.Ajustes); });
        // Aberto só depois da extração: também desiste sem tocar no mundo
        var vezes = 0;
        Assert.Throws<Falha>(() => { new Restauracao(() => ++vezes > 1).Restaurar(f.Copias()[0].Arquivo, f.Ajustes); });
        Assert.Equal(antes, Fabrica.Foto(mundo));
    }

    [Fact]
    public void Queda_de_luz_no_meio_da_troca_devolve_o_mundo()
    {
        var mundo = f.Mundo();
        var antes = Fabrica.Foto(mundo);
        var guardado = Path.Combine(Trabalho, "Consolidado_antes_x");
        var preparo = Path.Combine(Trabalho, "preparando_x");
        Directory.CreateDirectory(preparo);
        Directory.Move(mundo, guardado);   // parou exatamente aqui
        File.WriteAllText(Path.Combine(Trabalho, "em_andamento.json"), JsonSerializer.Serialize(new { mundo, guardado, preparo }));
        Assert.Equal(["Consolidado"], Restauracao.DesfazerPendencias(f.Ajustes));
        Assert.Equal(antes, Fabrica.Foto(mundo));
        Assert.Empty(Directory.GetFileSystemEntries(Trabalho));
    }

    [Fact]
    public void Extracao_que_parou_no_meio_sai_depois_de_um_dia()
    {
        f.Mundo();
        string Criar(string nome) { var p = Path.Combine(Trabalho, nome); Directory.CreateDirectory(p); File.WriteAllText(Path.Combine(p, "x"), "x"); return p; }
        var velha = Criar($"preparando_{DateTime.Now.AddDays(-2):yyyy-MM-dd_HH-mm-ss-fff}");
        string[] ficam = [Criar($"preparando_{DateTime.Now:yyyy-MM-dd_HH-mm-ss-fff}"), Criar("preparando_outra coisa"), Criar("Consolidado_antes_2026-01-01_10-00-00-000")];
        Assert.Empty(Restauracao.DesfazerPendencias(f.Ajustes));
        Assert.False(Directory.Exists(velha));
        Assert.All(ficam, p => Assert.True(File.Exists(Path.Combine(p, "x"))));   // o mundo guardado nunca é apagado
    }

    [Fact]
    public void Anotacao_ilegivel_nao_apaga_nada()
    {
        f.Mundo();
        Directory.CreateDirectory(Path.Combine(Trabalho, "Consolidado_antes_x"));
        File.WriteAllText(Path.Combine(Trabalho, "em_andamento.json"), "{ cortado");
        Assert.Throws<Falha>(() => { Restauracao.DesfazerPendencias(f.Ajustes); });
        Assert.True(Directory.Exists(Path.Combine(Trabalho, "Consolidado_antes_x")));
    }

    [Fact]
    public void Nao_grava_fora_das_pastas_de_mundos()
    {
        f.Mundo();
        f.Copiar();
        f.Ajustes.Fontes = [new Fonte { Nome = "x", Caminho = f.Raiz, Ativa = true }];
        Assert.Throws<Falha>(() => { r.Restaurar(f.Copias()[0].Arquivo, f.Ajustes); });
    }
}
