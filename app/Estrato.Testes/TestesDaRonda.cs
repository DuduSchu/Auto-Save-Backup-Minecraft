using System.Diagnostics;
using System.IO.Compression;
using Estrato.Core;
using Xunit;
using Xunit.Abstractions;

namespace Estrato.Testes;

public sealed class TestesDaRonda : IDisposable
{
    readonly Fabrica f = new();
    readonly Relogio relogio = new();
    readonly ITestOutputHelper saida;
    readonly List<string> lidas = [];
    Func<string, CancellationToken, Exame>? examinar;
    volatile bool livre = true;
    TimeSpan semUso = TimeSpan.FromHours(1);

    public TestesDaRonda(ITestOutputHelper saida) { this.saida = saida; f.Ajustes.Configurado = true; }
    public void Dispose() => f.Dispose();

    sealed class Relogio : TimeProvider
    {
        DateTimeOffset _agora = new(DateTime.Today.AddHours(15));
        public override DateTimeOffset GetUtcNow() => _agora.ToUniversalTime();
        public override long GetTimestamp() => _agora.Ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public DateTime Agora => _agora.DateTime;
        public void Andar(TimeSpan t) => _agora += t;
    }

    Ronda Nova(bool aquecida = true)
    {
        var r = new Ronda(f.Raiz, () => f.Ajustes, () => livre, () => semUso, relogio, (a, parar) =>
        {
            lidas.Add(Path.GetFileNameWithoutExtension(a));
            return examinar?.Invoke(a, parar) ?? new(Saude.Integra);
        });
        if (aquecida) relogio.Andar(Ronda.DepoisDeAbrir);
        return r;
    }

    // Uma cópia para cada idade, em dias; a primeira da lista é feita primeiro
    List<string> Copias(params int[] dias)
    {
        var mundo = Path.Combine(f.Saves, "Consolidado");
        if (!Directory.Exists(mundo)) f.Mundo();
        var nomes = new List<string>();
        foreach (var d in dias)
        {
            Fabrica.Jogar(mundo, 100 + d);
            var nova = f.Copiar().Single().Arquivo!;
            nomes.Add(Path.GetFileNameWithoutExtension(Fabrica.Envelhecer(f.Copias().Single(c => c.Arquivo == nova), relogio.Agora.AddDays(-d))));
        }
        return nomes;
    }

    // Estraga o meio do arquivo, como um setor ruim que devolve dados errados
    static void Estragar(string arquivo)
    {
        using var a = new FileStream(arquivo, FileMode.Open, FileAccess.ReadWrite);
        a.Position = a.Length / 2;
        var b = new byte[64];
        a.ReadExactly(b);
        for (var i = 0; i < b.Length; i++) b[i] ^= 0x5A;
        a.Position = a.Length / 2;
        a.Write(b);
    }

    // ---------- A leitura do disco ----------

    [Fact]
    public void Ler_do_disco_devolve_os_mesmos_bytes()
    {
        var arquivo = Path.Combine(f.Raiz, "dados.bin");
        var certo = new byte[(3 << 20) + 1234];   // o fim não cai em um múltiplo de 4 KB
        new Random(7).NextBytes(certo);
        File.WriteAllBytes(arquivo, certo);
        using var leitura = new LeituraDoDisco(arquivo);
        Assert.Equal(OperatingSystem.IsWindows(), leitura.Direta);
        Assert.Equal(certo.Length, leitura.Length);
        var r = new Random(3);
        for (var i = 0; i < 300; i++)
        {
            var de = i switch { 0 => certo.Length - 1, 1 => certo.Length - 5000, 2 => 0, _ => r.Next(certo.Length) };
            var quantos = Math.Min(r.Next(1, 1 << (1 + i % 21)), certo.Length - de);
            var lido = new byte[quantos];
            leitura.Position = de;
            leitura.ReadExactly(lido);
            Assert.True(certo.AsSpan(de, quantos).SequenceEqual(lido), $"diferente em {de}, {quantos} bytes");
        }
        leitura.Position = 0;
        using var tudo = new MemoryStream();
        leitura.CopyTo(tudo);
        Assert.Equal(certo, tudo.ToArray());
        Assert.Equal(0, leitura.Read(new byte[10]));

        // A prova de que o Windows não está usando a memória dele: assim, só aceita posições e tamanhos redondos
        if (!OperatingSystem.IsWindows()) return;
        var torto = Assert.ThrowsAny<IOException>(() => RandomAccess.Read(leitura.Alca, new byte[1000], 1));
        Assert.Equal(0x80070057, (uint)torto.HResult);   // parâmetro inválido
        Assert.True(leitura.Direta);
    }

