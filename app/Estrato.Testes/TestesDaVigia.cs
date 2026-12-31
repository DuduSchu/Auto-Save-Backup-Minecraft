using Estrato.Core;
using Xunit;

namespace Estrato.Testes;

public sealed class TestesDaVigia : IDisposable
{
    readonly Fabrica f = new();
    readonly Relogio relogio = new();
    readonly Sonda sonda = new();
    readonly List<(Motivo Motivo, double Minutos, string Sessao)> pedidos = [];
    Func<List<Resultado>> resposta = () => [];
    string retrato = "a";
    public void Dispose() => f.Dispose();

    sealed class Sonda : ISonda
    {
        public bool Jogo, Launcher;
        public bool JogoAberto() => Jogo;
        public bool LauncherAberto(Ajustes ajustes) => Launcher;
    }

    sealed class Relogio : TimeProvider
    {
        DateTimeOffset _agora = new(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => _agora;
        public override long GetTimestamp() => _agora.Ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public void Andar(double segundos) => _agora = _agora.AddSeconds(segundos);
    }

    Vigia Nova() => new(sonda, () => f.Ajustes, (m, min, s) => { pedidos.Add((m, min, s)); return resposta(); }, f.Raiz, relogio, _ => retrato);

    void Passar(Vigia v, double segundos)
    {
        for (var s = 0.0; s < segundos; s += 5) { relogio.Andar(5); v.Passo(); }
    }

    [Fact]
    public void Copia_so_depois_que_jogo_e_launcher_fecham()
    {
        var v = Nova();
        Passar(v, 30);                       // confere uma vez ao ligar
        Assert.Equal((Motivo.Fechamento, -1.0, ""), Assert.Single(pedidos));
        pedidos.Clear();

        (sonda.Jogo, sonda.Launcher) = (true, true);
        Passar(v, 40 * 60);
        Assert.Equal(Estado.Jogando, v.Estado);
        sonda.Jogo = false;
        Passar(v, 600);
        Assert.Equal(Estado.EsperandoLauncher, v.Estado);
        Assert.Empty(pedidos);
        sonda.Launcher = false;
        Passar(v, 30);
        var p = Assert.Single(pedidos);
        Assert.Equal(Motivo.Fechamento, p.Motivo);
        Assert.InRange(p.Minutos, 39, 41);   // o tempo só com o launcher não conta
        Assert.Equal(Estado.Vigiando, v.Estado);
        Assert.False(File.Exists(Path.Combine(f.Raiz, "sessao.json")));
        Passar(v, 300);
        Assert.Single(pedidos);
    }

    [Fact]
    public void Sabe_quando_o_jogo_abriu_so_se_viu_abrir()
    {
        sonda.Jogo = true;
        var v = Nova();
        Passar(v, 60);
        Assert.Null(v.AbriuEm);              // já estava aberto
        sonda.Jogo = false; Passar(v, 60);
        sonda.Jogo = true; Passar(v, 5);
        var abriu = Assert.NotNull(v.AbriuEm);
        Passar(v, 600);
        Assert.Equal(abriu, v.AbriuEm);
        sonda.Jogo = false; Passar(v, 5);
        Assert.Null(v.AbriuEm);
        sonda.Jogo = true; Passar(v, 5);
        v.Descansar();                       // desligou a cópia automática com o jogo aberto
        Assert.Null(v.AbriuEm);
    }

    [Fact]
    public void O_disco_que_voltou_nao_espera_a_pausa_longa()
    {
        resposta = () => throw new Falha("O disco não está disponível.", TipoDeFalha.Configuracao);
        var v = Nova();
        Passar(v, 5 * 60);
        Assert.Equal(3, pedidos.Count);
        resposta = () => [];
        v.DiscoVoltou();
        Passar(v, 30);
        Assert.Equal(4, pedidos.Count);
    }

    [Fact]
    public void Nao_espera_o_launcher_se_a_pessoa_pedir()
    {
        var v = Nova();
        Passar(v, 30); pedidos.Clear();
        (sonda.Jogo, sonda.Launcher) = (true, true); Passar(v, 60);
        sonda.Jogo = false; Passar(v, 60);
        v.IgnorarLauncher = true; Passar(v, 30);
        Assert.Single(pedidos);
    }

    [Fact]
    public void Espera_os_arquivos_pararem()
    {
        var v = Nova();
        for (var i = 0; i < 20; i++) { retrato = i.ToString(); Passar(v, 5); }
        Assert.Empty(pedidos);
        Passar(v, 20);
        Assert.Single(pedidos);
    }

    [Fact]
    public void Queda_de_luz_com_o_jogo_aberto_vira_copia_de_inicializacao()
    {
        var v = Nova();
        sonda.Jogo = true; Passar(v, 60);
        sonda.Jogo = false;                  // o PC desligou: outra vigia começa do zero
        pedidos.Clear();
        Passar(Nova(), 30);
        Assert.Equal(Motivo.Inicializacao, Assert.Single(pedidos).Motivo);
    }

