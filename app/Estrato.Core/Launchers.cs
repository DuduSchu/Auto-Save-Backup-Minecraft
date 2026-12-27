using System.Text.Json;

namespace Estrato.Core;

/// <summary>Launchers conhecidos e onde cada um guarda os mundos no Windows.</summary>
public static class Launchers
{
    /// <summary>Nome dado às pastas que a pessoa adicionou por conta própria.</summary>
    public const string PastaAvulsa = "Outra pasta";

    public sealed record Launcher(string Nome, string[] Caminhos, string[] Processos);

    public static readonly Launcher[] Conhecidos =
    [
        new("Minecraft Launcher", [@"%APPDATA%\.minecraft\saves"], ["Minecraft", "MinecraftLauncher"]),
        new("CurseForge", [@"%USERPROFILE%\curseforge\minecraft\Instances\*\saves"], ["CurseForge"]),
        new("Prism Launcher", [@"%APPDATA%\PrismLauncher\instances\*\minecraft\saves", @"%APPDATA%\PrismLauncher\instances\*\.minecraft\saves"], ["prismlauncher"]),
        new("Modrinth App", [@"%APPDATA%\ModrinthApp\profiles\*\saves"], ["Modrinth App"]),
        new("ATLauncher", [@"%APPDATA%\ATLauncher\instances\*\saves"], ["ATLauncher"]),
        new("GDLauncher", [@"%APPDATA%\gdlauncher_carbon\data\instances\*\instance\saves"], ["GDLauncher"]),
        new("FTB App", [@"%LOCALAPPDATA%\.ftba\instances\*\saves"], ["FTB Electron App"]),
    ];

    public static string NomeDe(string caminho)
    {
        var completo = Environment.ExpandEnvironmentVariables(caminho);
        return Conhecidos.FirstOrDefault(l => l.Caminhos.Any(c =>
            Arquivos.MesmoCaminho(Environment.ExpandEnvironmentVariables(c), completo)))?.Nome ?? PastaAvulsa;
    }

    /// <summary>Procura mundos nos launchers instalados. Só o oficial já vem ativo; os outros a pessoa liga.</summary>
    public static List<Fonte> Procurar()
    {
        var achadas = new List<Fonte>();
        foreach (var l in Conhecidos)
            foreach (var caminho in l.Caminhos)
                if (l == Conhecidos[0] || Arquivos.Expandir(caminho).Count > 0)
                    achadas.Add(new Fonte { Nome = l.Nome, Caminho = caminho, Ativa = l == Conhecidos[0] });
        return achadas;
    }

    /// <summary>Junta à lista o que foi instalado depois, sem mexer no que a pessoa já escolheu.</summary>
    public static void Completar(Ajustes ajustes)
    {
        foreach (var nova in Procurar())
            if (!ajustes.Fontes.Any(f => Arquivos.MesmoCaminho(
                    Environment.ExpandEnvironmentVariables(f.Caminho), Environment.ExpandEnvironmentVariables(nova.Caminho))))
            {
                nova.Ativa = nova.Ativa && ajustes.Fontes.Count == 0;
                ajustes.Fontes.Add(nova);
            }
    }

    /// <summary>Programas que precisam estar fechados antes da cópia: só os launchers das pastas ativas.</summary>
    public static string[] ProcessosParaEsperar(Ajustes ajustes)
    {
        var nomes = ajustes.Fontes.Where(f => f.Ativa).Select(f => f.Nome).ToHashSet();
        return [.. Conhecidos.Where(l => nomes.Contains(l.Nome) || l == Conhecidos[0]).SelectMany(l => l.Processos)];
    }

    const string PastaDasCopias = "Backups Minecraft";

    /// <summary>Destas pastas, a que já tem cópias; se houver mais de uma, a da cópia mais nova.</summary>
    public static string? PastaComCopias(IEnumerable<string> lugares) =>
        lugares.Select(l => Path.Combine(l, PastaDasCopias)).Select(p => (Pasta: p, Achados: Reencontro.ComCopias(p)))
            .Where(p => p.Achados.Count > 0).OrderByDescending(p => p.Achados.Max(a => a.Nova)).FirstOrDefault().Pasta;

    /// <summary>
    /// Escolhe onde guardar as cópias: se alguma pasta já tem cópias, talvez de antes de formatar o Windows, continua nela.
    /// Senão, de preferência em um disco diferente do disco dos mundos.
    /// </summary>
    public static string SugerirDestino(string pastaDosMundos)
    {
        var discoDosMundos = Path.GetPathRoot(Path.GetFullPath(Environment.ExpandEnvironmentVariables(pastaDosMundos)));
        var documentos = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var (candidatos, lugares) = (new List<(string Raiz, long Livre)>(), new List<string> { documentos });
        foreach (var d in DriveInfo.GetDrives())
            try
            {
                // Google Drive aparece como disco fixo; fica para o backup em nuvem
                if (d.DriveType is not (DriveType.Fixed or DriveType.Removable) || !d.IsReady || Nuvens.PastaDoGoogleDrive(d.Name) is not null) continue;
                lugares.Add(d.Name);
                if (d.DriveType == DriveType.Fixed && !Arquivos.MesmoCaminho(d.Name, discoDosMundos!)) candidatos.Add((d.Name, d.AvailableFreeSpace));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        if (OperatingSystem.IsWindows() && PastaComCopias(lugares) is { } ja) return ja;
        var melhor = OperatingSystem.IsWindows() ? candidatos.OrderByDescending(c => c.Livre).FirstOrDefault().Raiz : null;
        return Path.Combine(melhor ?? documentos, PastaDasCopias);
    }
}
