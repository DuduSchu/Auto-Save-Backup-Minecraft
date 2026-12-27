using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Estrato.Core;

namespace Estrato;

/// <summary>
/// Cores e peças da janela. A ideia: cada cópia é uma camada de cobre, que nasce laranja
/// e vai oxidando até o verde com o passar dos dias.
/// </summary>
public static class Tema
{
    static SolidColorBrush Cor(string hex) => new(Color.Parse(hex));

    public static readonly IBrush Fundo = Cor("#25272E"), Lateral = Cor("#1C1E24"), Painel = Cor("#2F323B"), Realce = Cor("#3B3F4A"),
        Texto = Cor("#F1EEE8"), Apagado = Cor("#B4B3B3"), Cobre = Cor("#E88A5A"), Verdete = Cor("#5CB8A2"),
        Ouro = Cor("#EBC25A"), Perigo = Cor("#F0776A"), Tinta = Cor("#1B1410");

    public static readonly FontFamily Titulos = new("avares://Estrato/Fontes#Pixelify Sans"), Leitura = new("avares://Estrato/Fontes#Atkinson Hyperlegible");

    static readonly (double Dias, Color Cor)[] Oxidacao =
        [(0, Color.Parse("#E88A5A")), (2, Color.Parse("#BE8F6D")), (5, Color.Parse("#7DA688")), (12, Color.Parse("#4FA894"))];

    /// <summary>A cor do cobre conforme a idade da cópia.</summary>
    public static Color CorDaIdade(double dias)
    {
        for (var i = 1; i < Oxidacao.Length; i++)
            if (dias < Oxidacao[i].Dias)
            {
                var (a, b) = (Oxidacao[i - 1], Oxidacao[i]);
                var t = Math.Clamp((dias - a.Dias) / (b.Dias - a.Dias), 0, 1);
                return Color.FromRgb(M(a.Cor.R, b.Cor.R, t), M(a.Cor.G, b.Cor.G, t), M(a.Cor.B, b.Cor.B, t));
            }
        return Oxidacao[^1].Cor;
        static byte M(byte x, byte y, double t) => (byte)(x + (y - x) * t);
    }

    public static Color Tom(Color c, double f) =>
        Color.FromRgb((byte)Math.Clamp(c.R * f, 0, 255), (byte)Math.Clamp(c.G * f, 0, 255), (byte)Math.Clamp(c.B * f, 0, 255));

    /// <summary>A cor do estado da cópia; nada se ela está boa.</summary>
    public static IBrush? CorDa(Copia c) => c.Condicao switch { Condicao.Ilegivel or Condicao.Estragada => Perigo, Condicao.Boa => null, _ => Ouro };

    // ---------- Peças ----------

    public static TextBlock T(string texto, double tamanho = 15, IBrush? cor = null, bool forte = false) => new()
    {
        Text = texto, FontSize = tamanho, Foreground = cor ?? Texto, TextWrapping = TextWrapping.Wrap,
        FontWeight = forte ? FontWeight.Bold : FontWeight.Normal, LineHeight = tamanho * 1.4,
    };

    public static TextBlock Titulo(string texto, double tamanho = 28) => new()
    {
        Text = texto, FontSize = tamanho, FontFamily = Titulos, Foreground = Texto, TextTrimming = TextTrimming.CharacterEllipsis,
    };

    public static Button Botao(string texto, Func<Task> acao, string classe = "")
    {
        var b = new Button { Content = texto };
        if (classe != "") b.Classes.Add(classe);
        b.Click += async (_, _) => await acao();
        return b;
    }

    public static Button Botao(string texto, Action acao, string classe = "") => Botao(texto, () => { acao(); return Task.CompletedTask; }, classe);

    public static StackPanel Coluna(double espaco, params Control?[] itens) => Empilhar(Orientation.Vertical, espaco, itens);
    public static StackPanel Linha(double espaco, params Control?[] itens) => Empilhar(Orientation.Horizontal, espaco, itens);

    static StackPanel Empilhar(Orientation o, double espaco, Control?[] itens)
    {
        var p = new StackPanel { Orientation = o, Spacing = espaco };
        p.Children.AddRange(itens.OfType<Control>());
        return p;
    }

    public static WrapPanel Quebra(params Control?[] itens)
    {
        var p = new WrapPanel { ItemSpacing = 8, LineSpacing = 8 };
        p.Children.AddRange(itens.OfType<Control>());
        return p;
    }

