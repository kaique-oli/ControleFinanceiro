import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { RefreshCw } from 'lucide-react'
import { useState } from 'react'
import { api, ApiError, qs } from '../api/client'
import type { OrigemProjecao, ProjecaoItem, ResultadoProjecao } from '../api/types'
import { ChartCard, Colunas, Ranking, type Serie } from '../components/charts'
import { Alerta, Card, Carregando, Erro, Field, PageHeader, Stat, Vazio } from '../components/ui'
import { MESES, competencia, moeda } from '../lib/format'

const series: Serie[] = [
  { chave: 'receitas', nome: 'Receitas', cor: 'var(--series-1)' },
  { chave: 'despesas', nome: 'Despesas', cor: 'var(--series-2)' },
]

const ORIGENS: { valor: OrigemProjecao; rotulo: string; cor: string }[] = [
  { valor: 'Recorrente', rotulo: 'Gastos recorrentes', cor: 'var(--series-2)' },
  { valor: 'Anual', rotulo: 'Gastos anuais (IPTU…)', cor: 'var(--series-8)' },
  { valor: 'Pontual', rotulo: 'Gastos eventuais (média)', cor: 'var(--series-4)' },
  { valor: 'Financiamento', rotulo: 'Financiamentos', cor: 'var(--series-5)' },
  { valor: 'Receita', rotulo: 'Receitas fixas', cor: 'var(--series-1)' },
]

