import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { ArrowLeft, Calculator, Pencil, Trash2, Undo2 } from 'lucide-react'
import { useState } from 'react'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { api, qs } from '../api/client'
import type { Financiamento, ModoAmortizacao, ParcelaSimulada, SimulacaoAmortizacao } from '../api/types'
import { ChartCard, Linhas } from '../components/charts'
import { FinanciamentoForm } from '../components/FinanciamentoForm'
import { Alerta, Card, Carregando, Dialog, Erro, Field, PageHeader, Stat, Vazio } from '../components/ui'
import { competencia, data, hojeIso, moeda, pct } from '../lib/format'

export function FinanciamentoDetalhe() {
  const { id } = useParams()
  const navegar = useNavigate()
  const qc = useQueryClient()
  const [editar, setEditar] = useState(false)
  const [registrar, setRegistrar] = useState<'parcela' | 'amortizacao' | null>(null)
  const [excluir, setExcluir] = useState(false)

  const fin = useQuery({ queryKey: ['financiamentos', id], queryFn: () => api<Financiamento>(`/api/financiamentos/${id}`) })
  const tabela = useQuery({ queryKey: ['financiamentos', id, 'tabela'], queryFn: () => api<ParcelaSimulada[]>(`/api/financiamentos/${id}/tabela`) })
  const invalidar = () => { for (const k of ['financiamentos', 'resumo', 'movimentos']) void qc.invalidateQueries({ queryKey: [k] }) }

  const estornar = useMutation({ mutationFn: (lid: string) => api(`/api/financiamentos/${id}/lancamentos/${lid}`, { method: 'DELETE' }), onSuccess: invalidar })
  const remover = useMutation({ mutationFn: () => api(`/api/financiamentos/${id}`, { method: 'DELETE' }), onSuccess: () => { invalidar(); navegar('/financiamentos') } })

  const f = fin.data
  // saldo devedor ano a ano (último mês de cada ano) — série única, sem legenda
  const porAno = Object.values((tabela.data ?? []).reduce<Record<string, { ano: string; saldo: number }>>((acc, p) => {
    acc[p.competencia.slice(0, 4)] = { ano: p.competencia.slice(0, 4), saldo: p.saldoFinal }
    return acc
  }, {}))

  return (
    <>
      <Link to="/financiamentos" className="secondary" style={{ display: 'inline-flex', alignItems: 'center', gap: 4, marginBottom: 12 }}>
        <ArrowLeft size={16} />Financiamentos
      </Link>
      <Erro erro={fin.error} />
      {!f ? <Carregando /> : (
        <div className="stack">
          <PageHeader titulo={f.descricao} descricao={`${f.instituicao} · contrato ${f.numeroContrato} · ${f.sistema === 'Sac' ? 'SAC' : 'Price'} · ${pct(f.taxaJurosNominalAnual, 4)} a.a. nominal (${pct(f.taxaMensal, 4)} a.m.)`}>
            <button className="btn" onClick={() => setRegistrar('parcela')}>Registrar parcela</button>
            <button className="btn" onClick={() => setRegistrar('amortizacao')}>Amortizar</button>
            <button className="btn icon" onClick={() => setEditar(true)} aria-label="Editar"><Pencil /></button>
            <button className="btn icon danger" onClick={() => setExcluir(true)} aria-label="Excluir"><Trash2 /></button>
          </PageHeader>

          {!f.ativo && <Alerta tipo="good">Financiamento quitado.</Alerta>}

          <div className="grid grid-4">
            <Stat rotulo="Saldo devedor" valor={moeda(f.saldoDevedor)} nota={`em ${data(f.dataReferenciaSaldo)}`} />
            <Stat rotulo="Próxima parcela" valor={moeda(f.proximaParcela.total)}
              nota={`juros ${moeda(f.proximaParcela.juros)} · amortização ${moeda(f.proximaParcela.amortizacao)}`} />
            <Stat rotulo="Prazo restante" valor={`${f.prazoRestanteMeses} meses`} nota={f.previsaoQuitacao ? `quitação em ${competencia(f.previsaoQuitacao)}` : undefined} />
            <Stat rotulo="Juros a pagar (estimado)" valor={moeda(f.jurosRestantesEstimados)} nota="sem correção pela TR" />
          </div>

          <div className="grid grid-3">
            <ChartCard className="span-2" titulo="Saldo devedor projetado" descricao="Ao fim de cada ano, mantidas as parcelas do contrato"
              grafico={<Linhas dados={porAno} x="ano" series={[{ chave: 'saldo', nome: 'Saldo devedor', cor: 'var(--series-1)' }]} />}
              tabela={
                <table className="table">
                  <thead><tr><th>Ano</th><th className="num">Saldo ao fim do ano</th></tr></thead>
                  <tbody>{porAno.map((p) => <tr key={p.ano}><td>{p.ano}</td><td className="num">{moeda(p.saldo)}</td></tr>)}</tbody>
                </table>
              } />
            <Simulador financiamento={f} />
          </div>

          <Card titulo="Próximas 12 parcelas" className="flush">
            {tabela.isLoading ? <Carregando /> : (
              <div className="table-wrap">
                <table className="table">
                  <thead><tr><th>Mês</th><th className="num">Juros</th><th className="num">Amortização</th><th className="num">Encargos</th><th className="num">Parcela</th><th className="num">Saldo após</th></tr></thead>
                  <tbody>
                    {(tabela.data ?? []).slice(0, 12).map((p) => (
                      <tr key={p.numero}>
                        <td>{competencia(p.competencia)}</td>
                        <td className="num">{moeda(p.juros)}</td><td className="num">{moeda(p.amortizacao)}</td><td className="num">{moeda(p.encargos)}</td>
                        <td className="num"><strong>{moeda(p.valorParcela)}</strong></td><td className="num">{moeda(p.saldoFinal)}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </Card>

          <Card titulo="Pagamentos registrados" descricao="Parcelas e amortizações extraordinárias (inclusive as reconhecidas nos extratos)" className="flush">
            <Erro erro={estornar.error} />
            {!f.lancamentos?.length ? <Vazio>Nenhum pagamento registrado.</Vazio> : (
              <div className="table-wrap">
                <table className="table">
                  <thead><tr><th>Data</th><th>Tipo</th><th className="num">Pago</th><th className="num">Amortizado</th><th className="num">Juros</th><th className="num">Encargos</th><th className="num">Saldo</th><th className="num">Prazo</th><th /></tr></thead>
                  <tbody>
                    {f.lancamentos.map((l, i) => (
                      <tr key={l.id}>
                        <td className="nowrap">{data(l.data)}</td>
                        <td>{l.tipo === 'Parcela' ? `Parcela ${l.numeroParcela ?? ''}` : `Amortização (${l.modo === 'ReduzirPrazo' ? 'prazo' : 'parcela'})`}
                          {l.transacaoId && <span className="muted"> · extrato</span>}</td>
                        <td className="num">{moeda(l.valorPago)}</td><td className="num">{moeda(l.valorAmortizado)}</td>
                        <td className="num">{moeda(l.valorJuros)}</td><td className="num">{moeda(l.valorEncargos)}</td>
                        <td className="num">{moeda(l.saldoDevedorPosterior)}</td>
                        <td className="num">{l.prazoRestanteAnterior} → {l.prazoRestantePosterior}</td>
                        <td className="right">{i === 0 && (
                          <button className="btn sm ghost" disabled={estornar.isPending} onClick={() => estornar.mutate(l.id)} title="Estornar o lançamento mais recente">
                            <Undo2 />Estornar
                          </button>
                        )}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </Card>
        </div>
      )}

      {editar && f && <FinanciamentoForm financiamento={f} onFechar={() => setEditar(false)} />}
      {registrar && f && <RegistrarDialog financiamento={f} tipo={registrar} onFechar={() => { setRegistrar(null); invalidar() }} />}
      <Dialog titulo="Excluir financiamento?" aberto={excluir} onFechar={() => setExcluir(false)} rodape={<>
        <button className="btn" onClick={() => setExcluir(false)}>Cancelar</button>
        <button className="btn primary" style={{ background: 'var(--bad)', borderColor: 'var(--bad)' }} disabled={remover.isPending} onClick={() => remover.mutate()}>Excluir</button>
      </>}>
        <p style={{ margin: 0 }}>O contrato e todos os pagamentos registrados serão removidos. Os lançamentos dos extratos continuam, sem vínculo.</p>
      </Dialog>
    </>
  )
}

function Simulador({ financiamento }: { financiamento: Financiamento }) {
  const [valor, setValor] = useState('10000')
  const [modo, setModo] = useState<ModoAmortizacao>('ReduzirPrazo')
  const sim = useMutation({
    mutationFn: () => api<SimulacaoAmortizacao>(`/api/financiamentos/${financiamento.id}/simular-amortizacao${qs({ valor, modo })}`),
  })
  const s = sim.data
  return (
    <Card titulo="Simular amortização" descricao="Quanto se economiza antecipando">
      <div className="stack" style={{ gap: 12 }}>
        <Field rotulo="Valor (R$)"><input className="input" type="number" value={valor} onChange={(e) => setValor(e.target.value)} /></Field>
        <Field rotulo="Reduzir">
          <select className="select" value={modo} onChange={(e) => setModo(e.target.value as ModoAmortizacao)}>
            <option value="ReduzirPrazo">Prazo (mantém a parcela)</option>
            <option value="ReduzirParcela">Parcela (mantém o prazo)</option>
          </select>
        </Field>
        <button className="btn" disabled={sim.isPending || !Number(valor)} onClick={() => sim.mutate()}><Calculator />Simular</button>
        <Erro erro={sim.error} />
        {s && (
          <div style={{ display: 'grid', gap: 6, fontSize: 13 }}>
            <div className="stat"><span className="stat-label">Economia de juros</span><span className="stat-value">{moeda(s.economiaJuros)}</span></div>
            <div className="tooltip-row"><span>Prazo</span><span>{s.prazoAtual} → <strong>{s.novoPrazo}</strong> meses</span></div>
            <div className="tooltip-row"><span>Parcela</span><span>{moeda(s.parcelaAtual)} → <strong>{moeda(s.novaParcela)}</strong></span></div>
            <div className="tooltip-row"><span>Quitação</span><span>{s.quitacaoAtual ? competencia(s.quitacaoAtual) : '—'} → <strong>{s.novaQuitacao ? competencia(s.novaQuitacao) : '—'}</strong></span></div>
          </div>
        )}
      </div>
    </Card>
  )
}

function RegistrarDialog({ financiamento, tipo, onFechar }: { financiamento: Financiamento; tipo: 'parcela' | 'amortizacao'; onFechar: () => void }) {
  const [dataPg, setData] = useState(hojeIso())
  const [valor, setValor] = useState('')
  const [modo, setModo] = useState<ModoAmortizacao>('ReduzirPrazo')
  const salvar = useMutation({
    mutationFn: () => tipo === 'parcela'
      ? api(`/api/financiamentos/${financiamento.id}/parcelas`, { method: 'POST', body: { data: dataPg } })
      : api(`/api/financiamentos/${financiamento.id}/amortizacoes`, { method: 'POST', body: { data: dataPg, valor: Number(valor), modo } }),
    onSuccess: onFechar,
  })
  return (
    <Dialog titulo={tipo === 'parcela' ? 'Registrar parcela' : 'Amortização extraordinária'} aberto onFechar={onFechar}
      rodape={<>
        <button className="btn" onClick={onFechar}>Cancelar</button>
        <button className="btn primary" disabled={salvar.isPending || (tipo === 'amortizacao' && !Number(valor))} onClick={() => salvar.mutate()}>Registrar</button>
      </>}>
      <div className="stack">
        <Erro erro={salvar.error} />
        {tipo === 'parcela' && (
          <Alerta tipo="info">Parcelas pagas que aparecem nos extratos são registradas automaticamente. Use aqui só para pagamentos fora dos extratos.
            Valor calculado: <strong>{moeda(financiamento.proximaParcela.total)}</strong>.</Alerta>
        )}
        <Field rotulo="Data do pagamento"><input className="input" type="date" value={dataPg} onChange={(e) => setData(e.target.value)} /></Field>
        {tipo === 'amortizacao' && (<>
          <Field rotulo="Valor (R$)"><input className="input" type="number" step="0.01" value={valor} onChange={(e) => setValor(e.target.value)} /></Field>
          <Field rotulo="Reduzir">
            <select className="select" value={modo} onChange={(e) => setModo(e.target.value as ModoAmortizacao)}>
              <option value="ReduzirPrazo">Prazo</option>
              <option value="ReduzirParcela">Parcela</option>
            </select>
          </Field>
        </>)}
      </div>
    </Dialog>
  )
}