    public static Border Caixa(Control dentro, double margem = 20, IBrush? fundo = null) =>
        new() { Child = dentro, Padding = new Thickness(margem), Background = fundo ?? Painel, CornerRadius = new CornerRadius(4) };

    public static T Em<T>(this T c, int coluna = 0, int linha = 0) where T : Control { Grid.SetColumn(c, coluna); Grid.SetRow(c, linha); return c; }
    public static T Margem<T>(this T c, double e, double t, double d, double b) where T : Control { c.Margin = new Thickness(e, t, d, b); return c; }
    public static T Descrito<T>(this T c, string nome) where T : Control { AutomationProperties.SetName(c, nome); return c; }

    /// <summary>"Hoje, 19:39", "Ontem, 21:10" ou "20 de dezembro, 18:02".</summary>
    public static string Quando(DateTime d)
    {
        var dias = (DateTime.Today - d.Date).Days;
        var dia = dias switch { 0 => "Hoje", 1 => "Ontem", _ => d.ToString(d.Year == DateTime.Today.Year ? "d 'de' MMMM" : "d 'de' MMMM 'de' yyyy", Aplicativo.Brasil) };
        return $"{dia}, {d:HH:mm}";
    }

    /// <summary>Depois de "cópia de": "hoje às 19:39" ou "20 de dezembro às 18:02".</summary>
    public static string DiaEHora(DateTime d) => Quando(d).ToLower(Aplicativo.Brasil).Replace(",", " às");

    /// <summary>O mesmo dia dentro de uma frase: "hoje às 19:39" ou "em 20 de dezembro às 18:02".</summary>
    public static string NaFrase(DateTime d) => d.Date >= DateTime.Today.AddDays(-1) ? DiaEHora(d) : "em " + DiaEHora(d);

    // ---------- Figuras em pixels ----------

    /// <summary>Uma imagem feita ponto a ponto; ampliada sem suavizar, fica com cara de bloco.</summary>
    public static unsafe WriteableBitmap Pixels(int largura, int altura, Func<int, int, Color> cor)
    {
        var b = new WriteableBitmap(new PixelSize(largura, altura), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);
        using var f = b.Lock();
        for (var y = 0; y < altura; y++)
        {
            var linha = (uint*)(f.Address + y * f.RowBytes);
            for (var x = 0; x < largura; x++) linha[x] = cor(x, y).ToUInt32();
        }
        return b;
    }

    /// <summary>Número de 0 a 1 que é sempre o mesmo para a mesma posição.</summary>
    public static double Acaso(int semente, int x, int y)
    {
        var h = unchecked((uint)(semente * 374761393 + x * 668265263 + y * 2147483647));
        h = (h ^ (h >> 13)) * 1274126177;
        return ((h ^ (h >> 16)) & 0xFFFF) / 65535.0;
    }

    public static int Semente(string texto) => texto.Aggregate(17, (h, c) => unchecked(h * 31 + c));

    /// <summary>A imagem do mundo (icon.png) ou, se não houver, uma paisagem inventada a partir do nome.</summary>
    public static Image Figura(ItemDaLista item, double lado)
    {
        IImage? imagem = null;
        try
        {
            var arquivo = Path.Combine(item.Pasta, "icon.png");
            if (File.Exists(arquivo)) { using var f = Arquivos.Ler(arquivo); imagem = Bitmap.DecodeToWidth(f, 64, BitmapInterpolationMode.None); }
        }
        catch (Exception) { }   // imagem estragada: usa a inventada
        var s = Semente(item.Nome);
        var n = (uint)s;
        var (ceu, chao) = (CorDaIdade(n % 13), Tom(CorDaIdade(n / 13 % 13), .55));
        imagem ??= Pixels(16, 16, (x, y) => y > 8 + Math.Sin(x * (.3 + n % 5 * .1) + n % 7) * 2.4
            ? Tom(chao, .85 + Acaso(s, x, y) * .3) : Tom(ceu, 1.02 - y * .02));
        var i = new Image { Source = imagem, Width = lado, Height = lado, Opacity = item.Protecao == Protecoes.Fora ? .45 : 1 };
        RenderOptions.SetBitmapInterpolationMode(i, BitmapInterpolationMode.None);
        return i;
    }
}
