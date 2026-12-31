using Estrato.Core;
using Xunit;

namespace Estrato.Testes;

/// <summary>O botão "Deu ruim!": fixa a última cópia boa com o jogo aberto e oferece a volta quando ele fecha.</summary>
public sealed class TestesDoSocorro : IDisposable
{
    readonly Fabrica f = new();
    readonly Sonda sonda = new();
    string Dados => Path.Combine(f.Raiz, "dados");
    public void Dispose() => f.Dispose();

    sealed class Sonda : ISonda
    {
        public bool Jogo = true;
        public bool JogoAberto() => Jogo;
        public bool LauncherAberto(Ajustes ajustes) => false;
    }

    Central Central()
    {
        f.Ajustes.Configurado = true;
        f.Ajustes.Gravar(Path.Combine(Dados, "ajustes.json"));
        return new Central(Dados) { Sonda = sonda };
    }

    /// <summary>O jogo mantém o session.lock preso enquanto o mundo está aberto.</summary>
    static FileStream Entrar(string mundo) => new(Path.Combine(mundo, "session.lock"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);

    static void EntrouEm(string mundo, DateTime quando) => File.SetLastWriteTime(Path.Combine(mundo, "session.lock"), quando);

    [Fact]
    public async Task Fixa_agora_e_oferece_uma_vez_quando_o_jogo_fecha()
    {
        var (mundo, outro) = (f.Mundo(), f.Mundo("Testes"));
        f.Copiar();
        EntrouEm(outro, DateTime.Now.AddMinutes(5));   // o que está aberto vale mais que a data
        var central = Central();
        var ofertas = new List<Socorro>();
        central.Socorreu += ofertas.Add;
        var antes = Fabrica.Foto(mundo);
        using (Entrar(mundo))
        {
            Assert.Equal("Consolidado", (await central.DeuRuim()).Nome);
            await central.DeuRuim();   // clicar de novo não estraga nada
            central.OferecerSocorro();
        }
        Assert.Empty(ofertas);
        Assert.Equal(antes, Fabrica.Foto(mundo));
        var copia = Assert.Single(f.Copias());
        Assert.Equal((true, "Última cópia boa antes de dar ruim"), (copia.Fixada, copia.Nota));
        Assert.False(Assert.Single(f.Copias("Testes")).Fixada);

        sonda.Jogo = false;
        central.OferecerSocorro();
        central.OferecerSocorro();
        Assert.Equal((mundo, copia.Nome), (Assert.Single(ofertas).Mundo, ofertas[0].Copia));

        // A cópia da sessão ruim não tira a boa do lugar, mesmo com uma por dia
        Fabrica.Jogar(mundo, 9);
        await central.Copiar(Motivo.Fechamento, 60, "a");
        Assert.Contains(f.Copias(), c => c.Nome == copia.Nome && c.Fixada);
    }

    [Fact]
    public async Task O_pedido_sobrevive_a_uma_queda_de_luz()
    {
        var mundo = f.Mundo();
        f.Copiar();
        using (Entrar(mundo)) await Central().DeuRuim();
        sonda.Jogo = false;
        var ofertas = new List<Socorro>();
        foreach (var _ in new[] { 1, 2 })
        {
            var central = Central();   // o programa abriu de novo
            central.Socorreu += ofertas.Add;
            central.OferecerSocorro();
        }
        Assert.Single(ofertas);
    }

    [Fact]
    public async Task Um_pedido_em_cada_mundo_oferece_os_dois()
    {
        var (a, b) = (f.Mundo(), f.Mundo("Testes"));
        f.Copiar();
        var central = Central();
        using (Entrar(a)) await central.DeuRuim();
        using (Entrar(b)) await central.DeuRuim();
        sonda.Jogo = false;
        central = Central();   // os dois também sobrevivem a uma queda de luz
        var ofertas = new List<Socorro>();
        central.Socorreu += ofertas.Add;
        central.OferecerSocorro();
        central.OferecerSocorro();
        Assert.Equal([a, b], ofertas.Select(o => o.Mundo));
    }

    [Fact]
    public void Usa_a_ultima_boa_e_respeita_a_nota()
    {
        var mundo = f.Mundo();
        f.Copiar();
        var boa = Path.GetFileName(Fabrica.Envelhecer(f.Copias()[0], DateTime.Today.AddDays(-2)));
        Fabrica.Jogar(mundo, 3);
        f.Copiar(Motivo.Inicializacao);   // depois de uma queda de luz: suspeita
        var deposito = Deposito.Procurar(f.Destino, mundo)!;
        deposito.Anotar(boa, "antes da redstone");
        using (Entrar(mundo)) Assert.Equal(boa, Socorro.Fixar(f.Ajustes, null).Copia);
        Assert.Equal("antes da redstone", f.Copias().Single(c => c.Fixada).Nota);
    }

    [Fact]
    public async Task Sem_certeza_nao_fixa_a_copia_de_outro_mundo()
    {
        var mundo = f.Mundo();
        f.Copiar();
        EntrouEm(mundo, DateTime.Now.AddHours(-3));
        Assert.Contains("Não sei qual mundo", Assert.Throws<Falha>(() => { Socorro.Fixar(f.Ajustes, null); }).Message);
        Assert.Throws<Falha>(() => { Socorro.Fixar(f.Ajustes, DateTime.Now.AddHours(-1)); });

        // O mundo aberto é de um launcher que está desligado em Ajustes
        var pacote = Path.Combine(f.Raiz, "pacote", "saves");
        Directory.CreateDirectory(pacote);
        var cidade = Path.Combine(pacote, "Cidade");
        Directory.Move(f.Mundo("Cidade"), cidade);
        f.Ajustes.Fontes.Add(new Fonte { Nome = "CurseForge", Caminho = pacote });
        using (Entrar(cidade)) Assert.Contains("Cidade ainda não tem", Assert.Throws<Falha>(() => { Socorro.Fixar(f.Ajustes, DateTime.Now.AddHours(-9)); }).Message);
        Assert.False(f.Copias()[0].Fixada);

        // Já saiu para o menu, ou a versão não trava o mundo: vale o último em que entrou desde que o jogo abriu
        Directory.Delete(cidade, true);
        EntrouEm(mundo, DateTime.Now.AddMinutes(-20));
        Assert.Equal("Consolidado", Socorro.Fixar(f.Ajustes, DateTime.Now.AddHours(-1)).Nome);

        sonda.Jogo = false;
        await Assert.ThrowsAsync<Falha>(() => Central().DeuRuim());
    }
}
