import { useQuery } from '@tanstack/react-query'
import { ArrowDownCircle, ArrowUpCircle, CircleAlert, TrendingDown, TrendingUp, User, Users } from 'lucide-react'
import { useState } from 'react'
import { Link } from 'react-router-dom'
import { api, qs } from '../api/client'
import type { Classificacao, Escopo, EvolucaoMensal, Resumo } from '../api/types'
import { useAuth } from '../auth/AuthContext'
import { ChartCard, Colunas, Ranking, TabelaValores, type Serie } from '../components/charts'
import { Card, Carregando, Erro, PageHeader, Segmented, Stat } from '../components/ui'
import { MESES, MESES_CURTOS, corClassificacao, moeda, rotuloClassificacao } from '../lib/format'

const RECEITA = 'var(--series-1)'
const DESPESA = 'var(--series-2)'
const seriesRD: Serie[] = [
  { chave: 'receita', nome: 'Receita', cor: RECEITA },
  { chave: 'despesa', nome: 'Despesa', cor: DESPESA },
]

export function Dashboard() {
  const { usuario } = useAuth()
  const agora = new Date()
  const [escopo, setEscopo] = useState<Escopo>('Eu')
  const [ano, setAno] = useState(agora.getFullYear())
  const [mes, setMes] = useState<number | ''>(agora.getMonth() + 1)
  const temFamilia = !!usuario?.familia

  const anos = useQuery({
    queryKey: ['anos', escopo],
    queryFn: () => api<number[]>(`/api/dashboard/anos${qs({ escopo })}`),
  })
  const resumo = useQuery({
    queryKey: ['resumo', escopo, ano, mes],
    queryFn: () => api<Resumo>(`/api/dashboard/resumo${qs({ escopo, ano, mes })}`),
  })
  const evolucao = useQuery({
    queryKey: ['evolucao', escopo, ano],
    queryFn: () => api<EvolucaoMensal[]>(`/api/dashboard/evolucao${qs({ escopo, ano })}`),
  })

  const opcoesAno = Array.from(new Set([...(anos.data ?? []), agora.getFullYear()])).sort((a, b) => b - a)
  const r = resumo.data
  const periodo = mes ? `${MESES[mes - 1]} de ${ano}` : `${ano}`
  const positivo = (r?.saldo ?? 0) >= 0

  return (
    <>
      <PageHeader titulo="Dashboard" descricao={escopo === 'Familia' ? `Visão da ${usuario?.familia} · ${periodo}` : `Seus lançamentos · ${periodo}`}>
        <Segmented rotulo="Escopo" valor={escopo} onChange={setEscopo} opcoes={[
          { valor: 'Eu', rotulo: 'Eu', icone: <User /> },
          { valor: 'Familia', rotulo: 'Família', icone: <Users />, desabilitado: !temFamilia, dica: temFamilia ? undefined : 'Você não está em uma família' },
        ]} />
        <select className="select" aria-label="Ano" value={ano} onChange={(e) => setAno(Number(e.target.value))}>
          {opcoesAno.map((a) => <option key={a} value={a}>{a}</option>)}
        </select>
        <select className="select" aria-label="Mês" value={mes} onChange={(e) => setMes(e.target.value ? Number(e.target.value) : '')}>
          <option value="">Ano inteiro</option>
          {MESES.map((m, i) => <option key={m} value={i + 1}>{m}</option>)}
        </select>
      </PageHeader>

      <Erro erro={resumo.error} />
      {resumo.isLoading || !r ? <Carregando /> : (
        <div className="stack">
          <div className="grid grid-4">
            <div className="card stat span-2">
              <span className="stat-label">Saldo do período</span>
              <div className="hero">
                <span className="hero-value">{moeda(r.saldo)}</span>
                <span className={`badge ${positivo ? 'good' : 'bad'}`}>
                  {positivo ? <TrendingUp size={14} /> : <TrendingDown size={14} />}{r.situacao}
                </span>
              </div>
              <span className="stat-note">Receitas menos despesas · transferências entre contas da família não contam</span>
            </div>
            <Stat rotulo="Receitas" swatch={RECEITA} valor={moeda(r.receitaTotal)}
              nota={<><ArrowDownCircle size={13} /> créditos dos extratos</>} />
            <Stat rotulo="Despesas" swatch={DESPESA} valor={moeda(r.despesaTotal)}
              nota={<><ArrowUpCircle size={13} /> débitos dos extratos</>} />
          </div>

          <div className="grid grid-3">
            <Stat rotulo="Saldo devedor dos financiamentos" valor={moeda(r.saldoDevedorFinanciamentos)}
              nota={<Link to="/financiamentos">ver financiamentos</Link>} />
            <Stat rotulo="Gastos não classificados" valor={r.gastosNaoClassificados}
              nota={r.gastosNaoClassificados > 0
                ? <><CircleAlert size={13} style={{ color: 'var(--warn)' }} /><Link to="/gastos?classificacao=NaoClassificado">classificar agora</Link></>
                : 'tudo classificado'} />
            <Stat rotulo="Despesas conferidas" valor={r.despesaTotal ? `${Math.round((r.despesaPaga / r.despesaTotal) * 100)}%` : '—'}
              nota={`${moeda(r.despesaPendente)} a conferir`} />
          </div>

          <ChartCard titulo={`Receitas e despesas em ${ano}`} descricao="Por mês de competência" series={seriesRD}
            grafico={<Colunas dados={evolucao.data ?? []} x="mes" series={seriesRD}
              rotuloX={(m) => MESES_CURTOS[Number(m) - 1]} rotuloDica={(m) => `${MESES[Number(m) - 1]} de ${ano}`} />}
            tabela={<TabelaValores colunas={['Receita', 'Despesa', 'Saldo', 'Acumulado']}
              linhas={(evolucao.data ?? []).map((e) => ({ rotulo: MESES[e.mes - 1], valores: [e.receita, e.despesa, e.saldo, e.saldoAcumulado] }))} />} />

          {escopo === 'Familia' && (
            <ChartCard titulo="Por membro da família" descricao={periodo} series={seriesRD}
              grafico={<Colunas dados={r.porMembro} x="nome" series={seriesRD} />}
              tabela={<TabelaValores colunas={['Receita', 'Despesa', 'Saldo']}
                linhas={r.porMembro.map((m) => ({ rotulo: m.nome, valores: [m.receita, m.despesa, m.saldo] }))} />} />
          )}

          <div className="grid grid-2">
            <Card titulo="Despesas por categoria" descricao={periodo}>
              <Ranking itens={r.despesasPorCategoria} cor={DESPESA} total={r.despesaTotal} />
            </Card>
            <Card titulo="Receitas por origem" descricao={periodo}>
              <Ranking itens={r.receitasPorItem} cor={RECEITA} total={r.receitaTotal} />
            </Card>
            <Card titulo="Despesas por classificação" descricao="Recorrente, pontual, investimento…">
              <Ranking itens={r.despesasPorClassificacao} total={r.despesaTotal}
                cor={(i) => corClassificacao[i as Classificacao] ?? 'var(--ink-muted)'} rotulo={rotuloClassificacao} />
            </Card>
            <Card titulo="Despesas por tag" descricao={periodo}>
              <Ranking itens={r.despesasPorTag} cor={DESPESA} total={r.despesaTotal} />
            </Card>
          </div>
        </div>
      )}
    </>
  )
}
