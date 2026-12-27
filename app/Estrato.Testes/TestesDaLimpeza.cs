using Estrato.Core;
using Xunit;

namespace Estrato.Testes;

public sealed class TestesDaLimpeza : IDisposable
{
    readonly Fabrica f = new();
    public void Dispose() => f.Dispose();
    static DateTime Agora => DateTime.Now;

    static Copia Ha(int dias, bool fixada = false, bool suspeita = false, string problema = "")
    {
        var data = DateTime.Today.AddDays(-dias);
        return new() { Arquivo = data.ToString(FormatoDaCopia.DataNoNome) + ".zip", Data = data, Fixada = fixada, Problema = problema, Manifesto = new() { suspeita = suspeita } };
    }

    static int[] Vencem(int limite, params Copia[] copias) => [.. Limpeza.Vencidas(copias, limite, Agora).Select(c => (DateTime.Today - c.Data).Days)];

    // Cria cópias de verdade com estas idades, em dias
    string MundoComCopias(string nome, params int[] idades)
    {
        var mundo = f.Mundo(nome, regioes: 1);
        var guardar = f.Ajustes.DiasGuardados;
        f.Ajustes.DiasGuardados = 365;
        foreach (var dias in idades.OrderDescending())
        {
            Fabrica.Jogar(mundo, dias + 100);
            f.Copiar();
            Fabrica.Envelhecer(f.Copias(nome).First(c => c.Data.Date == DateTime.Today), DateTime.Today.AddDays(-dias).AddMinutes(1));
        }
        f.Ajustes.DiasGuardados = guardar;
        return mundo;
    }

    int[] Idades(string nome) => [.. f.Copias(nome).Select(c => (DateTime.Today - c.Data.Date).Days)];

    [Fact]
    public void Limite_de_tempo_respeita_a_borda_as_fixadas_e_a_ultima_boa()
    {
        Assert.Equal([31, 90], Vencem(30, Ha(2), Ha(30), Ha(31), Ha(60, fixada: true), Ha(90)));
        Assert.Empty(Vencem(0, Ha(2), Ha(900)));                             // desligado
        Assert.Equal([200], Vencem(30, Ha(100), Ha(200)));                   // a última boa fica, mesmo velha
        Assert.Equal([50], Vencem(30, Ha(50, suspeita: true), Ha(80)));      // a boa fica, a suspeita mais nova sai
        Assert.Empty(Vencem(30, Ha(50, suspeita: true), Ha(80, suspeita: true)));
        Assert.Empty(Vencem(30, Ha(2), Ha(80, problema: "não abriu")));
        Assert.Empty(Vencem(30, Ha(-3), Ha(80), Ha(90)));                    // cópia do futuro: relógio suspeito
    }

    [Fact]
    public void Relogio_que_salta_para_o_futuro_nao_apaga_nada_no_primeiro_dia()
    {
        var r = new RelogioDeConfianca(Path.Combine(f.Raiz, "relogio.json"));
        var t = new DateTime(2026, 12, 25, 12, 0, 0, DateTimeKind.Utc);
        Assert.False(r.Confiavel(t));
        Assert.False(r.Confiavel(t.AddHours(23)));
        Assert.True(r.Confiavel(t.AddHours(25)));
        Assert.True(r.Confiavel(t.AddDays(10)));           // PC desligado por uns dias
        Assert.False(r.Confiavel(t.AddYears(4)));          // salto
        Assert.False(r.Confiavel(t.AddDays(10)));          // e a volta ao normal
        Assert.True(r.Confiavel(t.AddDays(11.5)));
    }

    [Fact]
    public void Apaga_as_vencidas_de_todos_os_mundos_inclusive_dos_que_sairam_do_jogo()
    {
        MundoComCopias("Consolidado", 1, 20, 40);
        Directory.Delete(MundoComCopias("Antigo", 50, 60), true);
        f.Ajustes.DiasDeIdade = 30;
        var sairam = Limpeza.ApagarVencidas(f.Ajustes, Agora);
        Assert.Equal(2, sairam.Count);
        Assert.Equal([1, 20], Idades("Consolidado"));
        Assert.Equal([50], Idades("Antigo"));
        Assert.Empty(Limpeza.ApagarVencidas(f.Ajustes, Agora));
    }

    [Fact]
    public void Quem_recomeca_nao_perde_dias_que_ja_tinha()
    {
        Assert.Equal(0, Limpeza.DiasJaGuardados(f.Destino));   // a pasta ainda nem existe
        var mundo = f.Mundo();
        f.Ajustes.DiasGuardados = 30;
        for (var dia = 8; dia >= 1; dia--)
        {
            Fabrica.Jogar(mundo, dia);
            f.Copiar();
            Fabrica.Envelhecer(f.Copias().First(c => c.Data.Date == DateTime.Today), DateTime.Today.AddDays(-dia));
        }
        Assert.Equal(8, Limpeza.DiasJaGuardados(f.Destino));
    }

