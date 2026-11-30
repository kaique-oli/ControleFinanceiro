using ControleFinanceiro.Api.Data;
using ControleFinanceiro.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace ControleFinanceiro.Api.Services;

public record ParametrosProjecao(
    decimal TaxaInflacaoAnual,
    int? AnoBase = null,
    int Anos = 10,
    bool IncluirReceitas = true,
    bool ReajustarReceitas = true);

public record ProjecaoAnual(int Ano, decimal Despesas, decimal Receitas, decimal Saldo, decimal DespesasFinanciamentos, decimal DespesasAnuais);

public record ProjecaoMensalResumo(DateOnly Competencia, decimal Despesas, decimal Receitas, decimal Saldo);

public record ResultadoProjecao(
    Guid ExecucaoId,
    DateTime GeradoEm,
    int AnoBase,
    DateOnly? BaseAte,
    int MesesBaseComDados,
    decimal TaxaInflacaoAnual,
    DateOnly Inicio,
    DateOnly Fim,
    int LinhasGeradas,
    int ItensEncerrados,
    decimal GastosEventuaisMensal,
    IReadOnlyList<ProjecaoAnual> PorAno,
    IReadOnlyList<ProjecaoMensalResumo> PorMes);

/// <summary>
/// Projeção de N anos (padrão 10) a partir do comportamento recente — base = últimos 12 meses completos.
/// <list type="bullet">
/// <item><b>Recorrente / investimento / cartão</b> (gastos) e <b>receita Recorrente</b>: média dos <b>últimos 3 meses completos</b>,
///   todo mês. Reflete aumentos de salário e dívidas já quitadas — item que não aparece nesses 3 meses é considerado encerrado.</item>
/// <item><b>Anual</b> (IPTU, taxa do lixo, IPVA): repetido no mesmo mês de cada ano com o último valor pago.</item>
/// <item><b>Pontual</b> (gastos e receitas únicos — notebook, rescisão): o item não se repete. Mas, como todo mês há algum gasto<br/>
///   eventual, entra uma linha <b>Gastos eventuais</b> = média mensal dos gastos pontuais dos últimos 3 meses. Receitas pontuais ficam fora (prudência).</item>
/// <item><b>Financiamentos ativos</b>: tabela SAC/Price a partir do saldo atual, sem inflação (TR não considerada).
///   Lançamentos ligados a um financiamento ficam fora da média para não contar duas vezes.</item>
/// </list>
/// Valores corrigidos pela inflação a cada ano (receitas opcionalmente). A cada execução as projeções futuras são recriadas.
/// </summary>
public class ProjecaoService(AppDbContext db, TimeProvider relogio)
{
    private const int MesesRecentes = 3;