    [Fact]
    public void Desligar_o_pc_antes_da_copia_e_uma_copia_normal()
    {
        var v = Nova();
        Passar(v, 30);
        (sonda.Jogo, sonda.Launcher) = (true, true); Passar(v, 1200);
        sonda.Jogo = false; Passar(v, 10);
        sonda.Launcher = false;
        pedidos.Clear();
        Passar(Nova(), 30);
        var p = Assert.Single(pedidos);
        Assert.Equal(Motivo.Fechamento, p.Motivo);
        Assert.InRange(p.Minutos, 19, 21);
    }

    [Fact]
    public void Disco_desconectado_tenta_ate_conseguir()
    {
        resposta = () => throw new Falha("O disco não está disponível.", TipoDeFalha.Configuracao);
        var v = Nova();
        Passar(v, 3 * 60 + 60);
        Assert.Equal(3, pedidos.Count);
        Assert.Equal(Estado.TentandoDeNovo, v.Estado);
        Passar(v, 20 * 60);
        Assert.Equal(3, pedidos.Count);      // agora espera 30 minutos
        resposta = () => [];
        Passar(v, 15 * 60);
        Assert.Equal(4, pedidos.Count);
        Assert.Equal(Estado.Vigiando, v.Estado);
    }

    [Fact]
    public void Erro_inesperado_nao_derruba_a_vigia()
    {
        resposta = () => throw new InvalidOperationException("surpresa");
        var v = Nova();
        Passar(v, 60);
        resposta = () => [];
        Passar(v, 180);
        Assert.Equal(Estado.Vigiando, v.Estado);
    }

    [Fact]
    public void Cancelar_nao_recomeca_sozinha_e_soma_para_a_proxima()
    {
        var v = Nova();
        Passar(v, 30);
        sonda.Jogo = true; Passar(v, 1200);
        sonda.Jogo = false;
        resposta = () => throw new OperationCanceledException();
        pedidos.Clear();
        Passar(v, 600);
        Assert.Single(pedidos);
        Assert.Equal(Estado.Vigiando, v.Estado);
        resposta = () => [];
        sonda.Jogo = true; Passar(v, 600);
        sonda.Jogo = false; Passar(v, 60);
        Assert.InRange(pedidos[^1].Minutos, 29, 31);
    }

    [Fact]
    public void Diario_nao_repete_a_mesma_tentativa()
    {
        var d = new Diario(Path.Combine(f.Raiz, "diario.log"));
        for (var i = 0; i < 5; i++) d.Anotar(Diario.Tipo.Erro, "O disco E: não está disponível.");
        d.Anotar(Diario.Tipo.Copia, "pronto");
        Assert.Equal(2, d.Ler().Count);
    }

    [Fact]
    public void Queda_de_luz_chega_a_quem_se_liga_depois_de_criar_a_vigia()
    {
        var v = Nova();
        sonda.Jogo = true; Passar(v, 60);
        sonda.Jogo = false;
        var outra = Nova();
        var ditos = new List<string>();
        outra.Avisou += ditos.Add;
        Passar(outra, 10);
        Assert.Single(ditos, t => t.StartsWith("A última sessão terminou sem o jogo fechar direito."));
    }

    [Fact]
    public void Diario_nao_perde_a_linha_que_vem_depois_de_uma_cortada()
    {
        var arquivo = Path.Combine(f.Raiz, "diario.log");
        File.WriteAllText(arquivo, "{\"Quan");   // faltou luz no meio da gravação
        var d = new Diario(arquivo);
        d.Anotar(Diario.Tipo.Copia, "um");
        d.Anotar(Diario.Tipo.Info, "dois");
        Assert.Equal(["dois", "um"], d.Ler().Select(l => l.Texto));
        Assert.Equal(3, File.ReadAllLines(arquivo).Length);
    }

    [Fact]
    public void Sem_a_pasta_das_copias_a_trava_diz_a_verdade()
    {
        var falha = Assert.Throws<Falha>(() => Trava.Pegar(Path.Combine(f.Raiz, "sumiu")));
        Assert.StartsWith("Não achei a pasta das cópias", falha.Message);
        Assert.NotEqual(TipoDeFalha.EmUso, falha.Tipo);
        using var trava = Trava.Pegar(f.Raiz);
        Assert.Equal(TipoDeFalha.EmUso, Assert.Throws<Falha>(() => Trava.Pegar(f.Raiz)).Tipo);
    }

    [Fact]
    public void Diario_ignora_linha_cortada()
    {
        var arquivo = Path.Combine(f.Raiz, "diario.log");
        var d = new Diario(arquivo);
        d.Anotar(Diario.Tipo.Copia, "um");
        File.AppendAllText(arquivo, "{\"Quan\n");
        d.Anotar(Diario.Tipo.Info, "dois");
        Assert.Equal(["dois", "um"], d.Ler().Select(l => l.Texto));
    }
}
