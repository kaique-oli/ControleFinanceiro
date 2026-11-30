using ControleFinanceiro.Api.Data;
using ControleFinanceiro.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace ControleFinanceiro.Api.Endpoints;

public record Paginado<T>(IReadOnlyList<T> Itens, int Pagina, int TamanhoPagina, int Total);

public record TagResponse(Guid Id, string Nome, string? Cor);

public static class Comum
{
    public static DateOnly Competencia(int ano, int mes) => new(ano, mes, 1);
    public static DateOnly Competencia(DateOnly data) => new(data.Year, data.Month, 1);

    public static (int pagina, int tamanho) Normalizar(int? pagina, int? tamanho) =>
        (Math.Max(pagina ?? 1, 1), Math.Clamp(tamanho ?? 50, 1, 500));

    public static IResult? ValidarMes(int? ano, int? mes)
    {
        if (mes is not null && (mes < 1 || mes > 12))
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["mes"] = ["Mês deve estar entre 1 e 12."] });
        if (mes is not null && ano is null)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["ano"] = ["Informe o ano junto com o mês."] });
        return null;
    }

    /// <summary>Busca tags do usuário pelo nome, criando as que não existirem.</summary>
    public static async Task<List<Tag>> ResolverTagsAsync(AppDbContext db, Guid usuarioId, IEnumerable<string>? nomes, CancellationToken ct)
    {
        var lista = (nomes ?? []).Select(n => n.Trim()).Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (lista.Count == 0) return [];

        var minusculas = lista.Select(n => n.ToLower()).ToList();
        var existentes = await db.Tags.Where(t => t.UsuarioId == usuarioId && minusculas.Contains(t.Nome.ToLower())).ToListAsync(ct);
        foreach (var nome in lista.Where(n => !existentes.Any(e => e.Nome.Equals(n, StringComparison.OrdinalIgnoreCase))))
        {
            var nova = new Tag { UsuarioId = usuarioId, Nome = nome.Length > 60 ? nome[..60] : nome };
            db.Tags.Add(nova);
            existentes.Add(nova);
        }
        return existentes;
    }

    public static TagResponse ParaResponse(this Tag t) => new(t.Id, t.Nome, t.Cor);
}
