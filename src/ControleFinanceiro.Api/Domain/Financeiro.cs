namespace ControleFinanceiro.Api.Domain;

public interface IPertenceAoUsuario
{
    Guid UsuarioId { get; }
}

public class Conta : IPertenceAoUsuario
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid UsuarioId { get; set; }
    public Usuario Usuario { get; set; } = null!;

    public string Banco { get; set; } = string.Empty;
    /// <summary>Código COMPE do banco (ex.: 0260 Nubank, 0104 Caixa).</summary>
    public string? CodigoBanco { get; set; }
    public string Agencia { get; set; } = string.Empty;
    public string Numero { get; set; } = string.Empty;
    public TipoConta Tipo { get; set; } = TipoConta.ContaCorrente;
    /// <summary>Nome do titular (lido do extrato PDF). Ajuda a reconhecer transferências entre contas próprias.</summary>
    public string? Titular { get; set; }
    /// <summary>
    /// Só os 6 dígitos centrais do CPF do titular (ex.: "532337"), que os bancos já exibem mascarados (•••.532.337-••).
    /// Identifica transferências da família mesmo quando o banco abrevia o nome.
    /// </summary>
    public string? DocumentoParcial { get; set; }
    public string? Apelido { get; set; }
    public bool Ativa { get; set; } = true;
    public DateTime CriadoEm { get; set; } = DateTime.UtcNow;
}

public class Tag : IPertenceAoUsuario
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid UsuarioId { get; set; }
    public string Nome { get; set; } = string.Empty;
    public string? Cor { get; set; }

    public ICollection<Transacao> Transacoes { get; set; } = [];
}

/// <summary>
/// Movimento financeiro, sempre vindo de extrato importado. Débitos são os gastos (aba entrada_de_dados da planilha)
/// e créditos são as receitas (aba receita) — exceto os classificados como <see cref="ClassificacaoGasto.Transferencia"/>.
/// Crédito <see cref="ClassificacaoGasto.Recorrente"/> = receita fixa (salário), usada na projeção.
/// </summary>
public class Transacao : IPertenceAoUsuario
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid UsuarioId { get; set; }
    public Usuario Usuario { get; set; } = null!;

    public Guid? ContaId { get; set; }
    public Conta? Conta { get; set; }

    public Guid? ArquivoImportadoId { get; set; }
    public ArquivoImportado? ArquivoImportado { get; set; }

    public Guid? FinanciamentoId { get; set; }
    public Financiamento? Financiamento { get; set; }

    /// <summary>Outra ponta de uma transferência entre contas próprias (débito numa conta ⇄ crédito na outra).</summary>
    public Guid? TransferenciaParId { get; set; }
    /// <summary>O usuário desfez a transferência detectada: a conciliação automática não remarca esta linha.</summary>
    public bool IgnorarConciliacao { get; set; }

    public TipoTransacao Tipo { get; set; } = TipoTransacao.Debito;
    public DateOnly Data { get; set; }
    /// <summary>Mês de competência (sempre dia 1). Equivale às colunas ano/mes da planilha.</summary>
    public DateOnly Competencia { get; set; }

    public string Descricao { get; set; } = string.Empty;
    /// <summary>Texto original do extrato (MEMO do OFX / descrição do CSV).</summary>
    public string? DescricaoOriginal { get; set; }
    /// <summary>Item de despesa (ex.: "condominio santa paula"). Agrupa o gasto no dashboard e na projeção.</summary>
    public string? Categoria { get; set; }
    public ClassificacaoGasto Classificacao { get; set; } = ClassificacaoGasto.NaoClassificado;

    /// <summary>Sempre positivo; o sentido é dado por <see cref="Tipo"/>.</summary>
    public decimal Valor { get; set; }
    /// <summary>Coluna "checklist" da planilha.</summary>
    public bool Pago { get; set; }
    public bool ExcluirDaProjecao { get; set; }
    /// <summary>Identificador do banco (FITID do OFX / Identificador do CSV) — evita duplicidade.</summary>
    public string? IdExterno { get; set; }
    public string? Observacao { get; set; }

    public DateTime CriadoEm { get; set; } = DateTime.UtcNow;
    public DateTime? AtualizadoEm { get; set; }

    public ICollection<Tag> Tags { get; set; } = [];
}

public class ArquivoImportado : IPertenceAoUsuario
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid UsuarioId { get; set; }
    public Usuario Usuario { get; set; } = null!;

    public Guid ContaId { get; set; }
    public Conta Conta { get; set; } = null!;

    public string NomeArquivo { get; set; } = string.Empty;
    public FormatoArquivo Formato { get; set; }
    public string HashSha256 { get; set; } = string.Empty;
    public long TamanhoBytes { get; set; }
    public byte[] Conteudo { get; set; } = [];

    public DateOnly? PeriodoInicio { get; set; }
    public DateOnly? PeriodoFim { get; set; }
    public int QuantidadeLinhas { get; set; }
    public int QuantidadeDuplicadas { get; set; }
    public DateTime ImportadoEm { get; set; } = DateTime.UtcNow;

    public ICollection<Transacao> Transacoes { get; set; } = [];
}

