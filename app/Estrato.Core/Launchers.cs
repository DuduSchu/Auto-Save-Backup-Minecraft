using System.Text.Json;

namespace Estrato.Core;

/// <summary>Launchers conhecidos e onde cada um guarda os mundos no Windows.</summary>
public static class Launchers
{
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
            Arquivos.MesmoCaminho(Environment.ExpandEnvironmentVariables(c), completo)))?.Nome ?? "Outra pasta";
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

    /// <summary>Escolhe onde guardar as cópias: de preferência, em um disco diferente do disco dos mundos.</summary>
    public static string SugerirDestino(string pastaDosMundos)
    {
        var discoDosMundos = Path.GetPathRoot(Path.GetFullPath(Environment.ExpandEnvironmentVariables(pastaDosMundos)));
        var candidatos = new List<(string Raiz, long Livre)>();
        foreach (var d in DriveInfo.GetDrives())
            try
            {
                // Google Drive aparece como disco fixo; fica para o segundo lugar
                if (d.DriveType == DriveType.Fixed && d.IsReady && !Arquivos.MesmoCaminho(d.Name, discoDosMundos!) && PastaDaNuvem(d.Name) is null)
                    candidatos.Add((d.Name, d.AvailableFreeSpace));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        var melhor = OperatingSystem.IsWindows() ? candidatos.OrderByDescending(c => c.Livre).FirstOrDefault().Raiz : null;
        return Path.Combine(melhor ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Backups Minecraft");
    }

    /// <summary>Acha o Google Drive para computador, que cria um disco com a pasta "Meu Drive".</summary>
    public static string? SugerirNuvem()
    {
        if (!OperatingSystem.IsWindows()) return null;
        foreach (var d in DriveInfo.GetDrives())
            if (PastaDaNuvem(d.Name) is { } pasta) return Path.Combine(pasta, "Backups Minecraft");
        return null;
    }

    static string? PastaDaNuvem(string raiz) =>
        new[] { "Meu Drive", "My Drive" }.Select(n => Path.Combine(raiz, n)).FirstOrDefault(Directory.Exists);
}
