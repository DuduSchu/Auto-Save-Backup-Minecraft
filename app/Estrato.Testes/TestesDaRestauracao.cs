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
    public void Abre_a_copia_como_outro_mundo()
    {
        var mundo = f.Mundo();
        f.Copiar();
        var antes = Fabrica.Foto(mundo);
        var nome = Restauracao.AbrirComoNovo(f.Copias()[0].Arquivo, f.Ajustes);
        var outro = Restauracao.AbrirComoNovo(f.Copias()[0].Arquivo, f.Ajustes);
        Assert.NotEqual(nome, outro);
        Assert.Equal(antes, Fabrica.Foto(mundo));
        Assert.Equal(antes, Fabrica.Foto(Path.Combine(f.Saves, nome)));
        Assert.Empty(Directory.GetDirectories(Trabalho));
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
