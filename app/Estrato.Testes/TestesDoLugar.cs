using Avalonia;
using Estrato.Core;
using Xunit;

namespace Estrato.Testes;

public sealed class TestesDoLugar : IDisposable
{
    readonly Fabrica f = new();
    public void Dispose() => f.Dispose();

    // Grava uma região em que cada chunk tem a data que a função disser; 0 = não existe
    static void Terreno(string mundo, int rx, int rz, Func<int, int, uint> data, string pasta = "region")
    {
        var b = Fabrica.Regiao(1, 1, i => data(rx * 32 + i % 32, rz * 32 + i / 32) != 0);
        for (var i = 0; i < 1024; i++)
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(4096 + i * 4), data(rx * 32 + i % 32, rz * 32 + i / 32));
        var lugar = Path.Combine(mundo, pasta);
        Directory.CreateDirectory(lugar);
        File.WriteAllBytes(Path.Combine(lugar, $"r.{rx}.{rz}.mca"), b);
    }

    Copia Copiar(DateTime data)
    {
        f.Copiar();
        var nova = f.Copias().First(c => c.Data.Date == DateTime.Today);
        var arquivo = Fabrica.Envelhecer(nova, data);
        return f.Copias().First(c => c.Arquivo == arquivo);
    }

    [Theory]
    [InlineData("160 -48", 160, -48)]
    [InlineData(" -1,-17 ", -1, -17)]
    [InlineData("160; 48", 160, 48)]
    [InlineData("-0.5 / 64.00000 / -16.300", -1, -17)]
    [InlineData("XYZ: 10.123 / 70.0 / 20.9", 10, 20)]
    [InlineData("x=10 z=−20", 10, -20)]
    public void Entende_as_coordenadas(string texto, int x, int z) => Assert.Equal((x, z), Lugar.LerCoordenadas(texto));

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("160")]
    [InlineData("casa")]
    [InlineData("160 - 48")]
    [InlineData("1 2 3 4")]
    [InlineData("99999999999 0")]
    public void Recusa_o_que_nao_e_coordenada(string? texto) => Assert.Null(Lugar.LerCoordenadas(texto));

    [Fact]
    public void O_bloco_negativo_cai_no_chunk_certo()
    {
        Assert.Equal(new Lugar(Dimensao.Superficie, -2, -3, 0, -1), Lugar.DoBloco(Dimensao.Superficie, -1, -17));
        Assert.Equal(new Lugar(Dimensao.Nether, -1, -1, 1, 1), Lugar.DoBloco(Dimensao.Nether, 0, 15));
        var l = Lugar.DoBloco(Dimensao.End, -100, 77);
        Assert.Equal(l, Lugar.DoBloco(Dimensao.End, l.Bloco.X, l.Bloco.Z));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public void O_clique_cai_no_chunk_que_aparece_ali(int passo)
    {
        foreach (var imagem in new[] { new PixelSize(20, 10), new PixelSize(300, 90), new PixelSize(1500, 1400) })
        {
            var tela = new Size(501, 250);
            var q = new Enquadramento(-40, -7, passo, imagem);
            var desenho = q.Desenho(tela);
            Assert.True(new Rect(0, 0, 502, 251).Contains(desenho));
            foreach (var (x, z) in new[] { (0, 0), (imagem.Width - 1, imagem.Height - 1), (imagem.Width / 2, imagem.Height / 3) })
            {
                var escala = q.Escala(tela);
                var ponto = new Point(desenho.X + (x + .5) * escala, desenho.Y + (z + .5) * escala);
                var lugar = q.NoPonto(ponto, tela, Dimensao.Superficie)!.Value;
                Assert.Equal(Lugar.EmVolta(Dimensao.Superficie, -40 + x * passo, -7 + z * passo, passo), lugar);
                var marca = q.Marca(lugar, tela);
                Assert.True(marca.Contains(ponto) && marca.Width >= 14 && marca.Height >= 14);
            }
            Assert.Null(q.NoPonto(new Point(desenho.X - 1, desenho.Y + 1), tela, Dimensao.Superficie));
            Assert.Null(q.NoPonto(new Point(desenho.X + 1, desenho.Bottom + 1), tela, Dimensao.Superficie));
        }
    }

    [Fact]
    public void Diz_quais_copias_tem_outra_versao_do_lugar()
    {
        var mundo = f.Mundo(regioes: 0);
        var hoje = DateTime.Today;
        // O lugar fica no encontro de quatro regiões: um chunk em cada uma
        var lugar = Lugar.DoBloco(Dimensao.Superficie, -1, -1);
        void Tudo(Func<int, int, uint> data) { foreach (var x in new[] { -1, 0 }) foreach (var z in new[] { -1, 0 }) Terreno(mundo, x, z, data); }
        Tudo((x, z) => x > 8 ? 5u : 0);
        var semLugar = Copiar(hoje.AddDays(-5));
        Tudo((x, z) => 10);
        var velha = Copiar(hoje.AddDays(-4));
        Tudo((x, z) => (x, z) == (0, 0) ? 20u : 10);         // só um chunk da área mudou
        var igual = Copiar(hoje.AddDays(-3));
        Tudo((x, z) => (x, z) == (0, 0) ? 20u : x > 8 ? 30u : 10);   // mudou longe dali
        var longe = Copiar(hoje.AddDays(-2));

        var r = lugar.Comparar(mundo, f.Copias());
        Assert.True(r is { Existe: true, Explorado: true, Referencia: null });
        Assert.Equal(VersaoDoLugar.Igual, r.Copias[longe.Arquivo]);
        Assert.Equal(VersaoDoLugar.Igual, r.Copias[igual.Arquivo]);
        Assert.Equal(VersaoDoLugar.Diferente, r.Copias[velha.Arquivo]);
        Assert.Equal(VersaoDoLugar.NaoExistia, r.Copias[semLugar.Arquivo]);

        // Sem o mundo, compara com a cópia mais nova que puder ser lida
        File.WriteAllText(longe.Arquivo, "estragada");
        Directory.Delete(mundo, true);
        r = lugar.Comparar(null, f.Copias());
        Assert.Equal(igual.Arquivo, r.Referencia!.Arquivo);
        Assert.Equal(VersaoDoLugar.NaoLida, r.Copias[longe.Arquivo]);
        Assert.Equal(VersaoDoLugar.Diferente, r.Copias[velha.Arquivo]);

        Assert.False(Lugar.DoBloco(Dimensao.Superficie, 9000, 9000).Comparar(null, [velha]).Explorado);
        Assert.False(lugar with { Dimensao = Dimensao.Nether } is var n && n.Comparar(null, [velha]).Explorado);
        // Cópias que não puderam ser lidas não escondem nada
        Assert.All(lugar.Comparar(null, [longe]).Copias.Values, v => Assert.Equal(VersaoDoLugar.NaoLida, v));
    }

    [Fact]
    public void O_lugar_que_sumiu_do_mundo_aparece_como_outra_versao()
    {
        var mundo = f.Mundo(regioes: 0);
        Terreno(mundo, 0, 0, (_, _) => 10);
        var c = Copiar(DateTime.Today.AddDays(-1));
        File.Delete(Path.Combine(mundo, "region", "r.0.0.mca"));
        var r = Lugar.DoBloco(Dimensao.Superficie, 100, 100).Comparar(mundo, [c]);
        Assert.True(r is { Existe: false, Explorado: true });
        Assert.Equal(VersaoDoLugar.Diferente, r.Copias[c.Arquivo]);
    }

    [Fact]
    public void Compara_as_pastas_antigas_com_as_da_versao_26_1()
    {
        var mundo = f.Mundo(regioes: 0);
        Terreno(mundo, -1, 0, (_, _) => 10, "DIM-1/region");
        var c = Copiar(DateTime.Today.AddDays(-1));
        Directory.Delete(Path.Combine(mundo, "DIM-1"), true);
        Terreno(mundo, -1, 0, (_, _) => 10, "dimensions/minecraft/the_nether/region");
        var lugar = Lugar.DoBloco(Dimensao.Nether, -200, 100);
        Assert.Equal(VersaoDoLugar.Igual, lugar.Comparar(mundo, [c]).Copias[c.Arquivo]);
        Terreno(mundo, -1, 0, (_, _) => 11, "dimensions/minecraft/the_nether/region");
        Assert.Equal(VersaoDoLugar.Diferente, lugar.Comparar(mundo, [c]).Copias[c.Arquivo]);
    }

    [Fact]
    public void Regiao_nas_duas_pastas_fica_com_o_chunk_mais_novo()
    {
        var mundo = f.Mundo(regioes: 0);
        const string nova = "dimensions/minecraft/overworld/region";
        Terreno(mundo, 0, 0, (x, _) => x < 16 ? 50u : 0);
        Terreno(mundo, 0, 0, (x, _) => x < 8 ? 90u : x >= 16 ? 70u : 0, nova);
        f.Copiar();
        foreach (var mapa in new[] { Mapa.DoMundo(mundo, Dimensao.Superficie), Mapa.DaCopia(f.Copias()[0].Arquivo, Dimensao.Superficie) })
            Assert.Equal([90u, 50u, 70u], new[] { 4, 12, 20 }.Select(x => mapa.Regioes[(0, 0)][x]));
        // O chunk 12 só existe na pasta antiga: não pode sumir
        var r = new Lugar(Dimensao.Superficie, 11, 0, 13, 2).Comparar(mundo, f.Copias());
        Assert.True(r.Existe);
        Assert.Equal(VersaoDoLugar.Igual, Assert.Single(r.Copias).Value);
    }

    [Fact]
    public void Sem_o_mundo_a_referencia_e_uma_copia_que_nao_esta_estragada()
    {
        var mundo = f.Mundo(regioes: 0);
        Terreno(mundo, 0, 0, (_, _) => 50);
        Copiar(DateTime.Today.AddDays(-2));
        Terreno(mundo, 0, 0, (_, _) => 60);
        Copiar(DateTime.Today.AddDays(-1));
        var copias = f.Copias();
        var lugar = Lugar.DoBloco(Dimensao.Superficie, 100, 100);
        Assert.Equal(copias[0], lugar.Comparar(null, copias).Referencia);
        copias[0] = copias[0] with { Estragada = "dano" };
        Assert.Equal(copias[1], lugar.Comparar(null, copias).Referencia);
        copias[1] = copias[1] with { Estragada = "dano" };
        Assert.Equal(copias[0], lugar.Comparar(null, copias).Referencia);
    }
}
