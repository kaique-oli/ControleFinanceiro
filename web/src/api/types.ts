// Contratos da API (JSON camelCase; enums como string).

export type Classificacao = 'NaoClassificado' | 'Recorrente' | 'Pontual' | 'Anual' | 'Investimento' | 'CartaoCredito' | 'Transferencia'
export type TipoTransacao = 'Debito' | 'Credito'
export type TipoConta = 'ContaCorrente' | 'Poupanca' | 'CartaoCredito' | 'Investimento' | 'Outro'
export type Sistema = 'Sac' | 'Price'
export type ModoAmortizacao = 'ReduzirPrazo' | 'ReduzirParcela'
export type Escopo = 'Eu' | 'Familia'
export type OrigemProjecao = 'Recorrente' | 'Pontual' | 'Anual' | 'Financiamento' | 'Receita'

export interface Usuario {
  id: string
  nome: string
  email: string
  papeis: string[]
  bloqueado: boolean
  deveTrocarSenha: boolean
  familia: string | null
  /** Antes desta data os lançamentos vêm do histórico da planilha; extratos anteriores são ignorados. */
  inicioExtratos?: string | null
}

export interface TokenResponse {
  accessToken: string
  expiraEm: string
  refreshToken: string
  refreshExpiraEm: string
  usuario: Usuario
}

export interface Tag { id: string; nome: string; cor: string | null }

export interface Movimento {
  id: string
  tipo: TipoTransacao
  data: string
  ano: number
  mes: number
  descricao: string
  descricaoOriginal: string | null
  categoria: string | null
  classificacao: Classificacao
  valor: number
  pago: boolean
  excluirDaProjecao: boolean
  contaId: string | null
  conta: string | null
  arquivoImportadoId: string | null
  financiamentoId: string | null
  transferenciaParId: string | null
  observacao: string | null
  tags: Tag[]
}

export interface Paginado<T> { itens: T[]; pagina: number; tamanhoPagina: number; total: number }
export interface GastosResposta { valorTotal: number; resultado: Paginado<Movimento> }
export interface ReceitasResposta { total: number; itens: Movimento[] }
export interface CategoriaUso { categoria: string; quantidade: number; ultimoValor: number }

export interface EditarMovimento {
  descricao?: string | null
  categoria?: string | null
  classificacao?: Classificacao | null
  tags?: string[] | null
  ano?: number | null
  mes?: number | null
  excluirDaProjecao?: boolean | null
  financiamentoId?: string | null
  observacao?: string | null
  aplicarEmSemelhantes?: boolean
}

export interface Conta {
  id: string
  banco: string
  codigoBanco: string | null
  agencia: string
  numero: string
  tipo: TipoConta
  apelido: string | null
  ativa: boolean
  titular: string | null
}

export interface ItemValor { item: string; valor: number; quantidade: number }
export interface ResumoMembro { usuarioId: string; nome: string; receita: number; despesa: number; saldo: number }
export interface Resumo {
  ano: number
  mes: number | null
  receitaTotal: number
  despesaTotal: number
  saldo: number
  situacao: string
  despesaPaga: number
  despesaPendente: number
  gastosNaoClassificados: number
  despesasPorCategoria: ItemValor[]
  despesasPorClassificacao: ItemValor[]
  despesasPorTag: ItemValor[]
  receitasPorItem: ItemValor[]
  saldoDevedorFinanciamentos: number
  escopo: Escopo
  porMembro: ResumoMembro[]
}
export interface EvolucaoMensal { ano: number; mes: number; receita: number; despesa: number; saldo: number; saldoAcumulado: number }

export interface ProjecaoAnual { ano: number; despesas: number; receitas: number; saldo: number; despesasFinanciamentos: number; despesasAnuais: number }
export interface ProjecaoMensalResumo { competencia: string; despesas: number; receitas: number; saldo: number }
export interface ResultadoProjecao {
  execucaoId: string
  geradoEm: string
  anoBase: number
  baseAte: string | null
  mesesBaseComDados: number
  taxaInflacaoAnual: number
  inicio: string
  fim: string
  linhasGeradas: number
  itensEncerrados: number
  gastosEventuaisMensal: number
  porAno: ProjecaoAnual[]
  porMes: ProjecaoMensalResumo[]
}
export interface ProjecaoItem {
  competencia: string
  tipo: 'Despesa' | 'Receita'
  origem: OrigemProjecao
  descricao: string
  classificacao: Classificacao | null
  valorBase: number
  fatorInflacao: number
  valor: number
}

