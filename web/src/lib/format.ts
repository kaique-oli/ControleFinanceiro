import type { Classificacao } from '../api/types'

const brl = new Intl.NumberFormat('pt-BR', { style: 'currency', currency: 'BRL' })
const brlCompacto = new Intl.NumberFormat('pt-BR', { style: 'currency', currency: 'BRL', notation: 'compact', maximumFractionDigits: 1 })
const numero = new Intl.NumberFormat('pt-BR', { maximumFractionDigits: 2 })

export const moeda = (v: number | null | undefined) => brl.format(v ?? 0)
export const moedaCompacta = (v: number) => (Math.abs(v) >= 10_000 ? brlCompacto.format(v) : brl.format(Math.round(v)).replace(/,00$/, ''))
export const num = (v: number) => numero.format(v)
export const pct = (v: number, casas = 1) => `${v.toLocaleString('pt-BR', { minimumFractionDigits: casas, maximumFractionDigits: casas })}%`

/** Datas ISO (yyyy-MM-dd) da API → dd/MM/yyyy sem deslocamento de fuso. */
export function data(iso: string | null | undefined) {
  if (!iso) return '—'
  const [a, m, d] = iso.slice(0, 10).split('-')
  return `${d}/${m}/${a}`
}

export const MESES = ['Janeiro', 'Fevereiro', 'Março', 'Abril', 'Maio', 'Junho', 'Julho', 'Agosto', 'Setembro', 'Outubro', 'Novembro', 'Dezembro']
export const MESES_CURTOS = ['jan', 'fev', 'mar', 'abr', 'mai', 'jun', 'jul', 'ago', 'set', 'out', 'nov', 'dez']

export function competencia(iso: string) {
  const [a, m] = iso.split('-')
  return `${MESES_CURTOS[Number(m) - 1]}/${a}`
}

export const CLASSIFICACOES: { valor: Classificacao; rotulo: string }[] = [
  { valor: 'NaoClassificado', rotulo: 'Não classificado' },
  { valor: 'Recorrente', rotulo: 'Recorrente' },
  { valor: 'Pontual', rotulo: 'Pontual (única)' },
  { valor: 'Anual', rotulo: 'Anual (IPTU…)' },
  { valor: 'Investimento', rotulo: 'Investimento' },
  { valor: 'CartaoCredito', rotulo: 'Cartão de crédito' },
  { valor: 'Transferencia', rotulo: 'Transferência' },
]

export const rotuloClassificacao = (c: string) => CLASSIFICACOES.find((x) => x.valor === c)?.rotulo ?? c

/**
 * Cor fixa por classificação (a cor segue a entidade, não a posição no ranking).
 * Slots 1 e 2 ficam reservados para Receita e Despesa — classificações usam 3+ para não se confundir com eles.
 */
export const corClassificacao: Record<Classificacao, string> = {
  Recorrente: 'var(--series-3)',
  Pontual: 'var(--series-4)',
  Anual: 'var(--series-8)',
  Investimento: 'var(--series-7)',
  CartaoCredito: 'var(--series-5)',
  Transferencia: 'var(--series-6)',
  NaoClassificado: 'var(--ink-muted)',
}

export const hojeIso = () => new Date().toISOString().slice(0, 10)