    [Fact]
    public void Arquivo_cortado_durante_a_leitura_vira_erro()
    {
        if (OperatingSystem.IsWindows()) return;   // lá, ninguém consegue cortar um arquivo aberto assim
        var arquivo = Path.Combine(f.Raiz, "dados.bin");
        File.WriteAllBytes(arquivo, new byte[3 << 20]);
        using var leitura = new LeituraDoDisco(arquivo);
        using (var a = new FileStream(arquivo, FileMode.Open, FileAccess.Write, FileShare.ReadWrite)) a.SetLength(4096);
        leitura.Position = 2 << 20;
        Assert.ThrowsAny<IOException>(() => leitura.ReadByte());
    }

    [Fact]
    public void Indice_estragado_e_dano_e_nao_um_erro_do_programa()
    {
        f.Mundo(regioes: 0);
        var arquivo = f.Copiar().Single().Arquivo!;
        var bom = File.ReadAllBytes(arquivo);
        var r = new Random(1);
        for (var i = 0; i < 600; i++)
        {
            var ruim = (byte[])bom.Clone();
            for (var k = r.Next(1, 6); k > 0; k--) ruim[^(1 + r.Next(Math.Min(ruim.Length, 900)))] = (byte)(r.Next(2) * 255);   // o índice do zip fica no fim
            File.WriteAllBytes(arquivo, ruim);
            Assert.NotEqual(Saude.SemResposta, Ronda.Examinar(arquivo, trabalhadores: 1).Saude);
        }
        using var leitura = new LeituraDoDisco(arquivo);
        Assert.ThrowsAny<IOException>(() => leitura.Seek(-1, SeekOrigin.Begin));
    }

    [Fact]
    public void Estrago_e_contado_mesmo_se_o_disco_nao_aceita_a_anotacao()
    {
        var ruim = Copias(4, 2)[0];
        Directory.CreateDirectory(Path.Combine(f.Destino, "Consolidado", "conferencias.json.novo"));   // a gravação falha
        examinar = (a, _) => a.Contains(ruim) ? new(Saude.Estragada, "ruim") : new(Saude.Integra);
        var ronda = Nova();
        var achado = ronda.Passo();
        Assert.True(achado!.Novidade);
        for (var i = 0; i < 4; i++) { relogio.Andar(TimeSpan.FromHours(25)); Assert.Null(ronda.Passo()); }   // uma vez só
    }

    [Fact]
    public void Erro_inesperado_nao_repete_a_mesma_copia_sem_parar()
    {
        Copias(4, 2);
        examinar = (_, _) => throw new InvalidOperationException();
        var ronda = Nova();
        Assert.Throws<InvalidOperationException>(() => ronda.Passo());
        Assert.Null(ronda.Passo());
        Assert.Single(lidas);
        examinar = null;
        relogio.Andar(Ronda.Pausa);
        Assert.NotNull(ronda.Passo());
        Assert.NotEqual(lidas[0], lidas[1]);
    }

    [Fact]
    public void Quanto_custa_conferir_no_disco()
    {
        f.Mundo(regioes: 60);
        var arquivo = f.Copiar().Single().Arquivo!;
        string Medir(bool doDisco, int trabalhadores)
        {
            var t = Stopwatch.StartNew();
            FormatoDaCopia.Conferir(arquivo, doDisco: doDisco, trabalhadores: trabalhadores);
            return $"{t.Elapsed.TotalSeconds:N2} s";
        }
        Medir(false, 0);
        saida.WriteLine($"Conferir {Arquivos.Tamanho(new FileInfo(arquivo).Length)}: da memória {Medir(false, 0)}, do disco {Medir(true, 0)}, na ronda {Medir(true, 1)}");
    }

    // ---------- Quando e qual ----------

    [Fact]
    public void Confere_uma_por_dia_e_comeca_pela_mais_esquecida()
    {
        var nomes = Copias(5, 3, 2, 0);
        var r = Nova();
        Assert.Equal(Saude.Integra, r.Passo()!.Exame.Saude);
        Assert.Null(r.Passo());
        for (var i = 0; i < 3; i++) { relogio.Andar(TimeSpan.FromDays(1)); Assert.NotNull(r.Passo()); }
        // A de hoje foi conferida ao nascer e entra na fila só depois; a primeira já foi vista e espera a vez
        Assert.Equal([nomes[0], nomes[1], nomes[2], nomes[3]], lidas);
        Assert.All(f.Copias(), c => Assert.NotNull(c.Conferida));
        Assert.False(File.Exists(Path.Combine(f.Destino, "conferencias.json")));
        // Outra abertura do programa no mesmo dia não repete
        Assert.Null(Nova().Passo());
    }

