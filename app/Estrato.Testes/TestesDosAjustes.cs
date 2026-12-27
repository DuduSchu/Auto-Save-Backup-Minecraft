using Estrato.Core;
using Xunit;

namespace Estrato.Testes;

/// <summary>Um caminho só para mudar os ajustes: nada se perde, e uma falha não muda nada.</summary>
public sealed class TestesDosAjustes : IDisposable
{
    readonly Fabrica f = new();
    public void Dispose() => f.Dispose();

    string Arquivo => Path.Combine(f.Raiz, "dados", "ajustes.json");
    Central Central() { f.Ajustes.Configurado = true; f.Ajustes.Gravar(Arquivo); return new Central(Path.GetDirectoryName(Arquivo)!); }

    [Fact]
    public async Task Duas_mudancas_ao_mesmo_tempo_ficam_as_duas()
    {
        var central = Central();
        var entrou = new ManualResetEventSlim();
        var lenta = Task.Run(() => central.Mudar(a => { entrou.Set(); Thread.Sleep(150); a.TirarDaProtecao("/mundo novo"); }));
        entrou.Wait();
        Assert.True(central.Ajustes.EsperarLauncher);   // ler não espera quem está gravando
        Assert.False(lenta.IsCompleted);
        central.Mudar(a => a.EsperarLauncher = false);
        await lenta;
        foreach (var a in new[] { central.Ajustes, Ajustes.Ler(Arquivo) })
        {
            Assert.True(a.EstaFora("/mundo novo"));
            Assert.False(a.EsperarLauncher);
        }
    }

    [Fact]
    public void Mudanca_que_falha_nao_muda_nada_nem_avisa()
    {
        var central = Central();
        var (antes, avisos) = (File.ReadAllText(Arquivo), 0);
        central.Mudou += () => avisos++;
        Assert.Throws<Falha>(() => central.Mudar(a => a.DiasGuardados = 0, validar: true));
        Assert.Equal((antes, 0, 5), (File.ReadAllText(Arquivo), avisos, central.Ajustes.DiasGuardados));
        central.Mudar(a => a.DiasGuardados = 7, validar: true);
        Assert.Equal((1, 7), (avisos, central.Ajustes.DiasGuardados));
    }

    [Fact]
    public void Pasta_que_ja_tem_copias_mantem_os_dias_dela()
    {
        var mundo = f.Mundo();
        foreach (var dias in Enumerable.Range(1, 8).Reverse())
        {
            Fabrica.Jogar(mundo, dias);
            f.Copiar();
            Fabrica.Envelhecer(f.Copias().First(c => c.Data.Date == DateTime.Today), DateTime.Today.AddDays(-dias).AddHours(12));
            f.Ajustes.DiasGuardados = 20;
        }
        var vazia = Path.Combine(f.Raiz, "vazia");
        var a = new Ajustes();
        Ajustes.UsarPastas(vazia, "")(a);
        Assert.Equal((vazia, 5, 3), (a.Destino, a.DiasGuardados, a.DiasNoExtra));
        Ajustes.UsarPastas(nuvem: f.Destino)(a);
        Assert.Equal((vazia, f.Destino, 5, 8), (a.Destino, a.DestinoExtra, a.DiasGuardados, a.DiasNoExtra));
        Ajustes.UsarPastas(destino: f.Destino)(a);
        Assert.Equal(8, a.DiasGuardados);
        a.DiasGuardados = 30;
        Ajustes.UsarPastas(destino: f.Destino)(a);
        Assert.Equal(30, a.DiasGuardados);   // quem já guarda mais continua guardando mais
    }
}
