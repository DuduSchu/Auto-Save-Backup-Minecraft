using Avalonia;
using Estrato.Core;

namespace Estrato;

/// <summary>
/// Onde cada chunk aparece na tela: a mesma conta serve para desenhar o mapa, a marca e entender o clique.
/// X0 e Z0 = o primeiro chunk; Passo = quantos chunks cada ponto da imagem junta.
/// </summary>
public readonly record struct Enquadramento(int X0, int Z0, int Passo, PixelSize Imagem)
{
    const double MenorMarca = 14;   // em um mapa muito reduzido, a marca ainda precisa ser vista

    public double Escala(Size tela)
    {
        var escala = Math.Min(tela.Width / Imagem.Width, tela.Height / Imagem.Height);
        return escala >= 1 ? Math.Min(8, Math.Floor(escala * 2) / 2) : escala;   // ampliação redonda, para os pontos ficarem parecidos
    }

    /// <summary>O retângulo da tela ocupado pelo mapa.</summary>
    public Rect Desenho(Size tela)
    {
        var escala = Escala(tela);
        var (l, a) = (Imagem.Width * escala, Imagem.Height * escala);
        return new(Math.Round((tela.Width - l) / 2), Math.Round((tela.Height - a) / 2), l, a);
    }

    /// <summary>O lugar embaixo deste ponto da tela, ou nada se for fora do mapa.</summary>
    public Lugar? NoPonto(Point ponto, Size tela, Dimensao dimensao)
    {
        var (desenho, escala) = (Desenho(tela), Escala(tela));
        int x = (int)Math.Floor((ponto.X - desenho.X) / escala), z = (int)Math.Floor((ponto.Y - desenho.Y) / escala);
        if (escala <= 0 || x < 0 || z < 0 || x >= Imagem.Width || z >= Imagem.Height) return null;
        return Lugar.EmVolta(dimensao, X0 + x * Passo, Z0 + z * Passo, Passo);
    }

    /// <summary>O quadrado da marca na tela.</summary>
    public Rect Marca(Lugar lugar, Size tela)
    {
        var (desenho, escala) = (Desenho(tela), Escala(tela) / Passo);
        var r = new Rect(desenho.X + (lugar.X0 - (double)X0) * escala, desenho.Y + (lugar.Z0 - (double)Z0) * escala,
            (lugar.X1 - lugar.X0 + 1) * escala, (lugar.Z1 - lugar.Z0 + 1) * escala);
        return r.Inflate(new Thickness(Math.Max(0, (MenorMarca - r.Width) / 2), Math.Max(0, (MenorMarca - r.Height) / 2)));
    }
}
