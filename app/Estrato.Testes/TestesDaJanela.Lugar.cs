using Avalonia;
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
    public Task Aponta_um_lugar_no_mapa() => Sessao.Dispatch<bool>(async () =>
    {
        var mundo = f.Mundo("Consolidado", regioes: 0);
        var raios = new[] { 5.0, 30, 30, 38 };   // na primeira, o lugar ainda não existia
        for (var i = 0; i < raios.Length; i++)
        {
            Explorar(mundo, (uint)(1000 + (i == 2 ? 1 : i)), i, raios[i]);
            f.Copiar();
            var nova = f.Copias().First(c => c.Data.Date == DateTime.Today);
            Fabrica.Envelhecer(nova, DateTime.Today.AddDays(i - 5).AddHours(20));
            if (i == 1) File.WriteAllText(Path.Combine(mundo, "outro.txt"), "mudou só isto");   // as cópias 1 e 2 têm o mesmo terreno
        }
        Deposito.Procurar(f.Destino, mundo)!.Fixar(f.Copias()[1], true);

        var central = Central();
        var janela = new JanelaPrincipal(central);
        janela.Show();
        await Esperar(janela, () => Textos(janela).Any(t => t.Contains("chunks explorados")));
        var mapa = janela.GetVisualDescendants().OfType<DesenhoDoMapa>().Single();
        List<RadioButton> Camadas() => [.. janela.GetVisualDescendants().OfType<RadioButton>().Where(b => b.GroupName == "camadas")];
        string[] Nomes() => [.. Camadas().Select(b => AutomationProperties.GetName(b)!.Split(". ")[1])];
        double[] Brilhos() => [.. Camadas().Select(b => b.GetVisualDescendants().OfType<Camada>().Single().Opacity)];
        var originais = Nomes();
        Assert.Contains(Textos(janela), t => t.StartsWith("Clique em um lugar"));

        // Clique no meio do mapa
        var meio = mapa.TranslatePoint(new Point(mapa.Bounds.Width * .4, mapa.Bounds.Height / 2), janela)!.Value;
        janela.MouseDown(meio, MouseButton.Left);
        janela.MouseUp(meio, MouseButton.Left);
        await Esperar(janela, () => Textos(janela).Any(t => t.Contains("têm outra versão deste lugar") || t.Contains("tem outra versão deste lugar")));
        Assert.NotNull(mapa.Marca);
        Assert.Equal("Igual a hoje aqui", Nomes()[0]);

        // Coordenadas digitadas, com Enter: longe do começo, onde a primeira cópia ainda não tinha chegado
        var campo = janela.GetVisualDescendants().OfType<TextBox>().First(t => AutomationProperties.GetName(t)!.StartsWith("Coordenadas"));
        campo.Text = "-120 200";
        campo.Focus();
        janela.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        await Esperar(janela, () => Textos(janela).Any(t => t.StartsWith("2 cópias têm outra versão deste lugar")));
        Assert.Equal(["Igual a hoje aqui", "Fixada, outra versão deste lugar", "Outra versão deste lugar", "Este lugar ainda não existia"], Nomes());
        Assert.Equal([.28, 1, 1, .28], Brilhos());
        Fotografar(janela, "lugar");

        // A marca continua ao escolher outra camada e quando a tela é refeita
        var marca = mapa.Marca;
        Camadas()[2].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await Esperar(janela, () => Textos(janela).Any(t => t.Contains("mudaram desde esta cópia")));
        Assert.Equal(marca, mapa.Marca);
        await central.Marcar(new ItemDaLista("Consolidado", mundo, Protecoes.Protegido, new(), [], true), f.Copias()[1], fixar: false);
        await Esperar(janela, () => !central.Ocupado && Nomes() is { Length: > 1 } nomes && nomes[1] == "Outra versão deste lugar");
        mapa = janela.GetVisualDescendants().OfType<DesenhoDoMapa>().Single();
        Assert.Equal(marca, mapa.Marca);
        janela.Width = janela.MinWidth;
        janela.Height = 1100;
        await Task.Delay(200);
        Fotografar(janela, "lugar-estreito");

        // Fora do explorado e texto que não é coordenada explicam, sem deixar marca
        campo = janela.GetVisualDescendants().OfType<TextBox>().First(t => AutomationProperties.GetName(t)!.StartsWith("Coordenadas"));
        foreach (var (texto, resposta) in new[] { ("90000 0", "Este lugar ainda não foi explorado"), ("minha casa", "Escreva dois números") })
        {
            campo.Text = texto;
            Clicar(Botao(janela, "Marcar"));
            await Esperar(janela, () => Textos(janela).Any(t => t.StartsWith(resposta)));
            Assert.Null(mapa.Marca);
            Assert.Equal(texto, campo.Text);
            Assert.Equal([1, 1, 1, 1], Brilhos());
        }
        campo.Text = "0 0";
        Clicar(Botao(janela, "Marcar"));
        await Esperar(janela, () => Brilhos()[0] < 1);
        Clicar(Botao(janela, "Tirar a marca"));
        Assert.Equal((null, "", 1.0), (mapa.Marca, campo.Text, Brilhos()[0]));
        Assert.Equal(originais[0], Nomes()[0]);
        janela.Close();
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task Lugar_marcado_nao_esconde_que_a_copia_esta_estragada() => Sessao.Dispatch<bool>(async () =>
    {
        var mundo = f.Mundo("Consolidado", regioes: 0);
        for (var i = 0; i < 3; i++)
        {
            Explorar(mundo, (uint)(1000 + i), i, 30);
            f.Copiar();
            Fabrica.Envelhecer(f.Copias().First(c => c.Data.Date == DateTime.Today), DateTime.Today.AddDays(i - 4).AddHours(20));
        }
        Explorar(mundo, 2000, 9, 30);
        var copias = f.Copias();
        Deposito.DoArquivo(copias[0].Arquivo)!.AnotarConferencia(copias[0].Nome, "dano", DateTime.Now);
        var janela = new JanelaPrincipal(Central());
        janela.Show();
        await Esperar(janela, () => Textos(janela).Any(t => t.Contains("chunks explorados")));
        Assert.Contains(Textos(janela), t => t.Contains("o que você jogou desde a anterior"));
        janela.GetVisualDescendants().OfType<TextBox>().First(t => AutomationProperties.GetName(t)!.StartsWith("Coordenadas")).Text = "0 0";
        Clicar(Botao(janela, "Marcar"));
        await Esperar(janela, () => Textos(janela).Any(t => t.Contains("A mais nova que não está estragada")));
        Assert.Contains("Estragada, outra versão deste lugar", Textos(janela));
        Assert.DoesNotContain(Textos(janela), t => t.Contains("o que você jogou desde a anterior"));
        Fotografar(janela, "lugar-estragada");
        janela.Close();
        return true;
    }, CancellationToken.None);
}