public class Financiamento : IPertenceAoUsuario
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid UsuarioId { get; set; }
    public Usuario Usuario { get; set; } = null!;

    /// <summary>Conta de débito das parcelas.</summary>
    public Guid? ContaId { get; set; }
    public Conta? Conta { get; set; }

    public string Descricao { get; set; } = string.Empty;
    public string Instituicao { get; set; } = string.Empty;
    public string NumeroContrato { get; set; } = string.Empty;
    public SistemaAmortizacao Sistema { get; set; } = SistemaAmortizacao.Sac;
    public string? IndiceCorrecao { get; set; }

    public decimal ValorFinanciado { get; set; }
    public int PrazoContratadoMeses { get; set; }
    /// <summary>Taxa nominal anual em % (ex.: 6.0). A taxa mensal é nominal/12.</summary>
    public decimal TaxaJurosNominalAnual { get; set; }
    /// <summary>Taxa efetiva anual em % (informativa).</summary>
    public decimal TaxaJurosEfetivaAnual { get; set; }
    public DateOnly? DataContratacao { get; set; }
    public int? DiaVencimento { get; set; }

    /// <summary>
    /// Texto que identifica o pagamento da parcela no extrato (ex.: "CAIXA - HABITACAO" no boleto "GCI CAIXA - HABITACAO").
    /// Débitos com esse texto são vinculados ao financiamento automaticamente.
    /// </summary>
    public string? IdentificadorExtrato { get; set; }

    /// <summary>Seguros (MIP/DFI) e taxa de administração somados à parcela.</summary>
    public decimal EncargosMensais { get; set; }

    public decimal SaldoDevedor { get; set; }
    public int PrazoRestanteMeses { get; set; }
    public DateOnly DataReferenciaSaldo { get; set; }

    public bool Ativo { get; set; } = true;
    public DateTime CriadoEm { get; set; } = DateTime.UtcNow;
    public DateTime? AtualizadoEm { get; set; }

    public ICollection<FinanciamentoLancamento> Lancamentos { get; set; } = [];

    public decimal TaxaMensal => TaxaJurosNominalAnual / 100m / 12m;
}

/// <summary>Pagamento de parcela ou amortização extraordinária (1:N com Financiamento).</summary>
public class FinanciamentoLancamento
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid FinanciamentoId { get; set; }
    public Financiamento Financiamento { get; set; } = null!;

    public TipoLancamentoFinanciamento Tipo { get; set; }
    public ModoAmortizacao? Modo { get; set; }
    public DateOnly Data { get; set; }
    public int? NumeroParcela { get; set; }

    public decimal ValorPago { get; set; }
    public decimal ValorAmortizado { get; set; }
    public decimal ValorJuros { get; set; }
    public decimal ValorEncargos { get; set; }

    public decimal SaldoDevedorAnterior { get; set; }
    public decimal SaldoDevedorPosterior { get; set; }
    public int PrazoRestanteAnterior { get; set; }
    public int PrazoRestantePosterior { get; set; }
    /// <summary>Data de referência do saldo antes do lançamento (restaurada no estorno).</summary>
    public DateOnly DataReferenciaAnterior { get; set; }

    /// <summary>Gasto correspondente (débito no extrato), se vinculado.</summary>
    public Guid? TransacaoId { get; set; }
    public Transacao? Transacao { get; set; }

    public string? Observacao { get; set; }
    public DateTime CriadoEm { get; set; } = DateTime.UtcNow;
}

/// <summary>Linha de projeção futura. Recriada a cada execução do endpoint de projeção.</summary>
public class ProjecaoMensal : IPertenceAoUsuario
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid UsuarioId { get; set; }
    public Guid ExecucaoId { get; set; }

    public DateOnly Competencia { get; set; }
    public TipoProjecao Tipo { get; set; }
    public OrigemProjecao Origem { get; set; }
    public string Descricao { get; set; } = string.Empty;
    public ClassificacaoGasto? Classificacao { get; set; }
    public Guid? FinanciamentoId { get; set; }

    public decimal ValorBase { get; set; }
    public decimal FatorInflacao { get; set; }
    public decimal Valor { get; set; }

    public int AnoBase { get; set; }
    /// <summary>Último mês completo usado como base (a média recorrente usa os 3 meses até ele).</summary>
    public DateOnly? BaseAte { get; set; }
    public decimal TaxaInflacaoAnual { get; set; }
    public DateTime GeradoEm { get; set; } = DateTime.UtcNow;
}
