using Estrato.Core;
using Xunit;

namespace Estrato.Testes;

/// <summary>O que o ícone ao lado do relógio diz em cada situação.</summary>
public sealed class TestesDoPanorama : IDisposable
{
    static readonly DateTime Dia = new(2026, 12, 20, 19, 30, 0);
    readonly Fabrica f = new();
    public void Dispose() => f.Dispose();

    static Copia Copia(DateTime? data = null, bool suspeita = false) =>
        new() { Arquivo = "x.zip", Data = data ?? Dia, Manifesto = new() { suspeita = suspeita } };

    static ItemDaLista Item(string nome, Protecoes p = Protecoes.Protegido, params Copia[] copias) =>
        new(nome, "/saves/" + nome, p, new() { Titulo = nome }, [.. copias], p is not (Protecoes.Apagado or Protecoes.Quebrado));

    static Panorama Ver(ItemDaLista[] itens, Estado estado = Estado.Vigiando, bool ligado = true, string[]? falhas = null, bool nuvem = false,
        Ajustes? ajustes = null, Panorama? anterior = null) =>
        Panorama.De(ajustes ?? new Ajustes { DestinoExtra = "/nuvem" }, itens, ligado, estado, falhas ?? [], nuvem, anterior);

    [Fact]
    public void Tudo_guardado_mesmo_dias_depois_e_com_mundos_que_nao_contam()
    {
        var p = Ver([Item("A", copias: Copia()), Item("Fora", Protecoes.Fora, Copia(suspeita: true)), Item("Foi", Protecoes.Apagado, Copia(Dia.AddDays(9)))],
            falhas: ["/saves/Fora", "/saves/Foi"]);
        Assert.True(p.TudoGuardado);
        Assert.Equal(Dia, p.Ultima);
        Assert.StartsWith("Estrato: tudo guardado. Última cópia: 20 de dezembro", SinalDaBandeja.Texto(p));
        Assert.Equal("Estrato: nenhum mundo para guardar ainda.", SinalDaBandeja.Texto(Ver([])));
    }

    [Fact]
    public void Jogo_aberto_nao_e_falta_mas_nao_esconde_um_problema()
    {
        var p = Ver([Item("A", copias: Copia()), Item("Novo", Protecoes.SemCopia)], Estado.Jogando);
        Assert.True(p.TudoGuardado);
        Assert.Equal("Estrato: jogo aberto. A cópia vem quando você fechar.", SinalDaBandeja.Texto(p));
        Assert.False(Ver([Item("A", copias: Copia())], Estado.Jogando, ligado: false).TudoGuardado);
    }

    [Fact]
    public void Queda_de_luz_nao_prende_o_dourado_e_a_copia_diz_que_esta_guardando()
    {
        var suspeita = Copia(suspeita: true);
        var precaucao = suspeita with { Manifesto = suspeita.Manifesto with { motivo = "inicializacao" } };
        Assert.True(Ver([Item("A", copias: precaucao)]).TudoGuardado);
        Assert.False(Ver([Item("A", copias: precaucao with { Estragada = "x" })]).TudoGuardado);
        // Depois da queda, o mundo apareceu mesmo com dano: isso é uma falta
        Assert.False(Ver([Item("A", copias: precaucao with { Manifesto = precaucao.Manifesto with { suspeita_por = Manifesto.PorDano } })]).TudoGuardado);
        Assert.True(Ver([Item("A", copias: precaucao with { Manifesto = precaucao.Manifesto with { suspeita_por = Manifesto.PorInterrupcao } })]).TudoGuardado);
        var jogando = Ver([Item("A", copias: Copia())], Estado.Jogando);
        Assert.Equal("Estrato: guardando o que você jogou.", SinalDaBandeja.Texto(Ver([Item("A", copias: Copia())], Estado.Copiando, anterior: jogando)));
    }

