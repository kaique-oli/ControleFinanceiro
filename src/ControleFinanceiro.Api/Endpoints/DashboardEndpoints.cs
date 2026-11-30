using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ControleFinanceiro.Api.Auth;
using ControleFinanceiro.Api.Data;
using ControleFinanceiro.Api.Domain;
using ControleFinanceiro.Api.Services;
using Microsoft.EntityFrameworkCore;
using ConciliacaoServiceAlias = ControleFinanceiro.Api.Services.Importacao.ConciliacaoService;

namespace ControleFinanceiro.Api.Endpoints;

public record ProjecaoRequest(
    [Range(-10, 100)] decimal TaxaInflacaoAnual,
    [Range(2000, 2100)] int? AnoBase = null,
    [Range(1, 30)] int Anos = 10,
    bool IncluirReceitas = true,
    bool ReajustarReceitas = true);

public record ItemValor(string Item, decimal Valor, int Quantidade);

public record ResumoDashboard(
    int Ano, int? Mes,
    decimal ReceitaTotal, decimal DespesaTotal, decimal Saldo, string Situacao,
    decimal DespesaPaga, decimal DespesaPendente, int GastosNaoClassificados,
    IEnumerable<ItemValor> DespesasPorCategoria,
    IEnumerable<ItemValor> DespesasPorClassificacao,
    IEnumerable<ItemValor> DespesasPorTag,
    IEnumerable<ItemValor> ReceitasPorItem,
    decimal SaldoDevedorFinanciamentos,
    Escopo Escopo,
    IEnumerable<ResumoMembro> PorMembro);

public record ResumoMembro(Guid UsuarioId, string Nome, decimal Receita, decimal Despesa, decimal Saldo);

public record EvolucaoMensal(int Ano, int Mes, decimal Receita, decimal Despesa, decimal Saldo, decimal SaldoAcumulado);

/// <summary><c>Eu</c>: só os dados do usuário. <c>Familia</c>: soma de todos os membros da família dele.</summary>
public enum Escopo { Eu, Familia }

public static class DashboardEndpoints
{
    /// <summary>Usuários cobertos pelo escopo (transferências entre membros já são Transferencia, então somar não duplica).</summary>
    private static async Task<List<Guid>> Usuarios(ClaimsPrincipal u, Escopo? escopo, ConciliacaoServiceAlias svc, CancellationToken ct) =>
        escopo == Escopo.Familia ? await svc.MembrosAsync(u.UsuarioId(), ct) : [u.UsuarioId()];

