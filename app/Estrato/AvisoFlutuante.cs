using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using static Estrato.Tema;

namespace Estrato;

/// <summary>Aviso no canto da tela, no espírito das conquistas do jogo. Não rouba o foco do que a pessoa está fazendo.</summary>
public sealed class AvisoFlutuante : Window
{
    static readonly List<AvisoFlutuante> s_abertos = [];   // o mais antigo fica embaixo, no canto
    const int MaximoDeImportantes = 4;   // mais que isso não cabe em uma tela pequena; os outros continuam no Diário
    readonly bool _importante;
    readonly string _texto;

    public AvisoFlutuante(string titulo, string texto, bool importante, Action aoClicar)
    {
        (_importante, _texto) = (importante, texto);
        (Width, SizeToContent, WindowDecorations, Topmost, ShowActivated, ShowInTaskbar, CanResize) =
            (380, SizeToContent.Height, WindowDecorations.None, true, false, false, false);
        Title = titulo;
        Background = Lateral;
        var semente = Semente(titulo + texto);
        var cor = importante ? Color.Parse("#EBC25A") : CorDaIdade(0);
        var figura = new Image { Source = Pixels(8, 8, (x, y) => Tom(cor, .8 + Acaso(semente, x, y) * .4)), Width = 40, Height = 40, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top };
        RenderOptions.SetBitmapInterpolationMode(figura, Avalonia.Media.Imaging.BitmapInterpolationMode.None);
        var textos = Coluna(2, Titulo(titulo, 19), T(texto, 14, Apagado)).Margem(14, 0, 8, 0).Em(1);
        var fechar = Botao("Fechar", Close).Em(2);
        fechar.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top;
        fechar.IsVisible = importante;
        Content = new Border
        {
            Padding = new Thickness(16), Background = Brushes.Transparent, Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
            Child = new Grid { ColumnDefinitions = new("Auto,*,Auto"), Children = { figura, textos, fechar } },
        };
        ((Border)Content).PointerPressed += (_, _) => { Close(); aoClicar(); };
        Opened += (_, _) => Empilhar();
        SizeChanged += (_, _) => Empilhar();
        Closed += (_, _) => { s_abertos.Remove(this); Empilhar(); };
        if (!importante) DispatcherTimer.RunOnce(Close, TimeSpan.FromSeconds(7));
    }

    static void Empilhar()
    {
        double altura = 0;
        foreach (var a in s_abertos)
        {
            if ((a.Screens.ScreenFromWindow(a) ?? a.Screens.Primary) is not { } tela) continue;
            altura += a.Bounds.Height + 16;
            a.Position = new PixelPoint((int)(tela.WorkingArea.Right - (a.Bounds.Width + 16) * tela.Scaling), (int)(tela.WorkingArea.Bottom - altura * tela.Scaling));
        }
    }

    /// <summary>O problema passou: o aviso com este título não pode continuar na tela.</summary>
    public static void Fechar(string titulo) { foreach (var a in s_abertos.Where(a => a.Title == titulo).ToList()) a.Close(); }

    /// <summary>Um aviso comum dá lugar ao próximo. Um importante fica até a pessoa fechar, e os outros aparecem acima dele.</summary>
    public static AvisoFlutuante Mostrar(string titulo, string texto, bool importante, Action aoClicar)
    {
        foreach (var a in s_abertos.Where(a => !a._importante || a.Title == titulo && a._texto == texto).ToList()) a.Close();
        if (importante) foreach (var a in s_abertos.Where(a => a._importante).SkipLast(MaximoDeImportantes - 1).ToList()) a.Close();
        var novo = new AvisoFlutuante(titulo, texto, importante, aoClicar);
        s_abertos.Add(novo);
        novo.Show();
        return novo;
    }
}