    [Fact]
    public void A_previsao_mostra_o_que_sai_e_nao_apaga()
    {
        MundoComCopias("Consolidado", 1, 2, 3, 4);
        Directory.Delete(MundoComCopias("Antigo", 5, 6, 7), true);
        var menor = f.Ajustes.Clonar(); menor.DiasGuardados = 2;
        // O mundo que saiu do jogo não recebe cópia nova, então a regra dos dias não o alcança
        Assert.Equal([3, 4], Limpeza.Prever(f.Ajustes, menor, Agora).Select(s => (DateTime.Today - s.Copia.Data.Date).Days));
        var tempo = f.Ajustes.Clonar(); tempo.DiasDeIdade = 5;
        Assert.Equal([6, 7], Limpeza.Prever(f.Ajustes, tempo, Agora).Select(s => (DateTime.Today - s.Copia.Data.Date).Days));
        var maior = f.Ajustes.Clonar(); maior.DiasGuardados = 9;
        Assert.Empty(Limpeza.Prever(f.Ajustes, maior, Agora));
        Assert.Equal(4, f.Copias().Count);

        // E a próxima cópia tira exatamente o que passou do limite
        f.Ajustes.DiasGuardados = 2;
        Fabrica.Jogar(Path.Combine(f.Saves, "Consolidado"), 999);
        var r = Assert.Single(f.Copiar());
        Assert.Equal(3, r.Sairam.Count);
        Assert.Equal([0, 1], Idades("Consolidado"));
    }

    [Fact]
    public void Copia_excluida_aqui_nao_faz_a_nuvem_receber_uma_antiga()
    {
        MundoComCopias("Consolidado", 3);
        f.Ajustes.DestinoExtra = Path.Combine(f.Raiz, "nuvem");
        Fabrica.Jogar(Path.Combine(f.Saves, "Consolidado"), 5);
        f.Copiar();
        Arquivos.MandarParaLixeira(f.Copias()[0].Arquivo);
        f.Ajustes.MudancaMinimaMB = 1000;
        new Protecao(f.Ajustes).Copiar(Motivo.Fechamento, 60, "s");
        Assert.Equal(DateTime.Today, Assert.Single(Assert.Single(Deposito.Listar(f.Ajustes.DestinoExtra)).Copias()).Data.Date);
    }

    [Fact]
    public void Excluir_manda_para_a_Lixeira_do_Windows()
    {
        var arquivo = Path.Combine(f.Raiz, "2026-12-01_10-00-00.zip");
        File.WriteAllText(arquivo, "conteúdo " + f.Raiz);
        Arquivos.MandarParaLixeira(arquivo);
        Assert.False(File.Exists(arquivo));
        if (!OperatingSystem.IsWindows()) return;
        // Na Lixeira o arquivo ganha outro nome, mas o conteúdo continua o mesmo
        var lixeira = Path.Combine(Path.GetPathRoot(f.Raiz)!, "$Recycle.Bin");
        var opcoes = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 };
        Assert.Contains(Directory.EnumerateFiles(lixeira, "$R*.zip", opcoes), a => new FileInfo(a).Length < 1000 && File.ReadAllText(a) == "conteúdo " + f.Raiz);
    }

    [Fact]
    public void Dias_ja_guardados_saem_so_dos_nomes_e_ignoram_as_fixadas()
    {
        var nuvem = Path.Combine(f.Raiz, "nuvem");
        MundoComCopias("Consolidado", 1, 2, 3, 4, 5);
        Deposito.Procurar(f.Destino, Path.Combine(f.Saves, "Consolidado"))!.Fixar(f.Copias()[4], true);
        Directory.Move(f.Destino, nuvem);
        // Na nuvem o arquivo pode estar só na internet: contar não pode depender de abrir
        foreach (var zip in Directory.GetFiles(nuvem, "*.zip", SearchOption.AllDirectories)) File.WriteAllBytes(zip, []);
        Assert.Equal(4, Limpeza.DiasJaGuardados(nuvem));
        Assert.Equal(0, Limpeza.DiasJaGuardados(""));
    }

    [Fact]
    public void Pasta_duplicada_a_mao_nao_vira_a_oficial()
    {
        var mundo = MundoComCopias("Consolidado", 2, 3);
        var oficial = Path.Combine(f.Destino, "Consolidado");
        foreach (var nome in new[] { "A cópia do Consolidado", "Consolidado - Copia" })
        {
            var duplicata = Directory.CreateDirectory(Path.Combine(f.Destino, nome)).FullName;
            foreach (var a in Directory.GetFiles(oficial)) File.Copy(a, Path.Combine(duplicata, Path.GetFileName(a)));
        }
        Fabrica.Jogar(mundo, 9);
        f.Copiar();
        Assert.Equal(oficial, Deposito.Procurar(f.Destino, mundo)!.Pasta);
        Assert.Equal(3, Directory.GetFiles(oficial, "*.zip").Length);
        Assert.Equal(3, Assert.Single(Acervo.Listar(f.Ajustes)).Copias.Count);
        Assert.Equal(2, Directory.GetFiles(Path.Combine(f.Destino, "A cópia do Consolidado"), "*.zip").Length);
    }
}