export function Projecao() {
  const qc = useQueryClient()
  const [taxa, setTaxa] = useState('4.5')
  const [reajustar, setReajustar] = useState(true)
  const [anoDetalhe, setAnoDetalhe] = useState<number | null>(null)
  const [mesDetalhe, setMesDetalhe] = useState<number | ''>('')

  const atual = useQuery({
    queryKey: ['projecao'],
    queryFn: async () => {
      try { return await api<ResultadoProjecao>('/api/dashboard/projecao') } catch (e) { if (e instanceof ApiError && e.status === 404) return null; throw e }
    },
  })
  const recalcular = useMutation({
    mutationFn: () => api<ResultadoProjecao>('/api/dashboard/projecao', {
      method: 'POST', body: { taxaInflacaoAnual: Number(taxa), anos: 10, incluirReceitas: true, reajustarReceitas: reajustar },
    }),
    onSuccess: (r) => { qc.setQueryData(['projecao'], r); void qc.invalidateQueries({ queryKey: ['projecao-itens'] }) },
  })

  const p = atual.data
  const ano = anoDetalhe ?? p?.porAno[1]?.ano ?? p?.porAno[0]?.ano ?? null
  const itens = useQuery({
    queryKey: ['projecao-itens', ano, mesDetalhe, p?.execucaoId],
    queryFn: () => api<ProjecaoItem[]>(`/api/dashboard/projecao/itens${qs({ ano, mes: mesDetalhe })}`),
    enabled: !!ano,
  })

  const porOrigem = ORIGENS.map((o) => ({
    ...o, total: (itens.data ?? []).filter((i) => i.origem === o.valor).reduce((s, i) => s + i.valor, 0),
  })).filter((o) => o.total > 0)
  const porItem = Object.values((itens.data ?? []).filter((i) => i.tipo === 'Despesa').reduce<Record<string, { item: string; valor: number }>>((acc, i) => {
    (acc[i.descricao] ??= { item: i.descricao, valor: 0 }).valor += i.valor
    return acc
  }, {})).sort((a, b) => b.valor - a.valor)

  const total10 = p?.porAno.reduce((s, a) => ({ r: s.r + a.receitas, d: s.d + a.despesas }), { r: 0, d: 0 })

  return (
    <>
      <PageHeader titulo="Projeção de 10 anos" descricao="Recorrentes pela média dos últimos 3 meses; anuais (IPTU) no mesmo mês de cada ano; gastos pontuais entram como uma média de gastos eventuais; financiamentos pela tabela de amortização. Tudo corrigido pela inflação." />

      <Card titulo="Parâmetros" descricao="Recalcular apaga as projeções futuras e gera de novo">
        <div className="toolbar" style={{ alignItems: 'flex-end' }}>
          <Field rotulo="Inflação esperada (% a.a.)">
            <input className="input" type="number" step="0.1" value={taxa} onChange={(e) => setTaxa(e.target.value)} style={{ width: 160 }} />
          </Field>
          <label className="check" style={{ height: 34 }}>
            <input type="checkbox" checked={reajustar} onChange={(e) => setReajustar(e.target.checked)} />Reajustar receitas pela inflação
          </label>
          <button className="btn primary" disabled={recalcular.isPending || taxa === ''} onClick={() => recalcular.mutate()}>
            <RefreshCw />{recalcular.isPending ? 'Calculando…' : 'Recalcular projeção'}
          </button>
        </div>
      </Card>

      <div style={{ height: 16 }} />
      <Erro erro={atual.error ?? recalcular.error} />
      {atual.isLoading ? <Carregando /> : !p ? (
        <div className="card"><Vazio>Nenhuma projeção calculada ainda. Informe a inflação esperada e clique em “Recalcular projeção”.</Vazio></div>
      ) : (
        <div className="stack">
          <Alerta tipo="info">
            Base: últimos 12 meses até {p.baseAte ? competencia(p.baseAte) : p.anoBase} (recorrentes = média dos 3 últimos) · inflação {p.taxaInflacaoAnual.toLocaleString('pt-BR')}% a.a. · gerada em {new Date(p.geradoEm).toLocaleString('pt-BR', { dateStyle: 'short', timeStyle: 'short' })}.
            Receitas projetadas são as classificadas como <strong>Recorrente</strong>.{p.itensEncerrados > 0 && <> {p.itensEncerrados} item(ns) sem lançamento nos últimos 3 meses foram considerados encerrados.</>}{p.gastosEventuaisMensal > 0 && <> Gastos pontuais não se repetem um a um; entram como gastos eventuais de {moeda(p.gastosEventuaisMensal)}/mês (média dos últimos 3 meses).</>}
          </Alerta>
          <div className="grid grid-3">
            <Stat rotulo="Receitas em 10 anos" swatch="var(--series-1)" valor={moeda(total10?.r)} />
            <Stat rotulo="Despesas em 10 anos" swatch="var(--series-2)" valor={moeda(total10?.d)} />
            <Stat rotulo="Saldo acumulado" valor={moeda((total10?.r ?? 0) - (total10?.d ?? 0))} />
          </div>

          <ChartCard titulo="Receitas e despesas por ano" series={series}
            grafico={<Colunas dados={p.porAno} x="ano" series={series} alto />}
            tabela={
              <table className="table">
                <thead><tr><th>Ano</th><th className="num">Receitas</th><th className="num">Despesas</th><th className="num">Financiamentos</th><th className="num">Anuais</th><th className="num">Saldo</th></tr></thead>
                <tbody>{p.porAno.map((a) => (
                  <tr key={a.ano}><td>{a.ano}</td><td className="num">{moeda(a.receitas)}</td><td className="num">{moeda(a.despesas)}</td>
                    <td className="num">{moeda(a.despesasFinanciamentos)}</td><td className="num">{moeda(a.despesasAnuais)}</td><td className="num">{moeda(a.saldo)}</td></tr>
                ))}</tbody>
              </table>
            } />

          <Card titulo="Detalhe" acoes={<>
            <select className="select" aria-label="Ano" value={ano ?? ''} onChange={(e) => setAnoDetalhe(Number(e.target.value))}>
              {p.porAno.map((a) => <option key={a.ano} value={a.ano}>{a.ano}</option>)}
            </select>
            <select className="select" aria-label="Mês" value={mesDetalhe} onChange={(e) => setMesDetalhe(e.target.value ? Number(e.target.value) : '')}>
              <option value="">Ano inteiro</option>
              {MESES.map((m, i) => <option key={m} value={i + 1}>{m}</option>)}
            </select>
          </>}>
            {itens.isLoading ? <Carregando /> : (
              <div className="grid grid-2">
                <div className="stack" style={{ gap: 10 }}>
                  <h3>Despesas por origem</h3>
                  <Ranking itens={porOrigem.filter((o) => o.valor !== 'Receita').map((o) => ({ item: o.rotulo, valor: o.total }))}
                    cor={(i) => ORIGENS.find((o) => o.rotulo === i)?.cor ?? 'var(--ink-muted)'} />
                </div>
                <div className="stack" style={{ gap: 10 }}>
                  <h3>Maiores despesas projetadas</h3>
                  <Ranking itens={porItem} cor="var(--series-2)" limite={10} />
                </div>
              </div>
            )}
          </Card>
        </div>
      )}
    </>
  )
}
