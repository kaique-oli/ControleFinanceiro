using System.Security.Claims;
using ControleFinanceiro.Api.Auth;
using ControleFinanceiro.Api.Data;
using ControleFinanceiro.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace ControleFinanceiro.Api.Endpoints;

/// <summary>
/// Receitas = créditos dos extratos importados (não há lançamento manual), exceto transferências entre contas próprias
/// e movimentações de investimento classificadas como <c>Transferencia</c>.
/// Classifique como <c>Recorrente</c> as receitas fixas (salário, aluguel recebido) — elas entram na projeção.
/// </summary>
public static class ReceitasEndpoints
{
    public static void MapReceitas(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/receitas").WithTags("Receitas").RequireAuthorization();

        g.MapGet("/", async (ClaimsPrincipal u, AppDbContext db, CancellationToken ct,
            int? ano, int? mes, ClassificacaoGasto? classificacao, string? categoria, string? tag, Guid? contaId,
            string? busca, bool? incluirTransferencias) =>
        {
            if (Comum.ValidarMes(ano, mes) is { } erro) return erro;
            var q = db.Transacoes.AsNoTracking().Where(x => x.UsuarioId == u.UsuarioId() && x.Tipo == TipoTransacao.Credito);
            q = Movimentos.Filtrar(q, ano, mes, classificacao, categoria, tag, contaId, busca, incluirTransferencias ?? false);

            var itens = await Movimentos.Projetar(q.OrderByDescending(x => x.Data).ThenByDescending(x => x.Valor)).ToListAsync(ct);
            return Results.Ok(new { Total = itens.Sum(r => r.Valor), Itens = itens });
        }).WithSummary("Lista receitas (créditos dos extratos). Transferências ficam de fora, salvo incluirTransferencias=true");

        g.MapGet("/{id:guid}", async (Guid id, ClaimsPrincipal u, AppDbContext db, CancellationToken ct) =>
            await Movimentos.Projetar(db.Transacoes.AsNoTracking().Where(x => x.Id == id && x.UsuarioId == u.UsuarioId() && x.Tipo == TipoTransacao.Credito))
                .SingleOrDefaultAsync(ct) is { } r ? Results.Ok(r) : Results.NotFound());

        g.MapGet("/categorias", (ClaimsPrincipal u, AppDbContext db, CancellationToken ct) =>
            db.Transacoes.AsNoTracking().Where(x => x.UsuarioId == u.UsuarioId() && x.Tipo == TipoTransacao.Credito && x.Categoria != null)
                .GroupBy(x => x.Categoria!)
                .Select(x => new { Categoria = x.Key, Quantidade = x.Count(), UltimoValor = x.OrderByDescending(y => y.Data).Select(y => y.Valor).First() })
                .OrderBy(x => x.Categoria).ToListAsync(ct))
            .WithSummary("Categorias de receita já usadas (ex.: salario k, aluguel BH)");

        g.MapPut("/{id:guid}", (Guid id, ClassificarLinhaRequest req, ClaimsPrincipal u, AppDbContext db, CancellationToken ct) =>
            Movimentos.EditarAsync(id, req, u.UsuarioId(), db, TipoTransacao.Credito, ct))
            .WithSummary("Classifica/edita uma receita. Recorrente = receita fixa (projeção); Transferencia = não conta como receita");
    }
}
