using Estrato.Core;
using Xunit;

namespace Estrato.Testes;

/// <summary>O backup em nuvem: o que vai, o que fica protegido lá e o que sai.</summary>
public sealed class TestesDoEspelho : IDisposable
{
    readonly Fabrica f = new();
    readonly Relogio relogio = new();
    string Nuvem => Path.Combine(f.Raiz, "nuvem");
    string Mundo => Path.Combine(f.Saves, "Consolidado");

    public TestesDoEspelho() { f.Ajustes.DestinoExtra = Nuvem; f.Mundo(regioes: 4); }
    public void Dispose() => f.Dispose();

    // Cada consulta anda 1 s, porque o nome da cópia vem da hora
    sealed class Relogio : TimeProvider
    {
        DateTimeOffset _agora = new(DateTime.Today.AddDays(-30).AddHours(9));
        public override DateTimeOffset GetUtcNow() => (_agora = _agora.AddSeconds(1)).ToUniversalTime();
        public void Andar(double dias) => _agora = _agora.AddDays(dias);
    }

    Resultado Copiar()
    {
        var r = Assert.Single(new Protecao(f.Ajustes, relogio).Copiar(Motivo.Manual));
        Assert.True(r.Situacao != Situacao.Falhou, r.Texto);
        return r;
    }
    string Jogar(int semente) { Fabrica.Jogar(Mundo, semente); return Path.GetFileName(Copiar().Arquivo!); }
    string TrocarDeMundo()
    {
        Directory.Delete(Mundo, true);
        f.Mundo(regioes: 1);
        var r = Copiar();
        Assert.Contains("O terreno encolheu", r.Aviso);
        return Path.GetFileName(r.Arquivo!);
    }

    List<string> Em(string raiz, string sub = "") => Directory.Exists(Path.Combine(raiz, "Consolidado", sub))
        ? [.. Directory.GetFiles(Path.Combine(raiz, "Consolidado", sub), "*.zip").Select(p => Path.GetFileName(p)).Order()] : [];

    [Fact]
    public void A_copia_fixada_por_seguranca_fica_tambem_na_nuvem()
    {
        var boa = Path.GetFileName(Copiar().Arquivo!);
        var nova = TrocarDeMundo();
        Assert.Equal([boa], Em(Nuvem, "Fixadas"));
        Assert.Equal([nova], Em(Nuvem));
        // E continua lá depois de muitos dias de cópias do mundo novo
        for (var i = 0; i < 5; i++) { relogio.Andar(1); Jogar(50 + i); }
        Assert.Equal([boa], Em(Nuvem, "Fixadas"));
        Assert.Equal(f.Ajustes.DiasNoExtra, Em(Nuvem).Count);
    }

    [Fact]
    public void A_fixada_enquanto_a_nuvem_estava_fora_vai_depois()
    {
        Copiar();
        relogio.Andar(1);
        f.Ajustes.DestinoExtra = "";
        var boa = Jogar(3);
        var nova = TrocarDeMundo();
        f.Ajustes.DestinoExtra = Nuvem;
        Copiar();   // nada mudou, mas a nuvem ainda está atrasada
        Assert.Equal([boa], Em(Nuvem, "Fixadas"));
        Assert.Contains(nova, Em(Nuvem));
    }

    [Fact]
    public void Uma_fixada_que_estragou_nao_segura_a_mais_nova_e_continua_sendo_avisada()
    {
        Copiar();
        relogio.Andar(1);
        f.Ajustes.DestinoExtra = "";
        var boa = Jogar(3);
        var nova = TrocarDeMundo();
        var fixada = f.Copias().Single(c => c.Nome == boa).Arquivo;
        var bytes = File.ReadAllBytes(fixada);
        var ruins = bytes.ToArray();
        for (var i = 0; i < 64; i++) ruins[ruins.Length / 2 + i] ^= 0x5A;
        File.WriteAllBytes(fixada, ruins);
        f.Ajustes.DestinoExtra = Nuvem;
        for (var i = 0; i < 2; i++)
        {
            Assert.StartsWith("A cópia fixada de ", Copiar().FalhaExtra);
            Assert.Contains(nova, Em(Nuvem));
            Assert.Empty(Em(Nuvem, "Fixadas"));
        }
        File.WriteAllBytes(fixada, bytes);
        Assert.Equal("", Copiar().FalhaExtra);   // assim que der, ela vai
        Assert.Equal([boa], Em(Nuvem, "Fixadas"));
    }

    [Fact]
    public void Fixadas_antigas_nao_enchem_uma_nuvem_recem_escolhida()
    {
        f.Ajustes.DestinoExtra = "";
        Copiar();
        Acervo.Marcar(f.Ajustes, Mundo, f.Copias()[0], fixar: true);
        relogio.Andar(1);
        var nova = Jogar(3);
        f.Ajustes.DestinoExtra = Nuvem;
        Copiar();
        Assert.Equal([nova], Em(Nuvem));
        Assert.Empty(Em(Nuvem, "Fixadas"));
    }

