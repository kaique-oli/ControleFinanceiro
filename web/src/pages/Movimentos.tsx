import { useQuery } from '@tanstack/react-query'
import { Search, Tags } from 'lucide-react'
import { useEffect, useMemo, useState } from 'react'
import { useSearchParams } from 'react-router-dom'
import { api, qs } from '../api/client'
import type { Classificacao, Conta, GastosResposta, Movimento, ReceitasResposta } from '../api/types'
import { ClassificarLoteDialog, EditarMovimentoDialog } from '../components/EditarMovimento'
import { MovimentosTabela } from '../components/MovimentosTabela'
import { Carregando, Erro, PageHeader } from '../components/ui'
import { CLASSIFICACOES, MESES, moeda } from '../lib/format'

const TAMANHO = 50

/** Gastos (débitos) e Receitas (créditos) — ambos vêm dos extratos; aqui só se filtra e classifica. */
export function Movimentos({ tipo }: { tipo: 'Debito' | 'Credito' }) {
  const ehGasto = tipo === 'Debito'
  const [params, setParams] = useSearchParams()
  const agora = new Date()
  const [ano, setAno] = useState<number | ''>(Number(params.get('ano')) || agora.getFullYear())
  const [mes, setMes] = useState<number | ''>(params.get('mes') ? Number(params.get('mes')) : '')
  const [classificacao, setClassificacao] = useState<Classificacao | ''>((params.get('classificacao') as Classificacao) ?? '')
  const [contaId, setContaId] = useState('')
  const [tag, setTag] = useState(params.get('tag') ?? '')
  const [busca, setBusca] = useState('')
  const [buscaAplicada, setBuscaAplicada] = useState('')
  const [incluirTransferencias, setIncluirTransferencias] = useState(false)
  const [pagina, setPagina] = useState(1)
  const [selecionados, setSelecionados] = useState<Set<string>>(new Set())
  const [editando, setEditando] = useState<Movimento | null>(null)
  const [lote, setLote] = useState(false)

  useEffect(() => { const t = setTimeout(() => setBuscaAplicada(busca), 350); return () => clearTimeout(t) }, [busca])
  useEffect(() => { setPagina(1); setSelecionados(new Set()) }, [ano, mes, classificacao, contaId, tag, buscaAplicada, incluirTransferencias])
  useEffect(() => {
    const p: Record<string, string> = {}
    if (ano) p.ano = String(ano)
    if (mes) p.mes = String(mes)
    if (classificacao) p.classificacao = classificacao
    if (tag) p.tag = tag
    setParams(p, { replace: true })
  }, [ano, mes, classificacao, tag, setParams])

  const contas = useQuery({ queryKey: ['contas'], queryFn: () => api<Conta[]>('/api/contas') })
  const filtros = { ano, mes: ano ? mes : '', classificacao, contaId, tag, busca: buscaAplicada, incluirTransferencias: incluirTransferencias || undefined }

  const consulta = useQuery({
    queryKey: ['movimentos', tipo, filtros, pagina],
    queryFn: async () => {
      if (ehGasto) {
        const r = await api<GastosResposta>(`/api/gastos${qs({ ...filtros, pagina, tamanhoPagina: TAMANHO })}`)
        return { itens: r.resultado.itens, total: r.resultado.total, valor: r.valorTotal }
      }
      const r = await api<ReceitasResposta>(`/api/receitas${qs(filtros)}`)
      return { itens: r.itens, total: r.itens.length, valor: r.total }
    },
    placeholderData: (anterior) => anterior,
  })

  const paginas = Math.max(1, Math.ceil((consulta.data?.total ?? 0) / TAMANHO))
  const itens = useMemo(() => consulta.data?.itens ?? [], [consulta.data])

  return (
    <>
      <PageHeader titulo={ehGasto ? 'Gastos' : 'Receitas'}
        descricao={ehGasto
          ? 'Débitos dos extratos importados. Clique numa linha para classificar.'
          : 'Créditos dos extratos importados. Marque como Recorrente as receitas fixas (ex.: salário).'}>
        {selecionados.size > 0 && (
          <button className="btn primary" onClick={() => setLote(true)}><Tags />Classificar {selecionados.size}</button>
        )}
      </PageHeader>

      <div className="card" style={{ marginBottom: 16 }}>
        <div className="toolbar">
          <div style={{ position: 'relative', flex: '1 1 240px' }}>
            <Search size={16} style={{ position: 'absolute', left: 10, top: 9, color: 'var(--ink-muted)' }} />
            <input className="input" style={{ paddingLeft: 32, width: '100%' }} placeholder="Buscar descrição ou categoria"
              value={busca} onChange={(e) => setBusca(e.target.value)} aria-label="Buscar" />
          </div>
          <select className="select" aria-label="Ano" value={ano} onChange={(e) => setAno(e.target.value ? Number(e.target.value) : '')}>
            <option value="">Todos os anos</option>
            {[agora.getFullYear(), agora.getFullYear() - 1, agora.getFullYear() - 2].map((a) => <option key={a} value={a}>{a}</option>)}
          </select>
          <select className="select" aria-label="Mês" value={mes} disabled={!ano} onChange={(e) => setMes(e.target.value ? Number(e.target.value) : '')}>
            <option value="">Todos os meses</option>
            {MESES.map((m, i) => <option key={m} value={i + 1}>{m}</option>)}
          </select>
          <select className="select" aria-label="Classificação" value={classificacao} onChange={(e) => setClassificacao(e.target.value as Classificacao)}>
            <option value="">Todas as classificações</option>
            {CLASSIFICACOES.map((c) => <option key={c.valor} value={c.valor}>{c.rotulo}</option>)}
          </select>
          <select className="select" aria-label="Conta" value={contaId} onChange={(e) => setContaId(e.target.value)}>
            <option value="">Todas as contas</option>
            {contas.data?.map((c) => <option key={c.id} value={c.id}>{c.apelido ?? `${c.banco} ${c.numero}`}</option>)}
          </select>
          {tag && <button className="badge clickable" onClick={() => setTag('')} title="Remover filtro">tag: {tag} ✕</button>}
          <label className="check">
            <input type="checkbox" checked={incluirTransferencias} onChange={(e) => setIncluirTransferencias(e.target.checked)} />
            Mostrar transferências
          </label>
        </div>
      </div>

      <Erro erro={consulta.error} />
      <section className="card flush">
        <div className="card-header">
          <div>
            <h2>{consulta.data?.total ?? 0} lançamento{consulta.data?.total === 1 ? '' : 's'}</h2>
            <p>Total: <strong className="num" style={{ color: 'var(--ink)' }}>{moeda(consulta.data?.valor)}</strong></p>
          </div>
          {consulta.isFetching && <span className="spinner" aria-label="Atualizando" />}
        </div>
        {consulta.isLoading ? <Carregando /> : (
          <MovimentosTabela itens={itens} selecionados={selecionados} onSelecionar={setSelecionados} onEditar={setEditando} />
        )}
        {ehGasto && paginas > 1 && (
          <div className="pager">
            <span>Página {pagina} de {paginas}</span>
            <div className="toolbar">
              <button className="btn sm" disabled={pagina <= 1} onClick={() => setPagina(pagina - 1)}>Anterior</button>
              <button className="btn sm" disabled={pagina >= paginas} onClick={() => setPagina(pagina + 1)}>Próxima</button>
            </div>
          </div>
        )}
      </section>

      <EditarMovimentoDialog movimento={editando} onFechar={() => setEditando(null)} />
      {lote && <ClassificarLoteDialog ids={[...selecionados]} tipo={tipo} onFechar={(ok) => { setLote(false); if (ok) setSelecionados(new Set()) }} />}
    </>
  )
}
