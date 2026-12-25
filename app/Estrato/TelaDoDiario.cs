using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Estrato.Core;
using static Estrato.Tema;

namespace Estrato;

/// <summary>O que o programa fez, em ordem de tempo.</summary>
public static class TelaDoDiario
{
    public static Control Criar(Central central)
    {
        var lista = Coluna(0);
        DateTime dia = default;
        foreach (var l in central.Diario.Ler())
        {
            if (l.Quando.Date != dia)
            {
                dia = l.Quando.Date;
                lista.Children.Add(Titulo(Quando(l.Quando).Split(',')[0], 20).Margem(0, 18, 0, 6));
            }
            var cor = l.Tipo switch { Diario.Tipo.Copia => Cobre, Diario.Tipo.Aviso => Ouro, Diario.Tipo.Erro => Perigo, _ => Realce };
            lista.Children.Add(new Grid
            {
                ColumnDefinitions = new("Auto,56,*"), Margin = new Thickness(0, 5),
                Children =
                {
                    new Border { Background = cor, Width = 10, Height = 10, Margin = new Thickness(0, 6, 12, 0), VerticalAlignment = VerticalAlignment.Top },
                    T($"{l.Quando:HH:mm}", 14, Apagado).Em(1), T(l.Texto, 15).Em(2),
                },
            });
        }
        if (lista.Children.Count == 0) lista.Children.Add(T("Ainda não aconteceu nada. As cópias e os avisos aparecem aqui.", 16, Apagado).Margem(0, 12, 0, 0));
        lista.MaxWidth = 760;
        lista.HorizontalAlignment = HorizontalAlignment.Left;
        return new ScrollViewer { Content = Coluna(0, Titulo("Diário", 34), lista).Margem(28, 24, 28, 20) };
    }
}
