using Estrato.Core;
using Xunit;

namespace Estrato.Testes;

/// <summary>Guardar todas as cópias do dia, sem estragar a regra de uma por dia.</summary>
public sealed class TestesDeGuardarTodas : IDisposable
{
    readonly Fabrica f = new();
    public void Dispose() => f.Dispose();

    static Copia Em(DateTime data, bool boa = true, bool fixada = false) =>
        new() { Arquivo = data.ToString(FormatoDaCopia.DataNoNome) + ".zip", Data = data, Fixada = fixada, Manifesto = new() { suspeita = !boa } };

    static DateTime Dia(int atras, int hora) => DateTime.Today.AddDays(-atras).AddHours(hora);
    static List<Copia> Fila(params Copia[] c) => [.. c.OrderByDescending(x => x.Nome, StringComparer.Ordinal)];
    static string[] Saem(List<Copia> c, int dias, int minimo) => [.. Limpeza.Escolher(c, c.First(x => !x.Fixada).Nome, dias, minimo).Select(x => $"{(DateTime.Today - x.Data.Date).Days}d{x.Data.Hour}h")];

    // Uma cópia feita agora, com a data trocada para o passado
    void Sessao(string mundo, int semente, DateTime quando)
    {
        Fabrica.Jogar(mundo, semente);
        Assert.Equal(Situacao.Copiou, f.Copiar()[0].Situacao);
        Fabrica.Envelhecer(f.Copias().First(c => c.Data > DateTime.Now.AddMinutes(-5)), quando);
    }

    [Fact]
    public void Ficam_as_ultimas_N_e_a_mais_antiga_sai_primeiro()
    {
        var copias = Fila(Em(Dia(0, 20)), Em(Dia(0, 15)), Em(Dia(0, 9)), Em(Dia(1, 21)), Em(Dia(1, 8)));
        Assert.Empty(Saem(copias, dias: 1, minimo: 5));
        Assert.Equal(["1d8h"], Saem(copias, dias: 1, minimo: 4));
        Assert.Equal(["0d9h", "1d21h", "1d8h"], Saem(copias, dias: 1, minimo: 2));
        Assert.Equal(["0d15h", "0d9h", "1d8h"], Saem(copias, dias: 5, minimo: 0));   // desligada: uma por dia, como sempre foi
    }

    [Fact]
    public void Um_dia_com_muitas_sessoes_nao_apaga_os_dias_anteriores()
    {
        var copias = Fila([.. Enumerable.Range(1, 12).Select(h => Em(Dia(0, h))), Em(Dia(1, 20)), Em(Dia(1, 10)), Em(Dia(2, 20)), Em(Dia(3, 20)), Em(Dia(4, 20)), Em(Dia(5, 20))]);
        Assert.Equal(["0d2h", "0d1h", "1d10h", "5d20h"], Saem(copias, dias: 5, minimo: 10));
    }

    [Fact]
    public void Suspeitas_e_fixadas_nao_ocupam_o_lugar_das_boas()
    {
        var copias = Fila(Em(Dia(0, 20)), Em(Dia(0, 18), boa: false), Em(Dia(0, 16), fixada: true), Em(Dia(0, 12)), Em(Dia(0, 9)));
        Assert.Equal(["0d9h"], Saem(copias, dias: 1, minimo: 2));
        Assert.Empty(Limpeza.Escolher(Fila(Em(Dia(0, 20), boa: false), Em(Dia(0, 9)), Em(Dia(0, 8))), Em(Dia(0, 20)).Nome, 1, 1));   // a nova é suspeita: nada sai
    }

    [Fact]
    public void Guardar_todas_nunca_apaga_o_que_uma_por_dia_guardaria()
    {
        var r = new Random(7);
        for (var vez = 0; vez < 2000; vez++)
        {
            var copias = Fila([.. Enumerable.Range(0, r.Next(1, 25)).Select(_ => Em(Dia(r.Next(8), 0).AddMinutes(r.Next(1440)), r.Next(5) > 0, r.Next(8) == 0)).DistinctBy(c => c.Nome)]);
            if (copias.FirstOrDefault(c => !c.Fixada) is not { } nova) continue;
            var (dias, minimo) = (r.Next(1, 7), r.Next(1, 12));
            var (uma, todas) = (Limpeza.Escolher(copias, nova.Nome, dias), Limpeza.Escolher(copias, nova.Nome, dias, minimo));
            Assert.Subset(uma.ToHashSet(), todas.ToHashSet());
            Assert.True(!nova.Boa || copias.Except(todas).Count(c => c.Boa && !c.Fixada) >= Math.Min(minimo, copias.Count(c => c.Boa && !c.Fixada)));
        }
    }