    [Fact]
    public void Cada_falta_tem_o_seu_texto()
    {
        var bom = Item("A", copias: Copia());
        void Falta(string texto, Panorama p) => Assert.Equal([texto], p.Faltas);
        Falta("O disco das cópias está desligado.", Ver([Item("A", Protecoes.SemDisco)], falhas: [""], ligado: false));
        Falta("O disco das cópias está desligado.", Ver([Item("A", Protecoes.SemDisco)]));
        Falta("A cópia automática está desligada.", Ver([bom], Estado.TentandoDeNovo, ajustes: new() { CopiaAutomatica = false }));
        Falta("Novo ainda não tem cópia.", Ver([bom, Item("Novo", Protecoes.SemCopia)]));
        Falta("Q perdeu o arquivo principal.", Ver([bom, Item("Q", Protecoes.Quebrado, Copia())]));
        Falta("A última cópia de A tem um problema.", Ver([Item("A", copias: [Copia(suspeita: true), Copia()])]));
        Falta("A última cópia de A não foi feita.", Ver([bom], Estado.TentandoDeNovo, falhas: ["/saves/A"]));
        Falta("A última cópia não foi feita.", Ver([bom], falhas: [""]));
        Falta("A última tentativa não deu certo. Vou tentar de novo.", Ver([bom], Estado.TentandoDeNovo));
        Falta("Feche o launcher para guardar o que você jogou.", Ver([bom], Estado.EsperandoLauncher));
        Falta("A nuvem está sem a cópia mais nova.", Ver([bom], Estado.TentandoDeNovo, nuvem: true));
        Assert.True(Ver([bom], nuvem: true, ajustes: new()).TudoGuardado);   // a nuvem foi desligada depois da falha
    }

    [Theory]
    [InlineData(Estado.EsperandoArquivos)]
    [InlineData(Estado.Copiando)]
    public void Durante_a_copia_o_icone_nao_pisca(Estado estado)
    {
        var bom = Item("A", copias: Copia());
        var antes = Ver([bom], Estado.EsperandoLauncher);
        Assert.Equal(antes with { Jogando = false, Guardando = true }, Ver([bom], estado, anterior: antes));
        Assert.False(Ver([bom], estado, ligado: false, anterior: Ver([bom])).TudoGuardado);
        Assert.False(Ver([bom], estado, anterior: Ver([bom]), ajustes: new() { CopiaAutomatica = false }).TudoGuardado);   // a vigia parou neste estado
        Assert.True(Ver([bom], estado).TudoGuardado);
    }

    [Fact]
    public void O_mais_grave_vem_primeiro_e_o_texto_cabe_na_dica()
    {
        var longo = new string('N', 200);
        var p = Ver([Item(longo, Protecoes.SemCopia), Item("Q", Protecoes.Quebrado), Item(longo + "2", copias: Copia(suspeita: true))], Estado.EsperandoLauncher, nuvem: true);
        Assert.Equal(5, p.Faltas.Count);
        Assert.StartsWith("Q perdeu", p.Faltas[0]);
        Assert.Equal("Estrato: falta algo. Q perdeu o arquivo principal. E mais 4 avisos.", SinalDaBandeja.Texto(p));
        foreach (var falta in p.Faltas.Append(longo))
            Assert.InRange(SinalDaBandeja.Texto(p with { Faltas = [falta, .. p.Faltas] }).Length, 1, SinalDaBandeja.MaximoDoTexto);
    }

    [Fact]
    public async Task O_sinal_acompanha_o_programa_e_so_rele_quando_algo_muda()
    {
        var central = new Central(Path.Combine(f.Raiz, "dados"));
        var vistos = new List<(bool Falta, string Texto)>();
        var sinal = new SinalDaBandeja(central, (falta, texto) => vistos.Add((falta, texto)));
        sinal.Olhar(true);
        Assert.Equal((false, "Estrato"), vistos.Single());   // antes de configurar, nada a dizer

        f.Mundo();
        f.Ajustes.Configurado = true;
        central.Salvar(f.Ajustes);
        sinal.Olhar(true);
        Assert.Equal((true, "Estrato: falta algo. Consolidado ainda não tem cópia."), vistos.Last());
        await central.Copiar(Motivo.Manual);
        sinal.Olhar(false);
        Assert.Equal(2, vistos.Count);   // sem aviso de mudança, não relê o disco
        sinal.Olhar(true);
        Assert.False(vistos.Last().Falta);
        Assert.StartsWith("Estrato: tudo guardado. Última cópia: hoje às", vistos.Last().Texto);
        sinal.Olhar(true);
        Assert.Equal(3, vistos.Count);

        // Não conseguir olhar não é o mesmo que estar tudo guardado
        var estragados = f.Ajustes.Clonar();
        estragados.Fontes[0].Caminho = null!;
        central.Salvar(estragados);
        sinal.Olhar(true);
        Assert.Equal((true, "Estrato: falta algo. Não consegui verificar as cópias. Abra o Estrato."), vistos.Last());
        central.Salvar(f.Ajustes);
        sinal.Olhar(true);
        Assert.False(vistos.Last().Falta);
    }
}
