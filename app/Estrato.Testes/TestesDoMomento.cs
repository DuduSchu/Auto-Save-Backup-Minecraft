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
        Fabrica.Progresso(mundo, 3, 9, ["story/iron_tools", "adventure/trade"], "visita", pastasNovas);
        CopiarHa(1);
        Fabrica.Progresso(mundo, 90.5, 3, ["story/mine_diamond", "story/enter_the_nether", "husbandry/plant_seed"], "eu", pastasNovas);

        var antes = f.Copias()[0].Momento!;
        var eu = antes.Jogadores.Single(j => j.Id == "eu");
        Assert.Equal((87.0, 2L), (antes.Horas, eu.Mortes));   // as horas do mundo são as de quem jogou mais
        Assert.Equal(["story/mine_diamond"], eu.Conquistas!);   // receitas, abas e conquistas de mods ficam de fora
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
        var p = M("a", (long)Math.Round(horas * 72000)).Desde(M("a", 0))!;
        Assert.Equal((curta, tempo), (p.Curta, p.Tempo));
    }

    static Momento M(string quem, long ticks) => new([new(quem, ticks, 0, null)]);

    [Fact]
    public void Em_mundo_com_mais_gente_conta_quem_jogou_agora()
    {
        var mundo = f.Mundo();
        Fabrica.Progresso(mundo, 300, jogador: "amigo");
        Fabrica.Progresso(mundo, 10, jogador: "a", conquistas: []);
        f.Copiar();
        Fabrica.Progresso(mundo, 15, jogador: "a", conquistas: ["end/kill_dragon"]);
        var antes = f.Copias()[0].Momento;
        Assert.Equal("5 h, 1 conquista", Mundos.LerFicha(mundo).Momento!.Desde(antes)!.Curta);
        Fabrica.Progresso(mundo, 6, jogador: "conta nova");   // quem chegou depois conta do zero
        Assert.Equal("6 h de jogo", Mundos.LerFicha(mundo).Momento!.Desde(antes)!.Curta);
    }

    [Fact]
    public void Sem_como_comparar_nao_inventa_nada()
    {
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
        Fabrica.Progresso(mundo, 100_000_000_000);   // número absurdo, de arquivo estragado
        Assert.Null(Mundos.LerFicha(mundo).HorasJogadas);
        // Conquistas estragadas não escondem o tempo de jogo
        Fabrica.Progresso(mundo, 5, conquistas: []);
        File.WriteAllText(Path.Combine(mundo, "advancements", "a.json"), "nada");
        Assert.Equal(5.0, Mundos.LerFicha(mundo).Momento!.Horas);
        Assert.Null(Mundos.LerFicha(mundo).Momento!.Jogadores.Single().Conquistas);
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
        Assert.Contains("Fixei a cópia de", aviso);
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Voltar_no_tempo_e_apagar_o_mundo_guardado_nao_assusta(bool mundoApagado)
    {
        var mundo = f.Mundo(regioes: 1);
        CopiarHa(2);
        foreach (var i in new[] { 1, 2, 3 }) File.WriteAllBytes(Path.Combine(mundo, "region", $"r.{i}.-1.mca"), Fabrica.Regiao(i, 1500));
        CopiarHa(1);
        if (mundoApagado) Directory.Delete(mundo, true);
        new Restauracao(() => false).Restaurar(f.Copias()[1].Arquivo, f.Ajustes);
        Directory.Delete(Path.Combine(f.Raiz, "jogo", Restauracao.PastaDeTrabalho), true);   // para liberar espaço
        Fabrica.Jogar(mundo, 9);
        Assert.Equal("", f.Copiar()[0].Aviso);

        // Dali em diante, um sumiço de verdade volta a avisar
        Fabrica.Envelhecer(f.Copias()[0], DateTime.Now.AddMinutes(1));
        foreach (var i in new[] { 0 }) File.WriteAllBytes(Path.Combine(mundo, "region", $"r.{i}.-1.mca"), Fabrica.Regiao(i, 1500, c => c < 100));
        Assert.Contains("encolheu", f.Copiar()[0].Aviso);
    }

    // Estraga o fim do zip sem mudar tamanho nem data: a lista continua lendo os dados que já conhece
    static void Estragar(Copia c)
    {
        var data = File.GetLastWriteTimeUtc(c.Arquivo);
        using (var a = File.OpenWrite(c.Arquivo)) { a.Seek(-200, SeekOrigin.End); a.Write(new byte[200]); }
        File.SetLastWriteTimeUtc(c.Arquivo, data);
    }

    [Fact]
    public void Copia_que_nao_abre_na_comparacao_nao_vira_tudo_certo()
    {
        var mundo = f.Mundo(regioes: 4);
        CopiarHa(2);
        Fabrica.Jogar(mundo, 5);
        CopiarHa(1);
        ApagarRegioes(mundo, 2, 3);
        Estragar(f.Copias()[0]);
        Assert.Contains("O terreno encolheu", f.Copiar()[0].Aviso);   // compara com a anterior
        Assert.Equal(2, (DateTime.Today - f.Copias().Single(c => c.Fixada).Data.Date).Days);
    }

    [Fact]
    public void Sem_nenhuma_para_comparar_fixa_em_vez_de_apagar()
    {
        var mundo = f.Mundo(regioes: 4);
        f.Copiar();
        Estragar(f.Copias()[0]);
        ApagarRegioes(mundo, 2, 3);
        Assert.Contains("use Conferir", f.Copiar()[0].Aviso);
        Assert.Equal(2, f.Copias().Count);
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
