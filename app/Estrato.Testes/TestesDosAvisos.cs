using Estrato.Core;
using Xunit;

namespace Estrato.Testes;

/// <summary>Cada problema avisa uma vez, e o aviso sai quando o problema deixa de existir.</summary>
public sealed class TestesDosAvisos : IDisposable
{
    readonly Fabrica f = new();
    readonly List<string> avisos = [], resolvidos = [];
    readonly Avisos a;
    public void Dispose() => f.Dispose();

    public TestesDosAvisos()
    {
        a = new(new Diario(Path.Combine(f.Raiz, "diario.log")));
        a.Avisou += (titulo, texto, importante) => { if (importante) avisos.Add(titulo); };
        a.Resolveu += resolvidos.Add;
    }

    static Resultado R(string pasta, Situacao s = Situacao.Igual, string nuvem = "") => new(new Mundo(Path.GetFileName(pasta), pasta, ""), s, "texto") { FalhaExtra = nuvem };
    void Rodada(Motivo motivo, params Resultado[] r) => a.Terminou([.. r], motivo, true, f.Ajustes);

    [Fact]
    public void Falha_de_um_mundo_que_saiu_do_jogo_nao_fica_presa()
    {
        var (um, dois) = (f.Mundo("Um"), f.Mundo("Dois"));
        Rodada(Motivo.Fechamento, R(um, Situacao.Falhou), R(dois));
        Assert.Equal([um], a.Falhas);
        // Copiar só o outro mundo não diz nada sobre este
        a.Terminou([R(dois)], Motivo.Manual, false, f.Ajustes);
        Assert.Equal([um], a.Falhas);
        Rodada(Motivo.Fechamento, R(dois));
        Assert.Empty(a.Falhas);
        Assert.Equal([Avisos.SemCopia], resolvidos.Where(t => t == Avisos.SemCopia));
    }

    [Fact]
    public void Tirar_o_mundo_da_protecao_ja_fecha_o_aviso_dele()
    {
        var mundo = f.Mundo();
        Rodada(Motivo.Fechamento, R(mundo, Situacao.Falhou));
        a.Conferir(f.Ajustes);
        Assert.Equal([mundo], a.Falhas);   // uma mudança em outro ajuste não esconde a falha
        f.Ajustes.TirarDaProtecao(mundo);
        a.Conferir(f.Ajustes);
        Assert.Empty(a.Falhas);
        Assert.Contains(Avisos.SemCopia, resolvidos);
    }

    [Fact]
    public void Disco_do_jogo_desligado_nao_fecha_nenhuma_falha()
    {
        var mundo = f.Mundo();
        Rodada(Motivo.Fechamento, R(mundo, Situacao.Falhou));
        a.NaoTerminou(new Falha("sem disco"), Motivo.Fechamento);
        a.Responder(new Falha("sem disco"));
        Directory.Move(f.Saves, f.Saves + "x");
        Rodada(Motivo.Fechamento);
        a.Conferir(f.Ajustes);
        Assert.Equal(new[] { "", mundo }, a.Falhas.Order());
        Assert.Empty(resolvidos);
        // Com a pasta de volta e o mundo excluído de verdade, tudo se resolve
        Directory.Move(f.Saves + "x", f.Saves);
        Directory.Delete(mundo, true);
        Rodada(Motivo.Fechamento);
        Assert.Empty(a.Falhas);
        Assert.Contains(Avisos.SemCopia, resolvidos);
    }

    [Fact]
    public void Copiar_um_mundo_nao_fecha_a_resposta_sobre_todos()
    {
        var (um, dois) = (f.Mundo("Um"), f.Mundo("Dois"));
        a.Responder([R(um, Situacao.Falhou), R(dois)]);
        a.Terminou([R(dois)], Motivo.Manual, false, f.Ajustes);
        Assert.DoesNotContain(Avisos.AlgumSemCopia, resolvidos);
    }

    [Fact]
    public async Task O_programa_liga_a_copia_e_os_ajustes_aos_avisos()
    {
        var (um, dois) = (f.Mundo("Um"), f.Mundo("Dois"));
        f.Copiar();
        // Sem ler o endereço nem as cópias, não dá para saber de quem é a pasta: a cópia de Um falha
        var pasta = Path.Combine(f.Destino, "Um");
        File.WriteAllText(f.Copias("Um")[0].Arquivo, "lixo");
        File.Delete(Path.Combine(pasta, "origem.json"));
        Directory.CreateDirectory(Path.Combine(pasta, "origem.json"));
        f.Ajustes.Configurado = true;
        var dados = Path.Combine(f.Raiz, "dados");
        f.Ajustes.Gravar(Path.Combine(dados, "ajustes.json"));
        var central = new Central(dados);
        await central.Copiar(Motivo.Fechamento);
        Assert.Equal([um], central.Avisos.Falhas);
        await central.Copiar(Motivo.Manual, soEste: dois);
        Assert.Equal([um], central.Avisos.Falhas);
        central.Mudar(x => x.TirarDaProtecao(um));
        Assert.Empty(central.Avisos.Falhas);
    }

    [Fact]
    public void Deixar_de_usar_a_nuvem_fecha_o_aviso_dela()
    {
        var mundo = f.Mundo();
        f.Ajustes.DestinoExtra = Path.Combine(f.Raiz, "nuvem");
        for (var i = 0; i < 2; i++) Rodada(Motivo.Fechamento, R(mundo, nuvem: "sem espaço"));
        Assert.True(a.NuvemFalhando);
        a.Conferir(f.Ajustes);
        Assert.True(a.NuvemFalhando);
        f.Ajustes.DestinoExtra = "";
        a.Conferir(f.Ajustes);
        Assert.False(a.NuvemFalhando);
        Assert.Equal([Avisos.SemNuvem], resolvidos);
    }

    [Fact]
    public void Resposta_ruim_do_pedido_de_copiar_todos_sai_quando_a_copia_da_certo()
    {
        var mundo = f.Mundo();
        a.NaoTerminou(new Falha("sem disco"), Motivo.Manual);
        a.Responder(new Falha("sem disco"));
        Rodada(Motivo.Manual, R(mundo, Situacao.Falhou));
        a.Responder([R(mundo, Situacao.Falhou)]);
        Assert.Equal([Avisos.SemCopia, Avisos.AlgumSemCopia], avisos);
        Assert.Empty(resolvidos);
        Assert.Empty(a.Falhas);   // quem pediu já viu a resposta
        Rodada(Motivo.Fechamento, R(mundo));
        Assert.Equal(new HashSet<string> { Avisos.AlgumSemCopia, Avisos.SemCopia, Avisos.SemNuvem }, [.. resolvidos]);
        resolvidos.Clear();
        Rodada(Motivo.Fechamento, R(mundo));
        Assert.DoesNotContain(Avisos.SemCopia, resolvidos);   // uma vez só
    }
}