    [Fact]
    public void Espera_a_hora_certa()
    {
        Copias(4);
        var r = Nova(aquecida: false);
        Assert.Null(r.Passo());                                   // o programa acabou de abrir
        relogio.Andar(Ronda.DepoisDeAbrir);
        semUso = TimeSpan.FromMinutes(1); Assert.Null(r.Passo()); // a pessoa está usando o PC
        livre = false; semUso = TimeSpan.FromHours(1); Assert.Null(r.Passo());
        livre = true; f.Ajustes.CopiaAutomatica = false; Assert.Null(r.Passo());
        f.Ajustes.CopiaAutomatica = true;
        Assert.Empty(lidas);
        semUso = TimeSpan.Zero;
        Assert.Null(r.Passo());
        relogio.Andar(TimeSpan.FromDays(3.1));                    // o PC nunca fica parado: faz mesmo assim
        Assert.NotNull(r.Passo());
    }

    [Fact]
    public void Copia_de_hoje_nao_precisa_de_ronda()
    {
        Copias(0);
        Assert.Null(Nova().Passo());
        Assert.Empty(lidas);
    }

    [Fact]
    public void Para_se_o_jogo_abrir_e_nao_conta_como_feita()
    {
        var nomes = Copias(4, 3);
        var r = Nova();
        examinar = (_, parar) => { livre = false; parar.WaitHandle.WaitOne(TimeSpan.FromSeconds(60)); parar.ThrowIfCancellationRequested(); return new(Saude.Integra); };
        Assert.Null(r.Passo());
        Assert.All(f.Copias(), c => Assert.Null(c.Conferida));
        examinar = null; livre = true;
        Assert.Equal(nomes[0], Path.GetFileNameWithoutExtension(r.Passo()!.Copia.Nome));   // a mesma, no mesmo dia
    }

    [Fact]
    public void Se_o_pc_desligar_no_meio_amanha_e_a_vez_de_outra()
    {
        var nomes = Copias(4, 3);
        var anotacao = Path.Combine(f.Raiz, "ronda.json");
        var noMeio = "";
        examinar = (_, _) => { noMeio = File.ReadAllText(anotacao); return new(Saude.Integra); };
        Nova().Passo();
        File.WriteAllText(anotacao, noMeio);   // como o arquivo ficaria depois da queda de luz
        foreach (var c in Directory.GetFiles(f.Destino, "conferencias.json", SearchOption.AllDirectories)) File.Delete(c);
        Assert.Null(Nova().Passo());           // no mesmo dia, não insiste
        relogio.Andar(TimeSpan.FromDays(1));
        Nova().Passo();
        Assert.Equal([nomes[0], nomes[1]], lidas);
    }

    [Fact]
    public void Sem_resposta_nao_marca_nada_e_passa_a_vez()
    {
        var nomes = Copias(4, 3);
        var r = Nova();
        examinar = (a, _) => new(a.Contains(nomes[0]) ? Saude.SemResposta : Saude.Integra);
        var a = r.Passo()!;
        Assert.Equal((Saude.SemResposta, false), (a.Exame.Saude, a.Novidade));
        Assert.Null(r.Passo());                // descansa um pouco antes de tentar de novo
        relogio.Andar(Ronda.Pausa);
        Assert.NotNull(r.Passo());
        Assert.Equal([nomes[0], nomes[1]], lidas);
        Assert.All(f.Copias(), c => Assert.Equal("", c.Estragada));
    }

    // ---------- O que é um estrago ----------

    [Fact]
    public void Acha_o_estrago_e_avisa_uma_vez()
    {
        Copias(4, 3);
        Estragar(f.Copias()[1].Arquivo);
        examinar = (a, parar) => Ronda.Examinar(a, null, parar, 1);
        var r = Nova();
        var a = r.Passo()!;
        Assert.True(a.Novidade && a.NoJogo);
        Assert.Equal(f.Copias()[0].Nome, a.OutraBoa!.Nome);
        Assert.False(f.Copias()[1].Boa);
        Assert.Contains("ESTRAGADA", File.ReadAllText(Path.Combine(f.Destino, "LISTA DE COPIAS.txt")));
        relogio.Andar(TimeSpan.FromDays(1)); Assert.Equal(Saude.Integra, r.Passo()!.Exame.Saude);
        relogio.Andar(TimeSpan.FromDays(1)); Assert.False(r.Passo()!.Novidade);   // a mesma, já avisada
    }

