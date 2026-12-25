using Estrato.Core;
using Xunit;

namespace Estrato.Testes;

public sealed class TestesDaNuvem : IDisposable
{
    readonly Fabrica f = new();
    public void Dispose() => f.Dispose();

    string Pasta(params string[] partes) => Directory.CreateDirectory(Path.Combine([f.Raiz, .. partes])).FullName;

    [Fact]
    public void Acha_as_quatro_nuvens()
    {
        var (usuario, dados, disco) = (Pasta("usuario"), Pasta("dados"), Pasta("G"));
        var variaveis = new Dictionary<string, string> { ["USERPROFILE"] = usuario, ["APPDATA"] = Pasta("vazia"), ["LOCALAPPDATA"] = dados };
        List<Nuvem> Procurar() => Nuvens.Procurar(variaveis.GetValueOrDefault, [disco]);
        Assert.All(Procurar(), n => Assert.Null(n.Destino));

        var google = Pasta("G", "Meu Drive");
        var one = variaveis["OneDrive"] = Pasta("usuario", "OneDrive");
        var dropbox = Pasta("outro lugar", "Dropbox");
        Pasta("dados", "Dropbox");
        File.WriteAllText(Path.Combine(dados, "Dropbox", "info.json"), System.Text.Json.JsonSerializer.Serialize(new { personal = new { path = dropbox, host = 1 } }));
        var icloud = Pasta("usuario", "iCloudDrive");
        Assert.Equal([("Google Drive", google), ("OneDrive", one), ("Dropbox", dropbox), ("iCloud Drive", icloud)], Procurar().Select(n => (n.Nome, n.Pasta!)));
        Assert.Equal("OneDrive", Nuvens.De(Path.Combine(one, "Backups Minecraft"), Procurar())?.Nome);
        Assert.Null(Nuvens.De(f.Destino, Procurar()));
    }

    [Fact]
    public void Info_do_Dropbox_estragado_nao_atrapalha()
    {
        Pasta("dados", "Dropbox");
        File.WriteAllText(Path.Combine(f.Raiz, "dados", "Dropbox", "info.json"), "[1,");
        Assert.Null(Nuvens.Procurar(n => n == "APPDATA" ? Path.Combine(f.Raiz, "dados") : null, []).Single(n => n.Nome == "Dropbox").Pasta);
    }
}
