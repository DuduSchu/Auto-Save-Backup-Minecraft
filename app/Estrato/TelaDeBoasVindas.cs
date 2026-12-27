using Avalonia;
using Avalonia.Controls;
using Estrato.Core;
using static Estrato.Tema;

namespace Estrato;

/// <summary>Primeira abertura: mostra o que foi encontrado e começa com um clique.</summary>
public sealed class TelaDeBoasVindas : UserControl
{
    readonly Central _central;
    readonly JanelaPrincipal _janela;
    readonly Ajustes _a;
    readonly TextBlock _destino = T("", 16, forte: true), _alerta = T("", 14, Ouro), _achados = T("", 16);

    public TelaDeBoasVindas(Central central, JanelaPrincipal janela)
    {
        (_central, _janela) = (central, janela);
        string? antiga = null;
        try { antiga = FerramentaAntiga.AcharConfig(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        _a = antiga is null ? new Ajustes() : Ajustes.DoConfigIni(antiga);
        Launchers.Completar(_a);
        if (_a.Destino == "") _a.Destino = Launchers.SugerirDestino(_a.Fontes[0].Caminho);

        List<Mundo> mundos;
        try { mundos = Mundos.Listar(_a); } catch (Exception e) when (Falha.Prevista(e)) { mundos = []; }
        var achei = mundos.Count switch
        {
            0 => "Ainda não achei mundos na pasta padrão do Minecraft Java. Assim que você criar um, ele entra na proteção.",
            1 => $"Achei 1 mundo: {mundos[0].Nome}.",
            <= 6 => $"Achei {mundos.Count} mundos: {string.Join(", ", mundos.Select(m => m.Nome))}.",
            _ => $"Achei {mundos.Count} mundos, entre eles {string.Join(", ", mundos.Take(5).Select(m => m.Nome))}.",
        };
        var outros = _a.Fontes.Where(f => !f.Ativa).Select(f => f.Nome).Distinct().ToList();
        if (outros.Count > 0) achei += $" Também há mundos de {string.Join(" e ", outros)}, que ficam de fora até você ligar em Ajustes.";

        var ligada = OperatingSystem.IsWindows() && FerramentaAntiga.Ligada;
        var conteudo = Coluna(22,
            Coluna(6, Titulo("Seus mundos, camada por camada", 36),
                T("O Estrato guarda uma cópia do seu mundo cada vez que você termina de jogar. Se algo der errado, você volta para o dia que quiser.", 17, Apagado)),
            Parte("Mundos", T(achei, 16)),
            Parte("Onde guardar as cópias", Linha(14, _destino, Botao("Trocar", Trocar)), _achados,
                T("Cada cópia é um arquivo .zip, guardado aqui em uma pasta com o nome do mundo. Não é preciso criar nada antes.", 14, Apagado), _alerta),
            Parte("Backup em nuvem", new EscolhaDaNuvem(_janela, _a.DestinoExtra, p => { _a.DestinoExtra = p; return Task.FromResult(true); })),
            antiga is null && !ligada ? null : Parte("Ferramenta anterior", T(
                (antiga is null ? "" : "Aproveitei a configuração dela, e as cópias já feitas continuam valendo. ") + "O Estrato assume a cópia automática e desliga o monitor antigo. Nenhum arquivo dela é apagado.", 16)),
            Coluna(10, Botao("Proteger meus mundos", Comecar, "copiar"),
                T("O programa se instala na sua conta do Windows, sem pedir administrador, e abre junto com o PC. Dá para mudar tudo em Ajustes.", 14, Apagado)));
        conteudo.MaxWidth = 640;
        conteudo.Margin = new Thickness(48, 40);
        // À esquerda, um corte de terreno com as idades do cobre
        var corte = new StackPanel { Background = Lateral, ClipToBounds = true };
        corte.Children.Add(new Camada(null) { Height = 90 });
        for (var i = 0; i < 9; i++)
        {
            var data = DateTime.Now.AddDays(-i * 1.4);
            corte.Children.Add(new Camada(new Copia { Arquivo = $"{i}.zip", Data = data, Fixada = i == 4 }) { Height = 70 + Acaso(9, i, 0) * 60 });
        }
        Content = new Grid { ColumnDefinitions = new("240,*"), Children = { corte, new ScrollViewer { Content = conteudo }.Em(1) } };
        MostrarDestino();
    }

    static Control Parte(string titulo, params Control[] itens) => Coluna(8, [Titulo(titulo, 21), .. itens]);

    void MostrarDestino()
    {
        _destino.Text = _a.Destino;
        var mesmo = Discos.MesmoDisco(_a.Destino, Environment.ExpandEnvironmentVariables(_a.Fontes[0].Caminho));
        _alerta.Text = "Esta pasta fica no mesmo disco do jogo. Se o disco falhar, perdem-se o mundo e as cópias. Se tiver outro disco, prefira ele.";
        _alerta.IsVisible = mesmo;
        _ = ProcurarCopias(_a.Destino);
    }

    // A pasta escolhida já tem cópias, talvez de antes de formatar o Windows? O disco pode demorar a acordar.
    async Task ProcurarCopias(string destino)
    {
        _achados.IsVisible = false;
        var nomes = (await Task.Run(() => Reencontro.ComCopias(destino))).Select(a => a.Nome).ToList();
        if (nomes.Count == 0 || destino != _a.Destino) return;
        _achados.Text = $"Achei cópias de {(nomes.Count == 1 ? "1 mundo" : $"{nomes.Count} mundos")} em {destino}: {string.Join(", ", nomes.Take(6))}{(nomes.Count > 6 ? " e outros" : "")}. O que não estiver no jogo pode voltar com um clique, depois de começar.";
        _achados.IsVisible = true;
    }

    async Task Trocar()
    {
        if (await _janela.EscolherPasta("Onde guardar as cópias") is not { } pasta) return;
        _a.Destino = pasta;
        MostrarDestino();
    }

    async Task Comecar()
    {
        IsEnabled = false;
        var deu = await _janela.Tentar("Ainda não deu para começar", async () =>
        {
            _a.Validar();
            await Task.Run(() =>
            {
                Directory.CreateDirectory(_a.Destino);
                // A pasta já tem cópias de antes, talvez de um Windows que foi formatado: guarda pelo menos os dias que já estão lá
                _a.DiasGuardados = Math.Max(_a.DiasGuardados, Limpeza.DiasJaGuardados(_a.Destino));
                _a.DiasNoExtra = Math.Max(_a.DiasNoExtra, Limpeza.DiasJaGuardados(_a.DestinoExtra));
                if (!OperatingSystem.IsWindows()) return;
                Instalacao.Instalar(Environment.ProcessPath!);
                Instalacao.IniciarComWindows(true);
                FerramentaAntiga.Desligar();
            });
            _a.Configurado = true;
            _central.Salvar(_a);
        });
        IsEnabled = true;
        if (!deu) return;
        _janela.Remontar();
        await _janela.OferecerReencontro();
        await _janela.Tentar("A primeira cópia não foi feita", async () =>
        {
            var r = await _central.Copiar(Motivo.Manual);
            if (r.FirstOrDefault(x => x.Situacao == Situacao.Falhou) is { } f) throw new Falha($"{f.Mundo.Nome}: {f.Texto}");
        });
    }
}
