using Estrato.Core;
using Xunit;

namespace Estrato.Testes;

/// <summary>O que cada cópia conta sobre o jogo, e o aviso quando o mundo já não é o que era.</summary>
public sealed class TestesDoMomento : IDisposable
{
    readonly Fabrica f = new();
    public void Dispose() => f.Dispose();

    /// <summary>Faz uma cópia e muda a data dela para N dias atrás.</summary>
    Resultado CopiarHa(int dias, string mundo = "Consolidado")
    {
        var r = f.Copiar().Single(r => r.Mundo.Nome == mundo);
        Assert.Equal(Situacao.Copiou, r.Situacao);
        Fabrica.Envelhecer(f.Copias(mundo).First(c => c.Data.Date == DateTime.Today && !c.Fixada), DateTime.Today.AddDays(-dias));
        return r;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_copia_guarda_ate_onde_a_pessoa_chegou(bool pastasNovas)
    {
        var mundo = f.Mundo();
        Directory.Delete(Path.Combine(mundo, "stats"), true);
        Fabrica.Progresso(mundo, 87, 2, ["story/mine_diamond"], "eu", pastasNovas);
        Fabrica.Progresso(mundo, 3, 9, ["story/iron_tools", "adventure/trade"], "visita", pastasNovas);   // vale quem jogou mais
        CopiarHa(1);
        Fabrica.Progresso(mundo, 90.5, 3, ["story/mine_diamond", "story/enter_the_nether", "husbandry/plant_seed"], "eu", pastasNovas);

        var antes = f.Copias()[0].Momento!;
        Assert.Equal(("eu", 87.0, 2L), (antes.Jogador, antes.Horas, antes.Mortes));
        Assert.Equal(["story/mine_diamond"], antes.Conquistas!);   // receitas, abas e conquistas de mods ficam de fora
        var passou = Mundos.LerFicha(mundo).Momento!.Desde(antes)!;
        Assert.Equal("3 h 30 min, 2 conquistas, 1 morte", passou.Curta);
        Assert.Equal("3 h 30 min de jogo e 2 conquistas", passou.Perda);
        Assert.Equal("entrou no Nether e teve mais 1 conquista", passou.Feitos);
        Assert.Contains("Desde a anterior: 3 h 30 min de jogo, 2 conquistas e 1 morte.", f.Copiar()[0].Texto);
    }

    [Theory]
    [InlineData(0.01, "", "0 min")]
    [InlineData(0.7, "42 min de jogo", "42 min")]
    [InlineData(2, "2 h de jogo", "2 h")]
    [InlineData(150.25, "150 h 15 min de jogo", "150 h 15 min")]
    public void O_tempo_fica_em_palavras(double horas, string curta, string tempo)
    {
        var p = new Momento("a", (long)Math.Round(horas * 72000), 0, null).Desde(new("a", 0, 0, null))!;
        Assert.Equal((curta, tempo), (p.Curta, p.Tempo));
    }

    [Fact]
    public void Sem_como_comparar_nao_inventa_nada()
    {
        static Momento M(string quem, long ticks) => new(quem, ticks, 0, null);
        Assert.Null(M("a", 10).Desde(null));
        Assert.Null(M("a", 10).Desde(M("b", 5)));    // outra pessoa
        Assert.Null(M("a", 10).Desde(M("a", 20)));   // o mundo voltou no tempo

        // Estatísticas que não abrem não impedem a cópia nem a lista
        var mundo = f.Mundo();
        File.WriteAllText(Path.Combine(mundo, "stats", "a.json"), "{\"stats\":[1,");
        Assert.Equal(Situacao.Copiou, f.Copiar()[0].Situacao);
        Assert.True(f.Copias()[0].Boa);
        Assert.Null(f.Copias()[0].Momento);
        Assert.Null(Mundos.LerFicha(mundo).HorasJogadas);
        // Conquistas estragadas não escondem o tempo de jogo
        Fabrica.Progresso(mundo, 5, conquistas: []);
        File.WriteAllText(Path.Combine(mundo, "advancements", "a.json"), "nada");
        Assert.Equal(5.0, Mundos.LerFicha(mundo).Momento!.Horas);
        Assert.Null(Mundos.LerFicha(mundo).Momento!.Conquistas);
    }

    // ---------- O mundo encolheu ou foi trocado ----------

    static void ApagarRegioes(string mundo, params int[] quais) { foreach (var r in quais) File.Delete(Path.Combine(mundo, "region", $"r.{r}.-1.mca")); }

    [Fact]
    public void Terreno_que_some_fixa_a_ultima_copia_boa()
    {
        var mundo = f.Mundo(regioes: 4);
        CopiarHa(1);
        ApagarRegioes(mundo, 2, 3);
        var aviso = f.Copiar()[0].Aviso;
        Assert.Contains("O terreno encolheu", aviso);
        Assert.Contains("Fixei a última cópia boa", aviso);
        var velha = f.Copias()[1];
        Assert.True(velha.Fixada);
        Assert.Equal("Última cópia boa antes de o terreno encolher", velha.Nota);

        // Avisa uma vez só: a cópia seguinte já compara com o mundo menor
        Fabrica.Jogar(mundo, 5);
        Assert.Equal("", f.Copiar()[0].Aviso);
        Assert.True(f.Copias().Last().Fixada);
    }

    [Fact]
    public void A_copia_boa_do_mesmo_dia_nao_da_lugar_a_do_mundo_que_encolheu()
    {
        var mundo = f.Mundo(regioes: 4);
        f.Copiar();
        ApagarRegioes(mundo, 1, 2, 3);
        f.Copiar();
        Assert.Equal(2, f.Copias().Count);
        Assert.Single(f.Copias(), c => c.Fixada);
    }

    [Fact]
    public void Outro_mundo_na_mesma_pasta_nao_apaga_as_copias_do_antigo()
    {
        var mundo = f.Mundo();
        Fabrica.Level(mundo, "Consolidado", "1.21.11", 4671, semente: 111);
        CopiarHa(9);
        Directory.Delete(mundo, true);
        f.Mundo(regioes: 6);   // maior que o antigo: só a semente mostra a diferença
        Fabrica.Level(mundo, "Consolidado", "1.21.11", 4671, semente: 222);
        Assert.Contains("outro mundo", CopiarHa(8).Aviso);
        for (var dia = 7; dia >= 1; dia--) { Fabrica.Jogar(mundo, 100 + dia); Assert.Equal("", CopiarHa(dia).Aviso); }
        Assert.Equal("Última cópia do mundo que ficava nesta pasta", f.Copias().Single(c => c.Fixada).Nota);
    }

    [Fact]
    public void Crescer_ou_voltar_no_tempo_nao_assusta()
    {
        var mundo = f.Mundo(regioes: 1);
        Fabrica.Level(mundo, "Consolidado", "1.21.11", 4671, semente: 7);
        CopiarHa(2);
        foreach (var i in new[] { 1, 2, 3 }) File.WriteAllBytes(Path.Combine(mundo, "region", $"r.{i}.-1.mca"), Fabrica.Regiao(i, 1500));
        Assert.Equal("", CopiarHa(1).Aviso);

        new Restauracao(() => false).Restaurar(f.Copias()[1].Arquivo, f.Ajustes);   // volta para o mundo menor
        Fabrica.Jogar(mundo, 9);
        Assert.Equal("", f.Copiar()[0].Aviso);
        Assert.DoesNotContain(f.Copias(), c => c.Fixada);
    }

    [Fact]
    public void Level_zerado_nunca_e_pulado_por_a_sessao_ser_curta()
    {
        var mundo = f.Mundo();
        CopiarHa(1);
        File.WriteAllBytes(Path.Combine(mundo, "level.dat"), new byte[2000]);
        var r = f.Copiar(Motivo.Fechamento, 2, "s")[0];
        Assert.Equal(Situacao.Copiou, r.Situacao);
        Assert.Contains("level.dat", r.Aviso);
        Assert.True(f.Copias()[1].Fixada);
    }
}
