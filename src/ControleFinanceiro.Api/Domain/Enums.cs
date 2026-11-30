namespace ControleFinanceiro.Api.Domain;

/// <summary>Classificação usada na planilha (coluna "recorrente" de entrada_de_dados).</summary>
public enum ClassificacaoGasto
{
    NaoClassificado = 0,
    /// <summary>Todo mês (ou quase): entra na projeção pela média dos últimos 3 meses.</summary>
    Recorrente = 1,
    /// <summary>Gasto/receita única (notebook, rescisão): não se repete na projeção.</summary>
    Pontual = 2,
    Investimento = 3,
    CartaoCredito = 4,
    Transferencia = 5,
    /// <summary>Uma vez por ano no mesmo mês (IPTU, taxa do lixo, IPVA): repete nesse mês na projeção.</summary>
    Anual = 6
}

public enum TipoTransacao
{
    Debito = 0,
    Credito = 1
}

public enum TipoConta
{
    ContaCorrente = 0,
    Poupanca = 1,
    CartaoCredito = 2,
    Investimento = 3,
    Outro = 9
}

public enum FormatoArquivo
{
    Ofx = 0,
    Csv = 1,
    Pdf = 2,
    /// <summary>Histórico importado da planilha antiga (financeiro gk.ods).</summary>
    Planilha = 3
}

public enum SistemaAmortizacao
{
    Sac = 0,
    Price = 1
}

public enum TipoLancamentoFinanciamento
{
    Parcela = 0,
    AmortizacaoExtraordinaria = 1
}

public enum ModoAmortizacao
{
    ReduzirPrazo = 0,
    ReduzirParcela = 1
}

public enum TipoProjecao
{
    Despesa = 0,
    Receita = 1
}

public enum OrigemProjecao
{
    Recorrente = 0,
    /// <summary>Legado: projeções antigas repetiam pontuais. Hoje pontuais não são projetados.</summary>
    Pontual = 1,
    Financiamento = 2,
    Receita = 3,
    /// <summary>Despesa/receita anual (IPTU…), no mesmo mês de cada ano.</summary>
    Anual = 4
}