    [Fact]
    public void Um_relogio_adiantado_nao_para_a_nuvem()
    {
        relogio.Andar(400);
        var futura = Path.GetFileName(Copiar().Arquivo!);
        relogio.Andar(-400);
        var (a, b) = (Jogar(5), "");
        relogio.Andar(1);
        b = Jogar(6);
        Assert.Equal(new[] { a, b, futura }.Order(), Em(Nuvem));   // com a ordem duvidosa, nada é apagado
        Assert.Equal(Situacao.Igual, Copiar().Situacao);           // e a do futuro não faz o mesmo mundo ser copiado de novo
    }

    [Fact]
    public void Fixar_e_soltar_valem_na_nuvem()
    {
        var c = Path.GetFileName(Copiar().Arquivo!);
        Acervo.Marcar(f.Ajustes, Mundo, f.Copias()[0], fixar: true);
        Assert.Equal([c], Em(Nuvem, "Fixadas"));
        Acervo.Marcar(f.Ajustes, Mundo, f.Copias()[0], fixar: false);
        Assert.Equal([c], Em(Nuvem));
        Assert.Empty(Em(Nuvem, "Fixadas"));
    }

    [Fact]
    public void A_limpeza_por_tempo_respeita_a_fixada_que_a_nuvem_ainda_nao_moveu()
    {
        var velha = Path.GetFileName(Copiar().Arquivo!);
        f.Ajustes.DestinoExtra = "";
        Acervo.Marcar(f.Ajustes, Mundo, f.Copias()[0], fixar: true);
        relogio.Andar(1);
        f.Ajustes.DestinoExtra = Nuvem;
        f.Ajustes.DiasDeIdade = 5;
        Jogar(3);
        // Como se a mudança para Fixadas tivesse falhado
        File.Move(Path.Combine(Nuvem, "Consolidado", "Fixadas", velha), Path.Combine(Nuvem, "Consolidado", velha));
        Limpeza.ApagarVencidas(f.Ajustes, DateTime.Now);
        Assert.Contains(velha, Em(Nuvem));
    }

    [Fact]
    public void O_limite_de_dias_respeita_a_fixada_que_a_nuvem_nao_conseguiu_mover()
    {
        f.Ajustes.DiasNoExtra = 1;
        var velha = Path.GetFileName(Copiar().Arquivo!);
        // Algo no lugar dela impede a mudança para Fixadas
        Directory.CreateDirectory(Path.Combine(Nuvem, "Consolidado", "Fixadas", velha));
        Acervo.Marcar(f.Ajustes, Mundo, f.Copias()[0], fixar: true);
        relogio.Andar(1);
        var meio = Jogar(3);
        relogio.Andar(1);
        var nova = Jogar(4);
        Assert.Equal(new[] { velha, nova }.Order(), Em(Nuvem));   // só a do meio, que não é fixada, saiu
        Assert.DoesNotContain(meio, Em(Nuvem));
    }

    [Fact]
    public void Sem_saber_quais_estragaram_nada_sai_da_nuvem()
    {
        f.Ajustes.DiasNoExtra = 1;
        Copiar();
        var conferencias = Path.Combine(f.Destino, "Consolidado", "conferencias.json");
        File.Delete(conferencias);
        Directory.CreateDirectory(conferencias);
        relogio.Andar(1);
        Jogar(3);
        Assert.Equal(2, Em(Nuvem).Count);
    }

    [Fact]
    public void Excluir_a_mais_nova_daqui_nao_envia_uma_antiga()
    {
        Copiar();
        relogio.Andar(1);
        Jogar(3);
        var antes = Em(Nuvem);
        File.Delete(f.Copias()[0].Arquivo);
        new Espelho(f.Ajustes, relogio).Levar(Mundos.Listar(f.Ajustes).Single(), Deposito.Procurar(f.Destino, Mundo)!);
        Assert.Equal(antes, Em(Nuvem));
    }

    [Fact]
    public void Nao_abre_na_nuvem_o_que_ja_conhece_pelo_computador()
    {
        Copiar();
        var naNuvem = Assert.Single(Directory.GetFiles(Path.Combine(Nuvem, "Consolidado"), "*.zip"));
        // Com o mesmo tamanho, mas ilegível: se alguém o abrisse, apareceria um problema
        File.WriteAllBytes(naNuvem, new byte[new FileInfo(naNuvem).Length]);
        ListaDeCopias.Atualizar(f.Ajustes);
        Assert.DoesNotContain("PROBLEMA", File.ReadAllText(Path.Combine(Nuvem, "LISTA DE COPIAS.txt")));
        Assert.True(Assert.Single(Espelho.Copias(Deposito.Procurar(f.Destino, Mundo), Deposito.Procurar(Nuvem, Mundo)!)).Boa);
    }
}
