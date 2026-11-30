import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Landmark, Link2, Plus } from 'lucide-react'
import { useState } from 'react'
import { Link } from 'react-router-dom'
import { api } from '../api/client'
import type { FinanciamentosResposta } from '../api/types'
import { FinanciamentoForm } from '../components/FinanciamentoForm'
import { Alerta, Carregando, Erro, PageHeader, Stat, Vazio } from '../components/ui'
import { competencia, moeda, pct } from '../lib/format'

export function Financiamentos() {
  const qc = useQueryClient()
  const [novo, setNovo] = useState(false)
  const lista = useQuery({ queryKey: ['financiamentos', 'lista'], queryFn: () => api<FinanciamentosResposta>('/api/financiamentos') })
  const vincular = useMutation({
    mutationFn: () => api<{ pagamentosVinculados: number; parcelasRegistradas: number }>('/api/financiamentos/vincular-extratos', { method: 'POST' }),
    onSuccess: () => { for (const k of ['financiamentos', 'movimentos', 'resumo']) void qc.invalidateQueries({ queryKey: [k] }) },
  })
  const d = lista.data

  return (
    <>
      <PageHeader titulo="Financiamentos" descricao="Parcelas pagas são reconhecidas nos extratos e atualizam o saldo devedor.">
        <button className="btn" disabled={vincular.isPending} onClick={() => vincular.mutate()}><Link2 />Buscar parcelas nos extratos</button>
        <button className="btn primary" onClick={() => setNovo(true)}><Plus />Novo financiamento</button>
      </PageHeader>
      <Erro erro={lista.error ?? vincular.error} />
      {vincular.data && (
        <div style={{ marginBottom: 16 }}>
          <Alerta tipo="good">{vincular.data.pagamentosVinculados} pagamento(s) vinculado(s), {vincular.data.parcelasRegistradas} parcela(s) registrada(s).</Alerta>
        </div>
      )}
      {lista.isLoading || !d ? <Carregando /> : !d.itens.length ? (
        <div className="card"><Vazio icone={<Landmark />}>Nenhum financiamento cadastrado.</Vazio></div>
      ) : (
        <div className="stack">
          <div className="grid grid-2">
            <Stat rotulo="Saldo devedor total" valor={moeda(d.saldoDevedorTotal)} />
            <Stat rotulo="Parcelas do próximo mês" valor={moeda(d.parcelaMensalTotal)} />
          </div>
          <div className="grid grid-2">
            {d.itens.map((f) => (
              <Link key={f.id} to={`/financiamentos/${f.id}`} className="card" style={{ color: 'inherit', textDecoration: 'none', display: 'grid', gap: 14 }}>
                <div style={{ display: 'flex', justifyContent: 'space-between', gap: 12 }}>
                  <div>
                    <h2>{f.descricao}</h2>
                    <span className="muted">{f.instituicao} · contrato {f.numeroContrato}</span>
                  </div>
                  <span className="badge">{f.sistema === 'Sac' ? 'SAC' : 'Price'} · {pct(f.taxaJurosEfetivaAnual, 2)} a.a.</span>
                </div>
                <div className="stat">
                  <span className="stat-label">Saldo devedor</span>
                  <span className="stat-value">{moeda(f.saldoDevedor)}</span>
                </div>
                <div style={{ display: 'grid', gap: 6 }}>
                  <div className="meter" role="meter" aria-valuenow={f.percentualQuitado} aria-valuemin={0} aria-valuemax={100} aria-label="Percentual quitado">
                    <div style={{ width: `${Math.min(100, Math.max(0, f.percentualQuitado))}%` }} />
                  </div>
                  <span className="muted" style={{ fontSize: 12 }}>{pct(f.percentualQuitado)} quitado de {moeda(f.valorFinanciado)}</span>
                </div>
                <div className="grid grid-3" style={{ gap: 8 }}>
                  <div><div className="muted" style={{ fontSize: 12 }}>Próxima parcela</div><strong className="num">{moeda(f.proximaParcela.total)}</strong></div>
                  <div><div className="muted" style={{ fontSize: 12 }}>Prazo restante</div><strong>{f.prazoRestanteMeses} meses</strong></div>
                  <div><div className="muted" style={{ fontSize: 12 }}>Quitação prevista</div><strong>{f.previsaoQuitacao ? competencia(f.previsaoQuitacao) : '—'}</strong></div>
                </div>
              </Link>
            ))}
          </div>
        </div>
      )}
      {novo && <FinanciamentoForm onFechar={() => setNovo(false)} />}
    </>
  )
}
