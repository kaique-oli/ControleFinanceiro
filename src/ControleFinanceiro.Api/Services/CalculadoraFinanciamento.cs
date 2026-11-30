using ControleFinanceiro.Api.Domain;

namespace ControleFinanceiro.Api.Services;

public record ParcelaSimulada(
    int Numero,
    DateOnly Competencia,
    decimal SaldoInicial,
    decimal Juros,
    decimal Amortizacao,
    decimal Encargos,
    decimal ValorParcela,
    decimal SaldoFinal);

public record ComposicaoParcela(decimal Juros, decimal Amortizacao, decimal Encargos)
{
    public decimal Total => Juros + Amortizacao + Encargos;
}

/// <summary>
/// Cálculos de SAC e Price a partir do saldo devedor atual. Taxa mensal = nominal anual / 12
/// (padrão Caixa: 6% a.a. nominal ⇒ 0,5% a.m. ⇒ 6,1677% a.a. efetiva). Correção por TR não é considerada.
/// </summary>
public static class CalculadoraFinanciamento
{
    public static decimal Arredondar(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);

    /// <summary>Composição da próxima parcela (sem encargos alterados) dado saldo e prazo restante.</summary>
    public static ComposicaoParcela ProximaParcela(SistemaAmortizacao sistema, decimal saldo, int prazoRestante, decimal taxaMensal, decimal encargos)
    {
        if (saldo <= 0 || prazoRestante <= 0) return new ComposicaoParcela(0, 0, 0);

        var juros = Arredondar(saldo * taxaMensal);
        decimal amortizacao = sistema switch
        {
            SistemaAmortizacao.Sac => Arredondar(saldo / prazoRestante),
            SistemaAmortizacao.Price => Arredondar(Pmt(saldo, prazoRestante, taxaMensal) - juros),
            _ => throw new ArgumentOutOfRangeException(nameof(sistema))
        };
        if (prazoRestante == 1 || amortizacao > saldo) amortizacao = saldo;
        return new ComposicaoParcela(juros, amortizacao, encargos);
    }

    public static IReadOnlyList<ParcelaSimulada> Simular(
        SistemaAmortizacao sistema, decimal saldo, int prazoRestante, decimal taxaMensal, decimal encargos,
        DateOnly primeiraCompetencia, int? limiteMeses = null)
    {
        var parcelas = new List<ParcelaSimulada>();
        var n = 1;
        // Em Price a parcela é fixa; em SAC a amortização é fixa.
        var amortizacaoSac = sistema == SistemaAmortizacao.Sac && prazoRestante > 0 ? Arredondar(saldo / prazoRestante) : 0;
        var pmt = sistema == SistemaAmortizacao.Price && prazoRestante > 0 ? Arredondar(Pmt(saldo, prazoRestante, taxaMensal)) : 0;

        while (saldo > 0 && n <= prazoRestante && (limiteMeses is null || n <= limiteMeses))
        {
            var juros = Arredondar(saldo * taxaMensal);
            var amort = sistema == SistemaAmortizacao.Sac ? amortizacaoSac : pmt - juros;
            if (n == prazoRestante || amort > saldo) amort = saldo;
            var saldoFinal = Arredondar(saldo - amort);
            parcelas.Add(new ParcelaSimulada(n, primeiraCompetencia.AddMonths(n - 1), saldo, juros, amort, encargos,
                Arredondar(juros + amort + encargos), saldoFinal));
            saldo = saldoFinal;
            n++;
        }
        return parcelas;
    }

    /// <summary>
    /// Novo prazo após amortização extraordinária mantendo a parcela (Price) ou a amortização mensal (SAC).
    /// </summary>
    public static int PrazoAposAmortizacao(SistemaAmortizacao sistema, decimal saldoAntes, decimal saldoDepois, int prazoAntes, decimal taxaMensal)
    {
        if (saldoDepois <= 0) return 0;
        if (sistema == SistemaAmortizacao.Sac)
        {
            var amortMensal = saldoAntes / prazoAntes;
            return (int)Math.Ceiling(saldoDepois / amortMensal);
        }

        var pmt = (double)Pmt(saldoAntes, prazoAntes, taxaMensal);
        var i = (double)taxaMensal;
        if (i == 0) return (int)Math.Ceiling((double)saldoDepois / pmt);
        var n = -Math.Log(1 - i * (double)saldoDepois / pmt) / Math.Log(1 + i);
        return (int)Math.Ceiling(n);
    }

    public static decimal Pmt(decimal valorPresente, int n, decimal taxaMensal)
    {
        if (n <= 0) return 0;
        if (taxaMensal == 0) return valorPresente / n;
        var i = (double)taxaMensal;
        var fator = Math.Pow(1 + i, -n);
        return (decimal)((double)valorPresente * i / (1 - fator));
    }
}
