using System.Text.Json;

namespace Estrato.Core;

/// <summary>Um serviço de nuvem e a pasta dele neste computador; sem pasta = não encontrado.</summary>
public sealed record Nuvem(string Nome, string? Pasta)
{
    /// <summary>Onde as cópias ficam dentro da nuvem.</summary>
    public string? Destino => Pasta is null ? null : Path.Combine(Pasta, "Backups Minecraft");
}

/// <summary>
/// Acha a pasta que o aplicativo de cada nuvem cria no Windows. O Estrato só grava nessa pasta;
/// quem envia para a internet é o próprio aplicativo da nuvem.
/// </summary>
public static class Nuvens
{
    /// <summary>Procura os quatro serviços, sempre na mesma ordem. Os parâmetros existem para os testes.</summary>
    public static List<Nuvem> Procurar(Func<string, string?>? variavel = null, IEnumerable<string>? discos = null)
    {
        variavel ??= Environment.GetEnvironmentVariable;
        discos ??= OperatingSystem.IsWindows() ? DriveInfo.GetDrives().Select(d => d.Name) : [];
        string? Em(string nome, params string[] resto) =>
            variavel(nome) is { Length: > 0 } raiz && Path.Combine([raiz, .. resto]) is var pasta && Directory.Exists(pasta) ? pasta : null;

        return
        [
            // O Google Drive cria um disco só dele ou espelha os arquivos em uma pasta do usuário
            new("Google Drive", discos.Select(PastaDoGoogleDrive).FirstOrDefault(p => p is not null)
                ?? Em("USERPROFILE", "Meu Drive") ?? Em("USERPROFILE", "My Drive")),
            new("OneDrive", Em("OneDriveConsumer") ?? Em("OneDrive") ?? Em("OneDriveCommercial")),
            new("Dropbox", DoDropbox(variavel("APPDATA")) ?? DoDropbox(variavel("LOCALAPPDATA")) ?? Em("USERPROFILE", "Dropbox")),
            new("iCloud Drive", Em("USERPROFILE", "iCloudDrive") ?? Em("USERPROFILE", "iCloud Drive")),
        ];
    }

    /// <summary>De qual nuvem é esta pasta; nada se for uma pasta comum.</summary>
    public static Nuvem? De(string pasta, IEnumerable<Nuvem> nuvens) =>
        pasta == "" ? null : nuvens.FirstOrDefault(n => n.Pasta is not null && Arquivos.Dentro(pasta, n.Pasta));

    public static string? PastaDoGoogleDrive(string disco) =>
        new[] { "Meu Drive", "My Drive" }.Select(n => Path.Combine(disco, n)).FirstOrDefault(Directory.Exists);

    // O Dropbox anota a pasta escolhida pela pessoa em um arquivo info.json
    static string? DoDropbox(string? dados)
    {
        if (string.IsNullOrEmpty(dados)) return null;
        try
        {
            using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(dados, "Dropbox", "info.json")));
            foreach (var conta in new[] { "personal", "business" })
                if (json.RootElement.TryGetProperty(conta, out var c) && c.TryGetProperty("path", out var p)
                    && p.GetString() is { Length: > 0 } pasta && Directory.Exists(pasta)) return pasta;
        }
        catch (Exception e) when (e is IOException or JsonException or InvalidOperationException or UnauthorizedAccessException) { }
        return null;
    }
}