export interface ComposicaoParcela { juros: number; amortizacao: number; encargos: number; total: number }
export interface Lancamento {
  id: string
  tipo: 'Parcela' | 'AmortizacaoExtraordinaria'
  modo: ModoAmortizacao | null
  data: string
  numeroParcela: number | null
  valorPago: number
  valorAmortizado: number
  valorJuros: number
  valorEncargos: number
  saldoDevedorAnterior: number
  saldoDevedorPosterior: number
  prazoRestanteAnterior: number
  prazoRestantePosterior: number
  transacaoId: string | null
  observacao: string | null
}
export interface Financiamento {
  id: string
  descricao: string
  instituicao: string
  numeroContrato: string
  sistema: Sistema
  indiceCorrecao: string | null
  valorFinanciado: number
  prazoContratadoMeses: number
  taxaJurosNominalAnual: number
  taxaJurosEfetivaAnual: number
  taxaMensal: number
  dataContratacao: string | null
  diaVencimento: number | null
  encargosMensais: number
  saldoDevedor: number
  prazoRestanteMeses: number
  dataReferenciaSaldo: string
  contaId: string | null
  ativo: boolean
  identificadorExtrato: string | null
  percentualQuitado: number
  proximaParcela: ComposicaoParcela
  previsaoQuitacao: string | null
  jurosRestantesEstimados: number
  totalPago: number
  totalAmortizadoExtra: number
  lancamentos: Lancamento[] | null
}
export interface FinanciamentosResposta { saldoDevedorTotal: number; parcelaMensalTotal: number; itens: Financiamento[] }
export interface ParcelaSimulada {
  numero: number
  competencia: string
  saldoInicial: number
  juros: number
  amortizacao: number
  encargos: number
  valorParcela: number
  saldoFinal: number
}
export interface SimulacaoAmortizacao {
  valor: number
  modo: ModoAmortizacao
  prazoAtual: number
  novoPrazo: number
  parcelaAtual: number
  novaParcela: number
  jurosRestantesAtual: number
  jurosRestantesNovo: number
  economiaJuros: number
  quitacaoAtual: string | null
  novaQuitacao: string | null
}
export interface FinanciamentoRequest {
  descricao: string
  instituicao: string
  numeroContrato: string
  sistema: Sistema
  valorFinanciado: number
  prazoContratadoMeses: number
  taxaJurosNominalAnual: number
  taxaJurosEfetivaAnual: number
  saldoDevedor: number
  prazoRestanteMeses: number
  dataReferenciaSaldo: string
  encargosMensais?: number | null
  valorParcelaAtual?: number | null
  indiceCorrecao?: string | null
  dataContratacao?: string | null
  diaVencimento?: number | null
  contaId?: string | null
  ativo?: boolean
  identificadorExtrato?: string | null
}

export interface ArquivoImportado {
  id: string
  nomeArquivo: string
  formato: 'Ofx' | 'Csv' | 'Pdf' | 'Planilha'
  contaId: string
  conta: string
  periodoInicio: string | null
  periodoFim: string | null
  quantidadeLinhas: number
  quantidadeDuplicadas: number
  naoClassificadas: number
  totalDebitos: number
  totalCreditos: number
  importadoEm: string
}
export interface ResultadoImportacao {
  arquivoId: string
  contaId: string
  conta: string
  formato: string
  periodoInicio: string | null
  periodoFim: string | null
  linhasNoArquivo: number
  linhasImportadas: number
  debitos: number
  creditos: number
  duplicadasIgnoradas: number
  classificadasAutomaticamente: number
  transferenciasConciliadas: number
  transferenciasInternasSemPar: number
  anterioresAoInicioIgnoradas: number
  pagamentosFinanciamentoVinculados: number
  parcelasFinanciamentoRegistradas: number
}
export interface Transferencia {
  id: string
  tipo: TipoTransacao
  data: string
  valor: number
  descricao: string
  conta: string
  par: { id: string; data: string; descricao: string; conta: string; titular: string } | null
}

export interface ProblemDetails { title?: string; detail?: string; status?: number; errors?: Record<string, string[]>; codigo?: string }