    public static void MapDashboard(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/dashboard").WithTags("Dashboard").RequireAuthorization();

        g.MapGet("/resumo", async (ClaimsPrincipal u, AppDbContext db, ConciliacaoServiceAlias svc, int? ano, int? mes, Escopo? escopo,
            TimeProvider relogio, CancellationToken ct) =>
        {
            if (Comum.ValidarMes(ano, mes) is { } erro) return erro;
            var uids = await Usuarios(u, escopo, svc, ct);
            var a = ano ?? relogio.GetLocalNow().Year;

            var gastosQ = db.Transacoes.AsNoTracking().Where(t => uids.Contains(t.UsuarioId) && t.Tipo == TipoTransacao.Debito
                                                                  && t.Classificacao != ClassificacaoGasto.Transferencia);
            var receitasQ = db.Transacoes.AsNoTracking().Where(t => uids.Contains(t.UsuarioId) && t.Tipo == TipoTransacao.Credito
                                                                    && t.Classificacao != ClassificacaoGasto.Transferencia);
            if (mes is not null)
            {
                var c = Comum.Competencia(a, mes.Value);
                gastosQ = gastosQ.Where(t => t.Competencia == c);
                receitasQ = receitasQ.Where(r => r.Competencia == c);
            }
            else
            {
                gastosQ = gastosQ.Where(t => t.Competencia.Year == a);
                receitasQ = receitasQ.Where(r => r.Competencia.Year == a);
            }

            var gastos = await gastosQ
                .Select(t => new { t.UsuarioId, t.Valor, t.Pago, t.Classificacao, Chave = t.Categoria ?? t.Descricao, Tags = t.Tags.Select(x => x.Nome).ToList() })
                .ToListAsync(ct);
            var receitas = await receitasQ.Select(r => new { r.UsuarioId, Descricao = r.Categoria ?? r.Descricao, r.Valor }).ToListAsync(ct);
            var saldoDevedor = await db.Financiamentos.Where(f => uids.Contains(f.UsuarioId) && f.Ativo).SumAsync(f => (decimal?)f.SaldoDevedor, ct) ?? 0;
            var nomes = await db.Users.Where(x => uids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Nome, ct);

            var despesa = gastos.Sum(x => x.Valor);
            var receita = receitas.Sum(x => x.Valor);
            var saldo = receita - despesa;

            static IEnumerable<ItemValor> Agrupar<T>(IEnumerable<T> itens, Func<T, string> chave, Func<T, decimal> valor) =>
                itens.GroupBy(x => chave(x).Trim().ToLowerInvariant())
                    .Select(x => new ItemValor(chave(x.First()).Trim(), x.Sum(valor), x.Count()))
                    .OrderByDescending(x => x.Valor);

            return Results.Ok(new ResumoDashboard(
                a, mes, receita, despesa, saldo, saldo < 0 ? "Saldo negativo" : "Saldo positivo",
                gastos.Where(x => x.Pago).Sum(x => x.Valor), gastos.Where(x => !x.Pago).Sum(x => x.Valor),
                gastos.Count(x => x.Classificacao == ClassificacaoGasto.NaoClassificado),
                Agrupar(gastos, x => x.Chave, x => x.Valor),
                Agrupar(gastos, x => x.Classificacao.ToString(), x => x.Valor),
                Agrupar(gastos.SelectMany(x => (x.Tags.Count == 0 ? ["(sem tag)"] : x.Tags).Select(t => new { Tag = t, x.Valor })), x => x.Tag, x => x.Valor),
                Agrupar(receitas, x => x.Descricao, x => x.Valor),
                saldoDevedor,
                escopo ?? Escopo.Eu,
                uids.Select(id =>
                {
                    var r = receitas.Where(x => x.UsuarioId == id).Sum(x => x.Valor);
                    var d = gastos.Where(x => x.UsuarioId == id).Sum(x => x.Valor);
                    return new ResumoMembro(id, nomes.GetValueOrDefault(id, "?"), r, d, r - d);
                }).OrderBy(x => x.Nome).ToList()));
        }).WithSummary("Receita × despesa do ano ou mês (escopo=Eu|Familia), com quebras por categoria, classificação, tag, item de receita e membro");

        g.MapGet("/evolucao", async (ClaimsPrincipal u, AppDbContext db, ConciliacaoServiceAlias svc, int? ano, Escopo? escopo,
            TimeProvider relogio, CancellationToken ct) =>
        {
            var uids = await Usuarios(u, escopo, svc, ct);
            var a = ano ?? relogio.GetLocalNow().Year;

            var despesas = await db.Transacoes.AsNoTracking()
                .Where(t => uids.Contains(t.UsuarioId) && t.Tipo == TipoTransacao.Debito && t.Classificacao != ClassificacaoGasto.Transferencia
                            && t.Competencia.Year == a)
                .GroupBy(t => t.Competencia.Month).Select(x => new { Mes = x.Key, Valor = x.Sum(t => t.Valor) })
                .ToDictionaryAsync(x => x.Mes, x => x.Valor, ct);
            var receitas = await db.Transacoes.AsNoTracking()
                .Where(r => uids.Contains(r.UsuarioId) && r.Tipo == TipoTransacao.Credito && r.Classificacao != ClassificacaoGasto.Transferencia
                            && r.Competencia.Year == a)
                .GroupBy(r => r.Competencia.Month).Select(x => new { Mes = x.Key, Valor = x.Sum(r => r.Valor) })
                .ToDictionaryAsync(x => x.Mes, x => x.Valor, ct);

            decimal acumulado = 0;
            var meses = Enumerable.Range(1, 12).Select(m =>
            {
                var r = receitas.GetValueOrDefault(m);
                var d = despesas.GetValueOrDefault(m);
                acumulado += r - d;
                return new EvolucaoMensal(a, m, r, d, r - d, acumulado);
            }).ToList();
            return Results.Ok(meses);
        }).WithSummary("Receita, despesa e saldo de cada mês do ano (equivalente à tabela da planilha_dinamica)");

        g.MapGet("/anos", async (ClaimsPrincipal u, AppDbContext db, ConciliacaoServiceAlias svc, Escopo? escopo, CancellationToken ct) =>
        {
            var uids = await Usuarios(u, escopo, svc, ct);
            var anos = await db.Transacoes.Where(t => uids.Contains(t.UsuarioId)).Select(t => t.Competencia.Year)
                .Distinct().OrderBy(x => x).ToListAsync(ct);
            return Results.Ok(anos);
        }).WithSummary("Anos com lançamentos (para filtros do front)");

        // ------------------------------------------------------------ Projeção 10 anos
        g.MapPost("/projecao", async (ProjecaoRequest req, ClaimsPrincipal u, ProjecaoService svc, CancellationToken ct) =>
            Results.Ok(await svc.RecalcularAsync(u.UsuarioId(),
                new ParametrosProjecao(req.TaxaInflacaoAnual, req.AnoBase, req.Anos, req.IncluirReceitas, req.ReajustarReceitas), ct)))
            .WithSummary("Apaga as projeções futuras e recalcula os próximos 10 anos: recorrentes pela média dos últimos 3 meses completos, " +
                         "anuais (IPTU…) no mesmo mês de cada ano, pontuais não se repetem; corrigido pela inflação informada (% a.a.)");

        g.MapGet("/projecao", async (ClaimsPrincipal u, ProjecaoService svc, CancellationToken ct) =>
            await svc.ObterAsync(u.UsuarioId(), ct) is { } r ? Results.Ok(r) : Results.NotFound())
            .WithSummary("Última projeção calculada (resumo anual e mensal)");

        g.MapGet("/projecao/itens", async (ClaimsPrincipal u, AppDbContext db, [Range(2000, 2100)] int ano, int? mes,
            OrigemProjecao? origem, CancellationToken ct) =>
        {
            if (Comum.ValidarMes(ano, mes) is { } erro) return erro;
            var uid = u.UsuarioId();
            var q = db.Projecoes.AsNoTracking().Where(p => p.UsuarioId == uid && p.Competencia.Year == ano);
            if (mes is not null) q = q.Where(p => p.Competencia.Month == mes);
            if (origem is not null) q = q.Where(p => p.Origem == origem);
            var itens = await q.OrderBy(p => p.Competencia).ThenBy(p => p.Tipo).ThenByDescending(p => p.Valor)
                .Select(p => new { p.Competencia, p.Tipo, p.Origem, p.Descricao, p.Classificacao, p.FinanciamentoId, p.ValorBase, p.FatorInflacao, p.Valor })
                .ToListAsync(ct);
            return Results.Ok(itens);
        }).WithSummary("Detalhe das linhas projetadas de um ano/mês");
    }
}
