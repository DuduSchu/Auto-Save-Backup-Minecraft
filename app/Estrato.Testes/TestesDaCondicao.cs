using Estrato.Core;
using Xunit;

namespace Estrato.Testes;

/// <summary>Uma conta só de como cada cópia está, e o motivo da suspeita guardado dentro dela.</summary>
public sealed class TestesDaCondicao : IDisposable
{
    readonly Fabrica f = new();
    public void Dispose() => f.Dispose();

    static Copia C(bool suspeita = false, string motivo = "", string por = "", string problema = "", string estragada = "") => new()
        { Arquivo = "x.zip", Data = DateTime.Now, Problema = problema, Estragada = estragada, Manifesto = new() { suspeita = suspeita, motivo = motivo, suspeita_por = por } };

    [Fact]
    public void O_pior_vence_e_as_copias_antigas_continuam_valendo()
    {
        Assert.Equal(Condicao.Boa, C().Condicao);
        Assert.Equal(Condicao.Boa, C(motivo: "inicializacao").Condicao);
        Assert.Equal(Condicao.Danificada, C(true, "fechamento").Condicao);          // sem o campo novo
        Assert.Equal(Condicao.Interrompida, C(true, "inicializacao").Condicao);
        Assert.Equal(Condicao.Danificada, C(true, "inicializacao", Manifesto.PorDano).Condicao);
        Assert.Equal(Condicao.Estragada, C(true, estragada: "x").Condicao);
        Assert.Equal(Condicao.Ilegivel, C(true, estragada: "x", problema: "y").Condicao);
        Assert.All([C(problema: "y"), C(estragada: "x")], c => Assert.False(c.Legivel || c.Boa || c.Suspeita));
        Assert.All([C(true), C(true, "inicializacao")], c => Assert.True(c.Legivel && c.Suspeita && !c.Boa));
    }

    [Fact]
    public void A_copia_guarda_por_que_e_suspeita()
    {
        var mundo = f.Mundo();
        new Protecao(f.Ajustes).Copiar(Motivo.Inicializacao);
        Assert.Equal((Condicao.Interrompida, Manifesto.PorInterrupcao), (f.Copias()[0].Condicao, f.Copias()[0].Manifesto.suspeita_por));
        // Faltou luz e o arquivo principal ficou com dano: a cópia é de um mundo danificado, e o ícone precisa mostrar
        File.WriteAllText(Path.Combine(mundo, "level.dat"), "lixo");
        Thread.Sleep(1100);
        new Protecao(f.Ajustes).Copiar(Motivo.Inicializacao);
        Assert.Equal(Condicao.Danificada, f.Copias()[0].Condicao);
        Assert.False(Panorama.De(f.Ajustes, Acervo.Listar(f.Ajustes), true, Estado.Vigiando, [], false).TudoGuardado);
    }
}
