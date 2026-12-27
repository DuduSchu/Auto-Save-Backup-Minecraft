using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Estrato.Core;
using Xunit;

namespace Estrato.Testes;

public sealed partial class TestesDaJanela
{
    static TextBox Campo(Window j, string nome) => j.GetVisualDescendants().OfType<TextBox>().Single(t => AutomationProperties.GetName(t)!.StartsWith(nome));
    static bool TemNota(Window j) => j.GetVisualDescendants().OfType<TextBox>().Any(t => AutomationProperties.GetName(t) == "Nota da cópia");

    async Task<(Central, JanelaPrincipal, string Mundo)> AbrirMundo()
    {
        var mundo = f.Mundo();
        f.Copiar();
        Fabrica.Envelhecer(f.Copias()[0], DateTime.Today.AddDays(-2).AddHours(19));
        var central = Central();
        var janela = new JanelaPrincipal(central);
        janela.Show();
        await Esperar(janela, () => TemNota(janela));
        return (central, janela, mundo);
    }
    string NotaNoDisco() => f.Copias()[^1].Nota;   // a da cópia mais antiga, onde a pessoa escreve

    [Fact]
    public Task Nota_que_falha_depois_de_a_tela_ser_refeita_pode_ser_gravada_de_novo() => Sessao.Dispatch<bool>(async () =>
    {
        var (central, janela, mundo) = await AbrirMundo();
        // A nota entra na fila atrás de uma cópia. Quando a vez dela chega, outro programa está usando a pasta
        var solta = new ManualResetEventSlim();
        FileStream? trava = null;
        central.Andou += p => { if (p is not null) solta.Wait(20000); else trava ??= Trava.Pegar(f.Destino); };
        Fabrica.Jogar(mundo, 8);
        var copia = central.Copiar(Motivo.Fechamento, 60, "a");
        await Esperar(janela, () => central.Ocupado);
        await Apertar(janela, Campo(janela, "Nota da"));
        janela.KeyTextInput("minha nota");
        Campo(janela, "Coordenadas").Focus();
        await Task.Delay(100);
        solta.Set();
        await copia;
        await Esperar(janela, () => Textos(janela).Contains("Não consegui gravar a nota") && f.Copias().Count == 2);
        await Task.Delay(300);
        trava!.Dispose();
        Clicar(Botao(janela, "Entendi"));
        await Esperar(janela, () => TemNota(janela));
        var antiga = janela.GetVisualDescendants().OfType<RadioButton>().Last(b => b.GroupName == "camadas");
        antiga.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await Task.Delay(100);
        Assert.Equal("minha nota", Campo(janela, "Nota da").Text);
        await Apertar(janela, Campo(janela, "Nota da"));
        Campo(janela, "Coordenadas").Focus();
        await Esperar(janela, () => !central.Ocupado && NotaNoDisco() == "minha nota");
        janela.Close();
        return true;
    }, CancellationToken.None);

