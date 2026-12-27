using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Estrato.Core;
using static Estrato.Tema;

namespace Estrato;

/// <summary>
/// A textura de uma camada: cobre em pixels, na cor da idade da cópia. Desenhada por conta própria,
/// sem usar nenhuma imagem do jogo.
/// </summary>
public sealed class Camada : Control
{
    const int Ponto = 5;   // tamanho de cada "pixel" na tela
    readonly Copia? _copia;
    WriteableBitmap? _textura;
    PixelSize _feita;

    public Camada(Copia? copia) { _copia = copia; ClipToBounds = true; }

    public override void Render(DrawingContext c)
    {
        var tamanho = new PixelSize((int)Math.Ceiling(Bounds.Width / Ponto), (int)Math.Ceiling(Bounds.Height / Ponto));
        if (tamanho.Width < 1 || tamanho.Height < 1) return;
        if (_textura is null || _feita != tamanho) { _textura?.Dispose(); _textura = _copia is null ? Superficie(tamanho) : Cobre(tamanho, _copia); _feita = tamanho; }
        using (c.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.None }))
            c.DrawImage(_textura, new Rect(0, 0, tamanho.Width * Ponto, tamanho.Height * Ponto));
    }

    static WriteableBitmap Cobre(PixelSize t, Copia copia)
    {
        var s = Semente(copia.Nome);
        var cor = CorDaIdade((DateTime.Now - copia.Data).TotalDays);
        var ruim = !copia.Boa;
        return Pixels(t.Width, t.Height, (x, y) =>
        {
            var f = .9 + Acaso(s, x / 2, y) * .16 + Acaso(s + 1, x, y) * .06;
            // Contorno irregular entre as camadas, como em um corte de terreno
            if (y == 0) f *= 1.18; else if (y >= t.Height - 1 - (Acaso(s + 2, x / 2, 0) > .6 ? 1 : 0)) f *= .62;
            if (x == 0) f *= 1.1; else if (x >= t.Width - 1) f *= .7;
            if (copia.Fixada && x is >= 2 and <= 4 && y is >= 2 and <= 4) return Color.Parse(x == 3 && y == 3 ? "#FFF3C9" : "#EBC25A");   // rebite de ouro
            if (ruim)
            {
                // Rachadura: uma linha torta de cima a baixo
                var meio = t.Width / 2 + (int)((Acaso(s + 3, 0, y / 2) - .5) * t.Width * .5);
                if (Math.Abs(x - meio) <= (Acaso(s + 4, x, y) > .5 ? 1 : 0)) return Color.Parse("#17181C");
                f *= .72;
            }
            return Tom(cor, f);
        });
    }

    // O mundo como está agora: a superfície, acima de todas as cópias
    static WriteableBitmap Superficie(PixelSize t) => Pixels(t.Width, t.Height, (x, y) =>
    {
        var topo = (int)(Acaso(5, x / 3, 0) * 3);
        if (y < topo) return Colors.Transparent;
        var grama = y < topo + 2 + (Acaso(6, x, 0) > .5 ? 1 : 0);
        var f = .88 + Acaso(7, x, y) * .24;
        if (x == 0) f *= 1.1; else if (x >= t.Width - 1) f *= .7;
        return grama ? Tom(Color.Parse("#93BF72"), f) : Tom(Color.Parse("#7A6353"), f);
    });
}

/// <summary>Mapa do que já foi explorado: um ponto por chunk. Em cobre, o que mudou desde a cópia escolhida.</summary>
public sealed class DesenhoDoMapa : Control
{
    WriteableBitmap? _imagem;
    Enquadramento _quadro;
    Dimensao _dimensao;
    Lugar? _marca;

    /// <summary>A pessoa clicou neste lugar do mapa.</summary>
    public event Action<Lugar>? Apontou;

    public DesenhoDoMapa() { ClipToBounds = true; Cursor = new Cursor(StandardCursorType.Cross); }

    public Lugar? Marca { get => _marca; set { _marca = value; InvalidateVisual(); } }

    public void Mostrar(Mapa agora, Mapa? antes, Dimensao dimensao)
    {
        _imagem?.Dispose();
        (_imagem, _quadro) = agora.Regioes.Count == 0 ? (null, default) : Desenhar(agora, antes);
        _dimensao = dimensao;
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (_imagem is null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (_quadro.NoPonto(e.GetPosition(this), Bounds.Size, _dimensao) is not { } lugar) return;
        e.Handled = true;
        Apontou?.Invoke(lugar);
    }

    static unsafe (WriteableBitmap, Enquadramento) Desenhar(Mapa agora, Mapa? antes)
    {
        const int L = Regiao.Lado, Maximo = 1536;
        // Os limites do que foi explorado, em chunks
        int x0 = int.MaxValue, x1 = int.MinValue, z0 = int.MaxValue, z1 = int.MinValue;
        foreach (var (p, datas) in agora.Regioes)
            for (var i = 0; i < datas.Length; i++)
                if (datas[i] != 0)
                {
                    int x = p.X * L + i % L, z = p.Z * L + i / L;
                    (x0, x1, z0, z1) = (Math.Min(x0, x), Math.Max(x1, x), Math.Min(z0, z), Math.Max(z1, z));
                }
        // Viagens longas esticam o mapa: junta vários chunks em um ponto até caber
        long largo = (long)x1 - x0 + 1, alto = (long)z1 - z0 + 1;
        var passo = 1;
        while (largo / passo > Maximo || alto / passo > Maximo) passo *= 2;
        var b = new WriteableBitmap(new PixelSize(Math.Max(1, (int)(largo / passo)), Math.Max(1, (int)(alto / passo))), new Vector(96, 96),
            Avalonia.Platform.PixelFormat.Bgra8888, Avalonia.Platform.AlphaFormat.Unpremul);
        using var f = b.Lock();
        new Span<byte>((void*)f.Address, f.RowBytes * f.Size.Height).Clear();
        var (pedra, cobre) = (Color.Parse("#626878"), CorDaIdade(0));
        foreach (var (p, datas) in agora.Regioes)
        {
            var velhas = antes?.Regioes.GetValueOrDefault(p);
            for (var i = 0; i < datas.Length; i++)
            {
                if (datas[i] == 0) continue;
                int x = (int)(((long)p.X * L + i % L - x0) / passo), y = (int)(((long)p.Z * L + i / L - z0) / passo);
                if (x >= f.Size.Width || y >= f.Size.Height) continue;
                var ponto = (uint*)(f.Address + y * f.RowBytes) + x;
                var mudou = antes is not null && datas[i] != (velhas?[i] ?? 0);
                if (mudou || *ponto == 0) *ponto = Tom(mudou ? cobre : pedra, .9 + Acaso(3, x, y) * .2).ToUInt32();
            }
        }
        return (b, new Enquadramento(x0, z0, passo, b.PixelSize));
    }

    public override void Render(DrawingContext c)
    {
        if (_imagem is null) return;
        using (c.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = _quadro.Escala(Bounds.Size) >= 1 ? BitmapInterpolationMode.None : BitmapInterpolationMode.MediumQuality }))
            c.DrawImage(_imagem, _quadro.Desenho(Bounds.Size));
        if (_marca is not { } lugar || lugar.Dimensao != _dimensao) return;
        // Claro por dentro e escuro por fora: aparece sobre a pedra, o cobre e o fundo
        var marca = _quadro.Marca(lugar, Bounds.Size).Inflate(2);
        c.DrawRectangle(null, new Pen(Tinta, 6), marca);
        c.DrawRectangle(null, new Pen(Texto, 2.5), marca);
    }
}
