using ControleFinanceiro.Api.Data;
using ControleFinanceiro.Api.Domain;
using ControleFinanceiro.Api.Services.Importacao;
using Microsoft.EntityFrameworkCore;

namespace ControleFinanceiro.Api.Services;

public class FinanciamentoService(AppDbContext db)
{
    /// <summary>Tolerância entre o valor pago no extrato e a parcela esperada (TR, seguros e arredondamentos).</summary>
    private const decimal Tolerancia = 0.15m;

    public static ComposicaoParcela Proxima(Financiamento f) =>
        CalculadoraFinanciamento.ProximaParcela(f.Sistema, f.SaldoDevedor, f.PrazoRestanteMeses, f.TaxaMensal, f.EncargosMensais);

    /// <summary>
    /// Registra o pagamento de uma parcela. Juros e amortização vêm do sistema do contrato quando não informados;
    /// se só o valor pago for conhecido (extrato), a diferença vai para encargos (seguros, taxa, TR).
    /// </summary>
    public static FinanciamentoLancamento RegistrarParcela(Financiamento f, DateOnly data, decimal? valorPago = null,
        decimal? amortizacao = null, decimal? juros = null, decimal? encargos = null, int? numeroParcela = null,
        Guid? transacaoId = null, string? observacao = null)
    {
        var calc = Proxima(f);
        var amort = Math.Min(amortizacao ?? calc.Amortizacao, f.SaldoDevedor);
        var j = juros ?? calc.Juros;
        var enc = encargos ?? (valorPago is not null ? Math.Max(0, valorPago.Value - amort - j) : f.EncargosMensais);

        var l = new FinanciamentoLancamento
        {
            Tipo = TipoLancamentoFinanciamento.Parcela,
            Data = data,
            NumeroParcela = numeroParcela ?? f.PrazoContratadoMeses - f.PrazoRestanteMeses + 1,
            ValorAmortizado = amort,
            ValorJuros = j,
            ValorEncargos = enc,
            ValorPago = valorPago ?? amort + j + enc,
            SaldoDevedorAnterior = f.SaldoDevedor,
            PrazoRestanteAnterior = f.PrazoRestanteMeses,
            TransacaoId = transacaoId,
            Observacao = observacao
        };
        f.SaldoDevedor = CalculadoraFinanciamento.Arredondar(f.SaldoDevedor - amort);
        f.PrazoRestanteMeses = f.SaldoDevedor <= 0 ? 0 : f.PrazoRestanteMeses - 1;
        Finalizar(f, l, data);
        return l;
    }

    public static void Finalizar(Financiamento f, FinanciamentoLancamento l, DateOnly data)
    {
        l.SaldoDevedorPosterior = f.SaldoDevedor;
        l.PrazoRestantePosterior = f.PrazoRestanteMeses;
        l.DataReferenciaAnterior = f.DataReferenciaSaldo;
        f.Lancamentos.Add(l);
        if (data > f.DataReferenciaSaldo) f.DataReferenciaSaldo = data;
        if (f.SaldoDevedor <= 0) f.Ativo = false;
        f.AtualizadoEm = DateTime.UtcNow;
    }

    /// <summary>
    /// Vincula débitos importados aos financiamentos: a descrição contém o <see cref="Financiamento.IdentificadorExtrato"/>
    /// e o valor está a até 15% da parcela esperada (com dois contratos, vence o mais próximo; no máximo um por mês).
    /// Pagamentos posteriores à data de referência do saldo também registram a parcela e atualizam o saldo devedor.
    /// </summary>
    public async Task<(int Vinculados, int ParcelasRegistradas)> VincularExtratosAsync(Guid usuarioId, CancellationToken ct)
    {
        var financiamentos = await db.Financiamentos.Include(f => f.Lancamentos)
            .Where(f => f.UsuarioId == usuarioId && f.IdentificadorExtrato != null)
            .ToListAsync(ct);
        if (financiamentos.Count == 0) return (0, 0);

        var linhas = await db.Transacoes
            .Where(t => t.UsuarioId == usuarioId && t.Tipo == TipoTransacao.Debito && t.FinanciamentoId == null
                        && t.ArquivoImportadoId != null && t.ArquivoImportado!.Formato != FormatoArquivo.Planilha
                        && (t.Classificacao == ClassificacaoGasto.NaoClassificado || t.Classificacao == ClassificacaoGasto.Investimento))
            .OrderBy(t => t.Data)
            .ToListAsync(ct);

        var ocupados = (await db.Transacoes
                .Where(t => t.UsuarioId == usuarioId && t.FinanciamentoId != null)
                .Select(t => new { Id = t.FinanciamentoId!.Value, t.Competencia })
                .ToListAsync(ct))
            .Select(x => (x.Id, x.Competencia)).ToHashSet();

        int vinculados = 0, parcelas = 0;
        foreach (var t in linhas)
        {
            var descricao = Contas.Normalizar(t.DescricaoOriginal ?? t.Descricao);
            var escolhido = financiamentos
                .Where(f => descricao.Contains(Contas.Normalizar(f.IdentificadorExtrato)) && !ocupados.Contains((f.Id, t.Competencia)))
                .Select(f => (f, esperado: ValorEsperado(f)))
                .Where(x => x.esperado > 0 && Math.Abs(t.Valor - x.esperado) / x.esperado <= Tolerancia)
                .OrderBy(x => Math.Abs(t.Valor - x.esperado))
                .Select(x => x.f)
                .FirstOrDefault();
            if (escolhido is null) continue;

            t.FinanciamentoId = escolhido.Id;
            t.Classificacao = ClassificacaoGasto.Investimento;
            t.Categoria ??= $"financiamento {escolhido.Descricao}".ToLowerInvariant();
            t.AtualizadoEm = DateTime.UtcNow;
            ocupados.Add((escolhido.Id, t.Competencia));
            vinculados++;

            if (escolhido.Ativo && escolhido.SaldoDevedor > 0 && t.Data > escolhido.DataReferenciaSaldo)
            {
                RegistrarParcela(escolhido, t.Data, valorPago: t.Valor, transacaoId: t.Id,
                    observacao: "Registrada automaticamente a partir do extrato");
                parcelas++;
            }
        }

        if (vinculados > 0) await db.SaveChangesAsync(ct);
        return (vinculados, parcelas);
    }

    /// <summary>Parcela esperada; para contrato já quitado usa o último valor pago.</summary>
    private static decimal ValorEsperado(Financiamento f) =>
        f.SaldoDevedor > 0 ? Proxima(f).Total : f.Lancamentos.OrderByDescending(l => l.Data).Select(l => l.ValorPago).FirstOrDefault();
}