    [Theory]
    [InlineData("Nome do mundo")]
    [InlineData("Coordenadas")]
    public Task Refazer_a_tela_nao_tira_o_foco_de_onde_a_pessoa_digita(string onde) => Sessao.Dispatch<bool>(async () =>
    {
        var (central, janela, mundo) = await AbrirMundo();
        using (Trava.Pegar(f.Destino))   // a nota fica no campo sem ser gravada
        {
            await Apertar(janela, Campo(janela, "Nota da"));
            janela.KeyTextInput("nota");
            Campo(janela, "Coordenadas").Focus();
            await Esperar(janela, () => Textos(janela).Contains("Não consegui gravar a nota"));
            Clicar(Botao(janela, "Entendi"));
        }
        await Esperar(janela, () => !central.Ocupado);
        if (onde == "Coordenadas") Campo(janela, onde).Focus();
        else { Clicar(Botao(janela, "Abrir como outro mundo")); await Esperar(janela, () => Textos(janela).Contains("Que nome dar ao novo mundo?")); }
        janela.KeyTextInput("12");
        var tela = janela.GetVisualDescendants().OfType<TelaDoMundo>().Single();
        Fabrica.Jogar(mundo, 8);
        await central.Copiar(Motivo.Fechamento, 60, "a");
        await Esperar(janela, () => janela.GetVisualDescendants().OfType<TelaDoMundo>().SingleOrDefault() is { } nova && nova != tela && TemNota(janela));
        janela.KeyTextInput("345");
        Assert.Equal(("12345", "nota"), (Campo(janela, onde).Text, Campo(janela, "Nota da").Text));
        janela.Close();
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task Nota_pela_metade_espera_o_disco_das_copias_voltar() => Sessao.Dispatch<bool>(async () =>
    {
        var (_, janela, _) = await AbrirMundo();
        await Apertar(janela, Campo(janela, "Nota da"));
        janela.KeyTextInput("minha nota");
        Directory.Move(f.Destino, f.Destino + "x");
        await janela.Atualizar();
        await Esperar(janela, () => !TemNota(janela));
        Directory.Move(f.Destino + "x", f.Destino);
        await janela.Atualizar();
        await Esperar(janela, () => TemNota(janela));
        Assert.Equal("minha nota", Campo(janela, "Nota da").Text);
        janela.Close();
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task Nota_na_fila_de_uma_copia_responde_ao_clique_na_hora() => Sessao.Dispatch<bool>(async () =>
    {
        var (central, janela, mundo) = await AbrirMundo();
        var solta = new ManualResetEventSlim();
        central.Andou += p => { if (p is not null) solta.Wait(30000); };
        Fabrica.Jogar(mundo, 8);
        var copia = central.Copiar(Motivo.Fechamento, 60, "a");
        await Esperar(janela, () => central.Ocupado);
        await Apertar(janela, Campo(janela, "Nota da"));
        janela.KeyTextInput("minha nota");
        await Apertar(janela, Botao(janela, "Conferir"));
        Assert.Contains("Um momento", Textos(janela));
        solta.Set();
        await copia;
        await Esperar(janela, () => !central.Ocupado && NotaNoDisco() == "minha nota");
        janela.Close();
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task Tela_refeita_continua_onde_a_pessoa_estava() => Sessao.Dispatch<bool>(async () =>
    {
        var mundo = f.Mundo();
        f.Copiar();
        Fabrica.Envelhecer(f.Copias()[0], DateTime.Today.AddDays(-2).AddHours(19));
        var antiga = f.Copias()[0].Nome;
        var central = Central();
        var janela = new JanelaPrincipal(central);
        janela.Show();
        TextBox Nota() => janela.GetVisualDescendants().OfType<TextBox>().Single(t => AutomationProperties.GetName(t) == "Nota da cópia");
        TextBox Coordenadas() => janela.GetVisualDescendants().OfType<TextBox>().Single(t => AutomationProperties.GetName(t)!.StartsWith("Coordenadas"));
        RadioButton Aba(string nome) => janela.GetVisualDescendants().OfType<RadioButton>().Single(b => AutomationProperties.GetName(b) == nome);
        await Esperar(janela, () => janela.GetVisualDescendants().OfType<TextBox>().Any(t => AutomationProperties.GetName(t) == "Nota da cópia"));

        Aba("Nether").IsChecked = true;
        Aba("Nether").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Coordenadas().Text = "160 -4";
        await Apertar(janela, Nota());
        janela.KeyTextInput("antes da pon");

        // Uma cópia nova fica pronta enquanto a pessoa escreve: a tela é refeita
        var tela = janela.GetVisualDescendants().OfType<TelaDoMundo>().Single();
        Fabrica.Jogar(mundo, 8);
        await central.Copiar(Motivo.Fechamento, 60, "a");
        await Esperar(janela, () => janela.GetVisualDescendants().OfType<TelaDoMundo>().SingleOrDefault() is { } nova && nova != tela && !central.Ocupado);
        Assert.Equal("antes da pon", Nota().Text);
        Assert.True(Nota().IsFocused);
        Assert.Equal("160 -4", Coordenadas().Text);
        Assert.True(Aba("Nether").IsChecked);
        Assert.Equal("", f.Copias().Single(c => c.Nome == antiga).Nota);   // ainda não terminou de escrever: nada foi gravado pela metade
        janela.KeyTextInput("te");
        Assert.Equal("antes da ponte", Nota().Text);

        // Sair do campo grava uma vez, na cópia em que ela estava
        await Apertar(janela, Coordenadas());
        await Esperar(janela, () => !central.Ocupado && f.Copias().Single(c => c.Nome == antiga).Nota == "antes da ponte");
        Assert.Equal("", f.Copias()[0].Nota);

        // Escrever e clicar direto em um botão não diz que o programa está ocupado
        await Apertar(janela, Nota());
        janela.KeyTextInput(" nova");
        await Apertar(janela, Botao(janela, "Conferir"));
        await Esperar(janela, () => Textos(janela).Contains("A cópia está íntegra"));
        Assert.Equal("antes da ponte nova", f.Copias().Single(c => c.Nome == antiga).Nota);
        janela.Close();
        return true;
    }, CancellationToken.None);
}