    [Fact]
    public void So_e_estrago_se_falhar_duas_vezes_com_o_arquivo_no_lugar()
    {
        Copias(2);
        var arquivo = f.Copias()[0].Arquivo;
        int vez = 0;
        Exame Com(Action<string> conferir) { vez = 0; return Ronda.Examinar(arquivo, conferir: a => { vez++; conferir(a); }); }

        Assert.Equal(Saude.Integra, Com(_ => { if (vez == 1) throw new Falha("tropeço"); }).Saude);
        Assert.Equal(new(Saude.Estragada, "sempre"), Com(_ => throw new Falha("sempre")));
        Assert.Equal(2, vez);
        Assert.Equal(Saude.Estragada, Com(_ => throw new IOException("erro de leitura no disco")).Saude);
        Assert.Equal(Saude.SemResposta, Com(_ => throw new Falha("sem memória", TipoDeFalha.EmUso)).Saude);
        Assert.Throws<OperationCanceledException>(() => { Com(_ => throw new OperationCanceledException()); });
        using (new FileStream(arquivo, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.Equal(Saude.SemResposta, Ronda.Examinar(arquivo).Saude);   // preso por outro programa
        Assert.Equal(Saude.Integra, Ronda.Examinar(arquivo).Saude);
        Assert.Equal(Saude.SemResposta, Com(a => { File.Delete(a); throw new FileNotFoundException(); }).Saude);
    }

    [Fact]
    public void Conferir_para_quando_pedem()
    {
        Copias(2);
        using var parar = new CancellationTokenSource();
        parar.Cancel();
        foreach (var n in new[] { 0, 1 })
            Assert.ThrowsAny<OperationCanceledException>(() => { Ronda.Examinar(f.Copias()[0].Arquivo, null, parar.Token, n); });
    }

    // ---------- O que muda depois do estrago ----------

    void Marcar(Copia c, string problema) => Acervo.AnotarConferencia(f.Ajustes, Deposito.Procurar(f.Destino, Path.Combine(f.Saves, "Consolidado"))!, c, problema);

    [Fact]
    public void Se_a_ultima_estragou_o_mundo_igual_ganha_outra_copia()
    {
        Copias(1);
        Assert.Equal(Situacao.Igual, f.Copiar().Single().Situacao);
        Marcar(f.Copias()[0], "estragou");
        // Vale também para a cópia automática de uma sessão curta
        Assert.Equal(Situacao.Copiou, f.Copiar(Motivo.Fechamento, 1, "s").Single().Situacao);
        Assert.True(f.Copias()[0].Boa);
        Assert.Equal(Situacao.Igual, f.Copiar(Motivo.Fechamento, 1, "s").Single().Situacao);
    }

    [Fact]
    public void Estragada_nao_empurra_uma_boa_para_fora()
    {
        f.Ajustes.DiasGuardados = 2;
        var nomes = Copias(3, 2);
        Marcar(f.Copias()[0], "estragou");
        Copias(0);
        var restam = f.Copias();
        Assert.Contains(restam, c => c.Nome.StartsWith(nomes[0]));   // a boa antiga fica, porque a estragada não conta como dia
        Assert.Equal(3, restam.Count);
        // Pelo tempo, a última boa também fica
        Assert.DoesNotContain(Limpeza.Vencidas([.. restam.Skip(1)], 1, relogio.Agora), c => c.Boa);
    }

    [Fact]
    public void Estragada_nao_vai_para_a_nuvem()
    {
        Copias(2, 1);
        Marcar(f.Copias()[0], "estragou");
        f.Ajustes.DestinoExtra = Path.Combine(f.Raiz, "nuvem");
        f.Ajustes.MudancaMinimaMB = 0;
        var boa = f.Copias()[1].Nome;
        f.Copiar(Motivo.Fechamento, 60, "s");
        var naNuvem = Directory.GetFiles(f.Ajustes.DestinoExtra, "*.zip", SearchOption.AllDirectories).Select(Path.GetFileName).ToList();
        Assert.Equal([f.Copias()[0].Nome], naNuvem);
        Assert.True(f.Copias()[0].Boa);
        Assert.NotEqual(boa, naNuvem[0]);
        Assert.Empty(Directory.GetFiles(f.Ajustes.DestinoExtra, "conferencias.json", SearchOption.AllDirectories));
    }

    [Fact]
    public void A_marca_segue_a_copia_fixada_e_sai_se_ela_passar()
    {
        Copias(2, 1);
        var (deposito, ruim) = (Deposito.Procurar(f.Destino, Path.Combine(f.Saves, "Consolidado"))!, f.Copias()[1]);
        Marcar(ruim, "estragou");
        deposito.Fixar(f.Copias()[1], true);
        Assert.Equal("estragou", f.Copias()[1].Estragada);
        File.Delete(f.Copias()[0].Arquivo);
        Marcar(f.Copias()[0], "");
        Assert.True(f.Copias()[0].Boa);
        Assert.Single(System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(deposito.Pasta, "conferencias.json"))).RootElement.EnumerateObject());
        // Um arquivo ilegível não derruba a lista
        File.WriteAllText(Path.Combine(deposito.Pasta, "conferencias.json"), "{ lixo");
        Assert.Null(f.Copias()[0].Conferida);
    }
}
