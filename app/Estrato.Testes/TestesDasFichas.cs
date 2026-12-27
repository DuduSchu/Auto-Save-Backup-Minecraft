using Estrato.Core;
using Xunit;

namespace Estrato.Testes;

/// <summary>As anotações que ficam junto das cópias, quando não podem ser lidas ou estão estragadas.</summary>
public sealed class TestesDasFichas : IDisposable
{
    readonly Fabrica f = new();
    readonly string mundo;
    string Pasta => Path.Combine(f.Destino, "Consolidado");

    public TestesDasFichas() { mundo = f.Mundo(); f.Copiar(); }
    public void Dispose() => f.Dispose();

    // Uma pasta no lugar do arquivo não pode ser lida como arquivo em nenhum sistema, nem por um administrador
    static void Bloquear(string arquivo)
    {
        if (File.Exists(arquivo)) File.Move(arquivo, arquivo + ".guardado");
        Directory.CreateDirectory(arquivo);
    }
    static void Soltar(string arquivo)
    {
        Directory.Delete(arquivo);
        if (File.Exists(arquivo + ".guardado")) File.Move(arquivo + ".guardado", arquivo);
    }

    void CopiaDeOntem() => Fabrica.Envelhecer(f.Copias()[0], DateTime.Now.AddDays(-1));

    [Theory]
    [InlineData("{ cortado")]
    [InlineData("")]
    [InlineData("[1]")]
    [InlineData("""{"origem":null}""")]
    [InlineData("null")]
    public void Origem_estragada_e_refeita_pelas_copias(string conteudo)
    {
        CopiaDeOntem();
        File.WriteAllText(Path.Combine(Pasta, "origem.json"), conteudo);
        Assert.Single(f.Copias());   // o histórico continua na tela
        Fabrica.Jogar(mundo, 4);
        Assert.Equal(Situacao.Copiou, f.Copiar()[0].Situacao);
        Assert.Equal(2, f.Copias().Count);
        Assert.Equal([Pasta], Directory.GetDirectories(f.Destino));
        Assert.Contains("Consolidado", File.ReadAllText(Path.Combine(Pasta, "origem.json")));
        Assert.Equal(conteudo, File.ReadAllText(Path.Combine(Pasta, "origem.json.ilegivel")));
    }

    [Fact]
    public void Origem_que_nao_responde_nao_divide_o_historico()
    {
        CopiaDeOntem();
        var origem = Path.Combine(Pasta, "origem.json");
        Bloquear(origem);
        Fabrica.Jogar(mundo, 4);
        Assert.Equal(Situacao.Copiou, f.Copiar()[0].Situacao);
        Assert.Equal([Pasta], Directory.GetDirectories(f.Destino));
        Soltar(origem);
        Assert.Equal(2, f.Copias().Count);
    }

    [Fact]
    public void Sem_resposta_e_sem_copias_legiveis_espera_em_vez_de_criar_outra_pasta()
    {
        File.WriteAllText(f.Copias()[0].Arquivo, "ilegível");
        Bloquear(Path.Combine(Pasta, "origem.json"));
        var r = f.Copiar()[0];
        Assert.Equal((Situacao.Falhou, false), (r.Situacao, r.EmUso));
        Assert.Equal([Pasta], Directory.GetDirectories(f.Destino));
    }

    [Fact]
    public void Origem_estragada_nao_adota_copia_de_outro_mundo()
    {
        var outro = f.Mundo("Outro");
        f.Ajustes.TirarDaProtecao(mundo);
        f.Copiar();
        var dele = f.Copias("Outro")[0].Arquivo;
        File.Delete(f.Copias()[0].Arquivo);
        File.Copy(dele, Path.Combine(Pasta, Path.GetFileName(dele)));
        File.WriteAllText(Path.Combine(Pasta, "origem.json"), "{");
        Assert.Equal(Path.Combine(f.Destino, "Outro"), Deposito.Procurar(f.Destino, outro)!.Pasta);
        Assert.Null(Deposito.Procurar(f.Destino, mundo));
    }

    [Fact]
    public void Marca_de_estragada_nao_se_perde_quando_a_ficha_nao_responde()
    {
        var (d, nome) = (Deposito.Procurar(f.Destino, mundo)!, f.Copias()[0].Nome);
        d.AnotarConferencia(nome, "estragou", DateTime.Now);
        var ficha = Path.Combine(Pasta, "conferencias.json");
        Bloquear(ficha);
        Assert.False(d.PodeLimpar);
        Assert.Throws<Falha>(() => d.AnotarConferencia(nome, "", DateTime.Now));
        Soltar(ficha);
        Assert.False(d.Copias()[0].Boa);
        Assert.True(d.PodeLimpar);
    }

    [Fact]
    public void Sem_saber_quais_estragaram_nada_e_apagado()
    {
        f.Ajustes.DiasGuardados = 1;
        CopiaDeOntem();
        Bloquear(Path.Combine(Pasta, "conferencias.json"));
        Fabrica.Jogar(mundo, 4);
        Assert.Equal(Situacao.Copiou, f.Copiar()[0].Situacao);
        Assert.Equal(2, f.Copias().Count);
    }

    [Fact]
    public void Nota_estragada_e_guardada_a_parte_e_a_nova_e_gravada()
    {
        var notas = Path.Combine(Pasta, "estrato.json");
        File.WriteAllText(notas, "{ \"antiga");
        Acervo.Marcar(f.Ajustes, mundo, f.Copias()[0], nota: "nova");
        Assert.Equal("nova", f.Copias()[0].Nota);
        Assert.Equal("{ \"antiga", File.ReadAllText(notas + ".ilegivel"));
    }

    [Fact]
    public void Espera_que_nao_responde_nao_impede_a_copia()
    {
        Bloquear(Path.Combine(Pasta, "espera.json"));
        Fabrica.Jogar(mundo, 4);
        Assert.Equal(Situacao.Copiou, f.Copiar(Motivo.Fechamento, minutos: 1, sessao: "x")[0].Situacao);
    }
}
