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
    static AvisoFlutuante? s_atual;

    public AvisoFlutuante(string titulo, string texto, bool importante, Action aoClicar)
    {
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
        Opened += (_, _) => Posicionar();
        SizeChanged += (_, _) => Posicionar();
        if (!importante) DispatcherTimer.RunOnce(Close, TimeSpan.FromSeconds(7));
    }

    void Posicionar()
    {
        if ((Screens.ScreenFromWindow(this) ?? Screens.Primary) is not { } tela) return;
        var escala = tela.Scaling;
        Position = new PixelPoint((int)(tela.WorkingArea.Right - (Bounds.Width + 16) * escala), (int)(tela.WorkingArea.Bottom - (Bounds.Height + 16) * escala));
    }

    public static void Mostrar(string titulo, string texto, bool importante, Action aoClicar)
    {
        s_atual?.Close();
        s_atual = new AvisoFlutuante(titulo, texto, importante, aoClicar);
        s_atual.Show();
    }
}