    public async Task<ResultadoProjecao> RecalcularAsync(Guid usuarioId, ParametrosProjecao p, CancellationToken ct)
    {
        var hoje = DateOnly.FromDateTime(relogio.GetLocalNow().DateTime);
        var mesAtual = new DateOnly(hoje.Year, hoje.Month, 1);
        // base termina no último mês completo (o mês corrente ainda está incompleto)
        var baseFim = p.AnoBase is int ano && new DateOnly(ano, 12, 1) < mesAtual ? new DateOnly(ano, 12, 1) : mesAtual.AddMonths(-1);
        var janelaIni = baseFim.AddMonths(-(MesesRecentes - 1));
        var baseIni = baseFim.AddMonths(-11);

        var inicio = mesAtual.AddMonths(1);
        var fim = inicio.AddMonths(p.Anos * 12 - 1);
        var taxa = p.TaxaInflacaoAnual / 100m;
        var execucao = Guid.CreateVersion7();
        var geradoEm = DateTime.UtcNow;

        var lancamentos = await db.Transacoes.AsNoTracking()
            .Where(t => t.UsuarioId == usuarioId && t.Competencia >= baseIni && t.Competencia <= baseFim
                        && !t.ExcluirDaProjecao && t.FinanciamentoId == null
                        && t.Classificacao != ClassificacaoGasto.Transferencia)
            .Select(t => new { t.Tipo, t.Competencia, Chave = t.Categoria ?? t.Descricao, t.Classificacao, t.Valor })
            .ToListAsync(ct);

        var linhas = new List<ProjecaoMensal>();
        var encerrados = 0;
        var pontuaisRecentes = 0m;

        decimal Fator(DateOnly c) => (decimal)Math.Pow((double)(1 + taxa), c.Year - baseFim.Year);

        ProjecaoMensal Linha(DateOnly comp, TipoProjecao tipo, OrigemProjecao origem, string desc, decimal valorBase, decimal fator,
            ClassificacaoGasto? classif = null, Guid? financiamentoId = null) => new()
        {
            UsuarioId = usuarioId,
            ExecucaoId = execucao,
            Competencia = comp,
            Tipo = tipo,
            Origem = origem,
            Descricao = desc.Length > 250 ? desc[..250] : desc,
            Classificacao = classif,
            FinanciamentoId = financiamentoId,
            ValorBase = CalculadoraFinanciamento.Arredondar(valorBase),
            FatorInflacao = Math.Round(fator, 6),
            Valor = CalculadoraFinanciamento.Arredondar(valorBase * fator),
            AnoBase = baseFim.Year,
            BaseAte = baseFim,
            TaxaInflacaoAnual = p.TaxaInflacaoAnual,
            GeradoEm = geradoEm
        };

        foreach (var g in lancamentos.GroupBy(l => (l.Tipo, Chave: l.Chave.Trim().ToLowerInvariant())))
        {
            var ehReceita = g.Key.Tipo == TipoTransacao.Credito;
            if (ehReceita && !p.IncluirReceitas) continue;

            var recente = g.OrderByDescending(x => x.Competencia).First();
            var descricao = recente.Chave.Trim();
            var classificacao = recente.Classificacao; // a classificação mais recente vale (o usuário pode ter reclassificado)
            var tipo = ehReceita ? TipoProjecao.Receita : TipoProjecao.Despesa;
            Func<DateOnly, decimal> fator = ehReceita && !p.ReajustarReceitas ? _ => 1m : Fator;

            switch (classificacao)
            {
                case ClassificacaoGasto.Pontual:
                    if (!ehReceita) pontuaisRecentes += g.Where(x => x.Competencia >= janelaIni).Sum(x => x.Valor);
                    continue;

                case ClassificacaoGasto.Anual:
                {
                    // último valor de cada mês do calendário em que o item ocorreu nos últimos 12 meses
                    var porMes = g.GroupBy(x => x.Competencia.Month)
                        .ToDictionary(m => m.Key, m => m.GroupBy(x => x.Competencia).OrderByDescending(x => x.Key).First().Sum(x => x.Valor));
                    for (var c = inicio; c <= fim; c = c.AddMonths(1))
                        if (porMes.TryGetValue(c.Month, out var v))
                            linhas.Add(Linha(c, tipo, ehReceita ? OrigemProjecao.Receita : OrigemProjecao.Anual, descricao, v, fator(c), classificacao));
                    continue;
                }

                default:
                {
                    // receitas: só as marcadas como fixas; gastos: recorrente, investimento, cartão e não classificados
                    if (ehReceita && classificacao != ClassificacaoGasto.Recorrente) continue;
                    var somaRecente = g.Where(x => x.Competencia >= janelaIni).Sum(x => x.Valor);
                    if (somaRecente <= 0) { encerrados++; continue; } // não aparece nos últimos 3 meses: encerrado
                    var mensal = somaRecente / MesesRecentes;
                    for (var c = inicio; c <= fim; c = c.AddMonths(1))
                        linhas.Add(Linha(c, tipo, ehReceita ? OrigemProjecao.Receita : OrigemProjecao.Recorrente, descricao, mensal, fator(c), classificacao));
                    continue;
                }
            }
        }

        // ---- Gastos eventuais: os pontuais não se repetem um a um, mas todo mês há algum gasto eventual
        var eventuaisMensal = pontuaisRecentes / MesesRecentes;
        if (eventuaisMensal > 0)
            for (var c = inicio; c <= fim; c = c.AddMonths(1))
                linhas.Add(Linha(c, TipoProjecao.Despesa, OrigemProjecao.Pontual, "Gastos eventuais (média dos pontuais)", eventuaisMensal, Fator(c), ClassificacaoGasto.Pontual));

        // ---- Financiamentos (tabela de amortização a partir do saldo atual)
        var financiamentos = await db.Financiamentos.AsNoTracking()
            .Where(f => f.UsuarioId == usuarioId && f.Ativo && f.SaldoDevedor > 0)
            .ToListAsync(ct);
        foreach (var f in financiamentos)
        {
            var proxima = new DateOnly(f.DataReferenciaSaldo.Year, f.DataReferenciaSaldo.Month, 1).AddMonths(1);
            var tabela = CalculadoraFinanciamento.Simular(f.Sistema, f.SaldoDevedor, f.PrazoRestanteMeses, f.TaxaMensal, f.EncargosMensais, proxima);
            foreach (var parcela in tabela.Where(x => x.Competencia >= inicio && x.Competencia <= fim))
                linhas.Add(Linha(parcela.Competencia, TipoProjecao.Despesa, OrigemProjecao.Financiamento,
                    $"Financiamento {f.Descricao}", parcela.ValorParcela, 1m, ClassificacaoGasto.Investimento, f.Id));
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Projecoes.Where(x => x.UsuarioId == usuarioId && x.Competencia >= inicio).ExecuteDeleteAsync(ct);
        db.Projecoes.AddRange(linhas);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        var mesesComDados = lancamentos.Select(l => l.Competencia).Distinct().Count();
        return Resumir(execucao, geradoEm, baseFim.Year, baseFim, mesesComDados, p.TaxaInflacaoAnual, inicio, fim, linhas,
            encerrados, CalculadoraFinanciamento.Arredondar(eventuaisMensal));
    }

    public async Task<ResultadoProjecao?> ObterAsync(Guid usuarioId, CancellationToken ct)
    {
        var hoje = DateOnly.FromDateTime(relogio.GetLocalNow().DateTime);
        var inicio = new DateOnly(hoje.Year, hoje.Month, 1);
        var ultima = await db.Projecoes.AsNoTracking()
            .Where(x => x.UsuarioId == usuarioId && x.Competencia >= inicio)
            .OrderByDescending(x => x.GeradoEm)
            .FirstOrDefaultAsync(ct);
        if (ultima is null) return null;

        var linhas = await db.Projecoes.AsNoTracking()
            .Where(x => x.UsuarioId == usuarioId && x.ExecucaoId == ultima.ExecucaoId)
            .ToListAsync(ct);
        return Resumir(ultima.ExecucaoId, ultima.GeradoEm, ultima.AnoBase, ultima.BaseAte, 0, ultima.TaxaInflacaoAnual,
            linhas.Min(l => l.Competencia), linhas.Max(l => l.Competencia), linhas, 0,
            linhas.Where(l => l.Origem == OrigemProjecao.Pontual).Select(l => l.ValorBase).FirstOrDefault());
    }

    private static ResultadoProjecao Resumir(Guid execucao, DateTime geradoEm, int anoBase, DateOnly? baseAte, int mesesBase, decimal taxa,
        DateOnly inicio, DateOnly fim, List<ProjecaoMensal> linhas, int encerrados, decimal eventuais)
    {
        var porMes = linhas.GroupBy(l => l.Competencia).OrderBy(g => g.Key).Select(g =>
        {
            var d = g.Where(x => x.Tipo == TipoProjecao.Despesa).Sum(x => x.Valor);
            var r = g.Where(x => x.Tipo == TipoProjecao.Receita).Sum(x => x.Valor);
            return new ProjecaoMensalResumo(g.Key, d, r, r - d);
        }).ToList();

        var porAno = linhas.GroupBy(l => l.Competencia.Year).OrderBy(g => g.Key).Select(g =>
        {
            var d = g.Where(x => x.Tipo == TipoProjecao.Despesa).Sum(x => x.Valor);
            var r = g.Where(x => x.Tipo == TipoProjecao.Receita).Sum(x => x.Valor);
            return new ProjecaoAnual(g.Key, d, r, r - d,
                g.Where(x => x.Origem == OrigemProjecao.Financiamento).Sum(x => x.Valor),
                g.Where(x => x.Origem == OrigemProjecao.Anual).Sum(x => x.Valor));
        }).ToList();

        return new ResultadoProjecao(execucao, geradoEm, anoBase, baseAte, mesesBase, taxa, inicio, fim, linhas.Count,
            encerrados, eventuais, porAno, porMes);
    }
}
