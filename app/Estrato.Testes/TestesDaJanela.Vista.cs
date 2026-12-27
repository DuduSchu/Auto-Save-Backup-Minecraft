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