    [Fact]
    public void As_copias_do_dia_ficam_em_ordem_e_da_para_voltar_a_qualquer_uma()
    {
        var mundo = f.Mundo();
        f.Ajustes.GuardarTodas = true;
        f.Ajustes.CopiasGuardadas = 3;
        f.Ajustes.DiasGuardados = 1;
        var fotos = new List<Dictionary<string, string>>();
        for (var i = 1; i <= 3; i++)
        {
            Sessao(mundo, i, Dia(1, 10 + i));
            fotos.Add(Fabrica.Foto(mundo));
        }
        Assert.Equal([13, 12, 11], f.Copias().Select(c => c.Data.Hour));
        Assert.Equal(Situacao.Igual, f.Copiar()[0].Situacao);   // sem jogar, não nasce cópia repetida

        new Restauracao(() => false).Restaurar(f.Copias()[1].Arquivo, f.Ajustes);   // a do meio do dia
        Assert.Equal(fotos[1], Fabrica.Foto(mundo));

        // Passou do número: sai só a mais antiga, e o Diário fica sabendo
        Fabrica.Jogar(mundo, 9);
        Assert.Equal(11, Assert.Single(f.Copiar()[0].Sairam).Data.Hour);
        Assert.Equal(3, f.Copias().Count);
    }

    [Fact]
    public void Na_nuvem_continua_uma_por_dia()
    {
        var mundo = f.Mundo();
        f.Ajustes.GuardarTodas = true;
        f.Ajustes.DestinoExtra = Path.Combine(f.Raiz, "nuvem");
        for (var i = 1; i <= 3; i++) { Fabrica.Jogar(mundo, i); Assert.Equal("", f.Copiar()[0].FalhaExtra); }
        Assert.Equal(3, f.Copias().Count);
        Assert.Equal(f.Copias()[0].Nome, Assert.Single(Deposito.Procurar(f.Ajustes.DestinoExtra, mundo)!.Copias()).Nome);
    }

    [Fact]
    public void Trocar_de_opcao_avisa_o_que_sai_e_guardar_mais_nao_tira_nada()
    {
        var mundo = f.Mundo();
        f.Ajustes.GuardarTodas = true;
        for (var i = 1; i <= 3; i++) Sessao(mundo, i, Dia(1, 10 + i));
        var uma = f.Ajustes.Clonar(); uma.GuardarTodas = false;
        Assert.Equal([12, 11], Limpeza.Prever(f.Ajustes, uma, DateTime.Now).Select(s => s.Copia.Data.Hour));
        Assert.Empty(Limpeza.Prever(uma, f.Ajustes, DateTime.Now));

        f.Ajustes.GuardarTodas = false;
        Fabrica.Jogar(mundo, 9);
        Assert.Equal([12, 11], f.Copiar()[0].Sairam.Select(c => c.Data.Hour));   // exatamente o que foi avisado
    }

    [Fact]
    public void Quem_recomeca_em_uma_pasta_com_varias_por_dia_nao_perde_nenhuma()
    {
        var mundo = f.Mundo();
        Sessao(mundo, 50, Dia(2, 10));
        Assert.Equal(0, Limpeza.CopiasJaGuardadas(f.Destino));
        Assert.False(Limpeza.VariasNoMesmoDia(f.Destino));
        var a = new Ajustes();
        Ajustes.UsarPastas(f.Destino)(a);
        Assert.Equal((false, 10), (a.GuardarTodas, a.CopiasGuardadas));

        f.Ajustes.GuardarTodas = true;
        f.Ajustes.CopiasGuardadas = 20;
        for (var i = 1; i <= 11; i++) Sessao(mundo, i, Dia(1, 8 + i));
        Assert.True(Limpeza.VariasNoMesmoDia(f.Destino));
        Ajustes.UsarPastas(f.Destino)(a);
        Assert.Equal((true, 12), (a.GuardarTodas, a.CopiasGuardadas));
        a.Fontes = f.Ajustes.Fontes;
        Fabrica.Jogar(mundo, 99);
        var antes = f.Copias().Count;
        new Protecao(a).Copiar(Motivo.Manual);
        Assert.True(f.Copias().Count >= antes);
    }

    [Fact]
    public void Quem_atualiza_continua_com_uma_por_dia()
    {
        var arquivo = Path.Combine(f.Raiz, "ajustes.json");
        File.WriteAllText(arquivo, """{"Configurado":true,"Destino":"/x","DiasGuardados":7}""");   // da versão 1.6.0, sem os campos novos
        var a = Ajustes.Ler(arquivo);
        Assert.Equal((false, 0, 7), (a.GuardarTodas, a.MinimoDeCopias(), a.DiasGuardados));
        a.CopiasGuardadas = 0;
        Assert.Throws<Falha>(a.Validar);
    }
}
