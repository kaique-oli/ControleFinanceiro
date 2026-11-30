using System.Security.Claims;
using ControleFinanceiro.Api.Auth;
using ControleFinanceiro.Api.Data;
using ControleFinanceiro.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace ControleFinanceiro.Api.Endpoints;

public record PagoRequest(bool Pago);

/// <summary>Gastos = débitos dos extratos importados (não há lançamento manual).</summary>
public static class GastosEndpoints
{
    public static void MapGastos(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/gastos").WithTags("Gastos").RequireAuthorization();

        g.MapGet("/", async (ClaimsPrincipal u, AppDbContext db, CancellationToken ct,
            int? ano, int? mes, ClassificacaoGasto? classificacao, string? categoria, string? tag, Guid? contaId,
            bool? pago, string? busca, bool? incluirTransferencias, int? pagina, int? tamanhoPagina) =>
        {
            if (Comum.ValidarMes(ano, mes) is { } erro) return erro;
            var (p, t) = Comum.Normalizar(pagina, tamanhoPagina);

            var q = db.Transacoes.AsNoTracking().Where(x => x.UsuarioId == u.UsuarioId() && x.Tipo == TipoTransacao.Debito);
            q = Movimentos.Filtrar(q, ano, mes, classificacao, categoria, tag, contaId, busca, incluirTransferencias ?? false);
            if (pago is not null) q = q.Where(x => x.Pago == pago);

            var total = await q.CountAsync(ct);
            var soma = await q.SumAsync(x => (decimal?)x.Valor, ct) ?? 0;
            var itens = await Movimentos.Projetar(q.OrderByDescending(x => x.Data).ThenBy(x => x.Descricao).Skip((p - 1) * t).Take(t)).ToListAsync(ct);
            return Results.Ok(new { ValorTotal = soma, Resultado = new Paginado<MovimentoResponse>(itens, p, t, total) });
        }).WithSummary("Lista gastos (débitos dos extratos). Transferências entre contas ficam de fora, salvo incluirTransferencias=true");

        g.MapGet("/{id:guid}", async (Guid id, ClaimsPrincipal u, AppDbContext db, CancellationToken ct) =>
            await Movimentos.Projetar(db.Transacoes.AsNoTracking().Where(x => x.Id == id && x.UsuarioId == u.UsuarioId() && x.Tipo == TipoTransacao.Debito))
                .SingleOrDefaultAsync(ct) is { } r ? Results.Ok(r) : Results.NotFound());

        g.MapGet("/categorias", (ClaimsPrincipal u, AppDbContext db, CancellationToken ct) =>
            db.Transacoes.AsNoTracking().Where(x => x.UsuarioId == u.UsuarioId() && x.Tipo == TipoTransacao.Debito && x.Categoria != null)
                .GroupBy(x => x.Categoria!)
                .Select(x => new { Categoria = x.Key, Quantidade = x.Count(), UltimoValor = x.OrderByDescending(y => y.Data).Select(y => y.Valor).First() })
                .OrderBy(x => x.Categoria).ToListAsync(ct))
            .WithSummary("Categorias de gasto já usadas (para autocomplete no front)");

        g.MapPut("/{id:guid}", (Guid id, ClassificarLinhaRequest req, ClaimsPrincipal u, AppDbContext db, CancellationToken ct) =>
            Movimentos.EditarAsync(id, req, u.UsuarioId(), db, TipoTransacao.Debito, ct))
            .WithSummary("Classifica/edita um gasto (categoria, classificação, tags, competência). Valor e data vêm do extrato");

        g.MapPatch("/{id:guid}/pago", async (Guid id, PagoRequest req, ClaimsPrincipal u, AppDbContext db, CancellationToken ct) =>
            await db.Transacoes.Where(x => x.Id == id && x.UsuarioId == u.UsuarioId() && x.Tipo == TipoTransacao.Debito)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Pago, req.Pago).SetProperty(x => x.AtualizadoEm, DateTime.UtcNow), ct) == 0
                ? Results.NotFound() : Results.NoContent())
            .WithSummary("Marca/desmarca o checklist de conferência");
    }
}
