using System.Text.Json;

namespace Estrato.Core;

/// <summary>O que o programa fez, para a tela Diário. Uma linha por acontecimento.</summary>
public sealed class Diario(string arquivo)
{
    public enum Tipo { Info, Copia, Aviso, Erro }
    public sealed record Linha(DateTime Quando, Tipo Tipo, string Texto);

    readonly Lock _um = new();
    (Tipo, string) _ultima;

    public event Action? Mudou;

    public void Anotar(Tipo tipo, string texto)
    {
        lock (_um)
        {
            if (_ultima == (tipo, texto)) return;   // a mesma tentativa, repetida a cada minuto, aparece uma vez só
            _ultima = (tipo, texto);
            try   // uma falha no diário (disco cheio) não pode derrubar o programa
            {
                Directory.CreateDirectory(Path.GetDirectoryName(arquivo)!);
                if (File.Exists(arquivo) && new FileInfo(arquivo).Length > 1 << 20) File.Move(arquivo, arquivo + ".antigo", true);
                var linha = JsonSerializer.Serialize(new Linha(DateTime.Now, tipo, texto), Compacto) + "\n";
                File.AppendAllText(arquivo, Cortado() ? "\n" + linha : linha);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        Mudou?.Invoke();
    }

    // Uma queda de luz pode ter cortado a última linha: sem pular para a próxima, a linha nova se perderia junto com ela
    bool Cortado()
    {
        if (!File.Exists(arquivo)) return false;
        using var f = new FileStream(arquivo, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        if (f.Length == 0) return false;
        f.Seek(-1, SeekOrigin.End);
        return f.ReadByte() != '\n';
    }

    static readonly JsonSerializerOptions Compacto = new() { Encoder = Arquivos.Json.Encoder };

    /// <summary>As últimas linhas, da mais nova para a mais antiga.</summary>
    public List<Linha> Ler(int quantas = 200)
    {
        lock (_um)
        {
            var linhas = new List<Linha>();
            if (!File.Exists(arquivo)) return linhas;
            foreach (var texto in File.ReadLines(arquivo).TakeLast(quantas))
                try { if (JsonSerializer.Deserialize<Linha>(texto) is { } l) linhas.Add(l); }
                catch (JsonException) { }   // linha cortada por uma queda de luz
            linhas.Reverse();
            return linhas;
        }
    }
}
