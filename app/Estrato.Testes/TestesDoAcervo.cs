using Estrato.Core;
using Xunit;

namespace Estrato.Testes;

/// <summary>A lista de mundos e as mudanças em uma cópia, sem abrir a janela.</summary>
public sealed class TestesDoAcervo : IDisposable
{
    readonly Fabrica f = new();
    public void Dispose() => f.Dispose();

    [Fact]
    public void Lista_junta_os_mundos_do_jogo_e_os_que_so_tem_copia()
    {
        f.Mundo("Protegido");
        var apagado = f.Mundo("Apagado");
        var fora = f.Mundo("Fora");
        f.Copiar();
        f.Mundo("Novo");
        Directory.Delete(apagado, true);
        f.Ajustes.TirarDaProtecao(fora);

        var lista = Acervo.Listar(f.Ajustes);
        Assert.Equal(Protecoes.Protegido, lista.Single(i => i.Nome == "Protegido").Protecao);
        Assert.Equal(Protecoes.SemCopia, lista.Single(i => i.Nome == "Novo").Protecao);
        Assert.Equal(["Apagado", "Fora"], lista.TakeLast(2).Select(i => i.Nome));   // os que pedem atenção vão para o fim
        Assert.Equal([Protecoes.Apagado, Protecoes.Fora], lista.TakeLast(2).Select(i => i.Protecao));
        Assert.False(lista.Single(i => i.Nome == "Apagado").NoJogo);
    }

    [Fact]
    public void Mundo_que_perdeu_o_level_pede_atencao_e_pode_voltar()
    {
        var mundo = f.Mundo();
        f.Mundo("Outro");
        var fora = f.Mundo("Fora");
        f.Copiar();
        f.Ajustes.TirarDaProtecao(fora);
        foreach (var m in new[] { mundo, fora }) File.Delete(Path.Combine(m, "level.dat"));
        var item = Acervo.Listar(f.Ajustes).Single(i => i.Nome == "Consolidado");
        Assert.Equal((Protecoes.Quebrado, false), (item.Protecao, item.NoJogo));
        Assert.Equal([mundo], Acervo.Quebrados(f.Ajustes));   // o que a pessoa tirou da proteção não incomoda

        new Restauracao(() => false).Restaurar(item.Copias[0].Arquivo, f.Ajustes);
        Assert.Empty(Acervo.Quebrados(f.Ajustes));
        Assert.Equal(Protecoes.Protegido, Acervo.Listar(f.Ajustes).Single(i => i.Nome == "Consolidado").Protecao);
    }

    [Fact]
    public void Disco_desligado_nao_e_mundo_sem_copia()
    {
        if (!OperatingSystem.IsWindows()) return;   // só o Windows tem letras de disco
        var livre = Enumerable.Range('D', 23).Select(l => $@"{(char)l}:\").First(d => !Directory.Exists(d));
        f.Mundo();
        f.Ajustes.Destino = livre + "Backups Minecraft";
        Assert.False(Discos.Ligado(f.Ajustes.Destino));
        Assert.Equal(Protecoes.SemDisco, Assert.Single(Acervo.Listar(f.Ajustes)).Protecao);
    }

    [Fact]
    public void Lista_funciona_sem_a_pasta_das_copias()
    {
        f.Mundo();
        Assert.Equal(Protecoes.SemCopia, Assert.Single(Acervo.Listar(f.Ajustes)).Protecao);
    }

    [Fact]
    public void Marcar_muda_a_nota_e_fixa_e_a_lista_em_texto_acompanha()
    {
        var mundo = f.Mundo();
        f.Copiar();
        Acervo.Marcar(f.Ajustes, mundo, f.Copias()[0], fixar: true, nota: "antes da redstone");
        var copia = Assert.Single(f.Copias());
        Assert.True(copia.Fixada);
        Assert.Equal("antes da redstone", copia.Nota);
        Assert.Contains("(antes da redstone)", File.ReadAllText(Path.Combine(f.Destino, "LISTA DE COPIAS.txt")));
    }

    [Fact]
    public void Nao_mexe_nas_copias_com_outra_tarefa_em_andamento()
    {
        var mundo = f.Mundo();
        f.Copiar();
        var copia = f.Copias()[0];
        using (Trava.Pegar(f.Destino))
        {
            Assert.Equal(TipoDeFalha.EmUso, Assert.Throws<Falha>(() => Acervo.Excluir(f.Ajustes, copia)).Tipo);
            Assert.Equal(TipoDeFalha.EmUso, Assert.Throws<Falha>(() => Acervo.Marcar(f.Ajustes, mundo, copia, fixar: true)).Tipo);
        }
        Assert.False(Assert.Single(f.Copias()).Fixada);
    }

    [Fact]
    public void Copia_reprovada_na_conferencia_nunca_vira_zip()
    {
        var mundo = f.Mundo();
        f.Copiar();
        var deposito = Deposito.Procurar(f.Destino, mundo)!;
        var boa = f.Copias()[0].Arquivo;
        Assert.Throws<Falha>(() => deposito.Guardar("2026-01-01_00-00-00.zip", parcial =>
        {
            var bytes = File.ReadAllBytes(boa);
            bytes[bytes.Length / 2] ^= 0xFF;   // um byte trocado, como em um disco com defeito
            File.WriteAllBytes(parcial, bytes);
        }));
        Assert.Equal([boa], Directory.GetFiles(deposito.Pasta, "*.zip*"));
    }

    [Fact]
    public void Regras_dos_ajustes_nao_vao_para_o_arquivo_e_ignoram_maiusculas()
    {
        var a = f.Ajustes;
        a.TirarDaProtecao("/saves/Mundo");
        a.TirarDaProtecao("/saves/MUNDO/");
        Assert.Single(a.MundosFora);
        Assert.True(a.EstaFora("/SAVES/mundo"));
        a.PorNaProtecao("/saves/mundo");
        Assert.False(a.EstaFora("/saves/Mundo"));

        // Os mesmos campos da versão 1.3: quem atualizar ou voltar de versão não perde nada
        var arquivo = Path.Combine(f.Raiz, "ajustes.json");
        a.Gravar(arquivo);
        using var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(arquivo));
        Assert.Equal(["Configurado", "Fontes", "Destino", "DiasGuardados", "DiasDeIdade", "DestinoExtra", "DiasNoExtra", "MinutosMinimos",
            "MudancaMinimaMB", "EsperarLauncher", "EsperaLauncherMinutos", "CopiaAutomatica", "MundosFora",
            "GuardarTodas", "CopiasGuardadas"], json.RootElement.EnumerateObject().Select(p => p.Name));
    }
}
