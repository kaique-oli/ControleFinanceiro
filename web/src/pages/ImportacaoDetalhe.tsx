import { useMutation, useQuery } from '@tanstack/react-query'
import { ArrowLeft, Download, Tags, Trash2 } from 'lucide-react'
import { useState } from 'react'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { api, baixar, qs } from '../api/client'
import type { ArquivoImportado, Movimento } from '../api/types'
import { ClassificarLoteDialog, EditarMovimentoDialog, useInvalidarMovimentos } from '../components/EditarMovimento'
import { MovimentosTabela } from '../components/MovimentosTabela'
import { Carregando, Dialog, Erro, PageHeader, Segmented, Stat } from '../components/ui'
import { data, moeda } from '../lib/format'

export function ImportacaoDetalhe() {
  const { id } = useParams()
  const navegar = useNavigate()
  const invalidar = useInvalidarMovimentos()
  const [filtro, setFiltro] = useState<'todas' | 'pendentes' | 'Debito' | 'Credito'>('todas')
  const [selecionados, setSelecionados] = useState<Set<string>>(new Set())
  const [editando, setEditando] = useState<Movimento | null>(null)
  const [lote, setLote] = useState<'Debito' | 'Credito' | null>(null)
  const [excluir, setExcluir] = useState(false)

  const arquivo = useQuery({ queryKey: ['importacoes', id], queryFn: () => api<ArquivoImportado>(`/api/importacao/${id}`) })
  const linhas = useQuery({
    queryKey: ['linhas', id, filtro],
    queryFn: () => api<Movimento[]>(`/api/importacao/${id}/linhas${qs({
      somenteNaoClassificadas: filtro === 'pendentes' || undefined,
      tipo: filtro === 'Debito' || filtro === 'Credito' ? filtro : undefined,
    })}`),
  })
  const remover = useMutation({
    mutationFn: () => api(`/api/importacao/${id}`, { method: 'DELETE' }),
    onSuccess: () => { invalidar(); navegar('/importacao') },
  })

  const a = arquivo.data
  const tipoLote = () => {
    const sel = (linhas.data ?? []).filter((l) => selecionados.has(l.id))
    return sel.every((l) => l.tipo === 'Credito') ? 'Credito' : 'Debito'
  }

  return (
    <>
      <Link to="/importacao" className="secondary" style={{ display: 'inline-flex', alignItems: 'center', gap: 4, marginBottom: 12 }}>
        <ArrowLeft size={16} />Extratos
      </Link>
      <Erro erro={arquivo.error} />
      {!a ? <Carregando /> : (
        <>
          <PageHeader titulo={a.nomeArquivo} descricao={`${a.conta} · ${data(a.periodoInicio)} a ${data(a.periodoFim)}`}>
            {selecionados.size > 0 && <button className="btn primary" onClick={() => setLote(tipoLote())}><Tags />Classificar {selecionados.size}</button>}
            <button className="btn" onClick={() => void baixar(`/api/importacao/${id}/download`, a.nomeArquivo)}><Download />Arquivo original</button>
            <button className="btn danger" onClick={() => setExcluir(true)}><Trash2 />Desfazer importação</button>
          </PageHeader>

          <div className="grid grid-4" style={{ marginBottom: 16 }}>
            <Stat rotulo="Lançamentos novos" valor={a.quantidadeLinhas} nota={a.quantidadeDuplicadas ? `${a.quantidadeDuplicadas} já existiam` : undefined} />
            <Stat rotulo="A classificar" valor={a.naoClassificadas} />
            <Stat rotulo="Débitos" swatch="var(--series-2)" valor={moeda(a.totalDebitos)} />
            <Stat rotulo="Créditos" swatch="var(--series-1)" valor={moeda(a.totalCreditos)} />
          </div>

          <section className="card flush">
            <div className="card-header">
              <h2>Linhas do extrato</h2>
              <Segmented rotulo="Filtro" valor={filtro} onChange={(v) => { setFiltro(v); setSelecionados(new Set()) }} opcoes={[
                { valor: 'todas', rotulo: 'Todas' },
                { valor: 'pendentes', rotulo: 'A classificar' },
                { valor: 'Debito', rotulo: 'Débitos' },
                { valor: 'Credito', rotulo: 'Créditos' },
              ]} />
            </div>
            {linhas.isLoading ? <Carregando /> : (
              <MovimentosTabela itens={linhas.data ?? []} selecionados={selecionados} onSelecionar={setSelecionados} onEditar={setEditando} mostrarConta={false} />
            )}
          </section>
        </>
      )}

      <EditarMovimentoDialog movimento={editando} onFechar={() => setEditando(null)} />
      {lote && <ClassificarLoteDialog ids={[...selecionados]} tipo={lote} onFechar={(ok) => { setLote(null); if (ok) setSelecionados(new Set()) }} />}
      <Dialog titulo="Desfazer importação?" aberto={excluir} onFechar={() => setExcluir(false)} rodape={<>
        <button className="btn" onClick={() => setExcluir(false)}>Cancelar</button>
        <button className="btn primary" style={{ background: 'var(--bad)', borderColor: 'var(--bad)' }} disabled={remover.isPending} onClick={() => remover.mutate()}>Desfazer</button>
      </>}>
        <Erro erro={remover.error} />
        <p style={{ margin: 0 }}>Todos os lançamentos trazidos por este arquivo — e as classificações feitas neles — serão removidos. O arquivo pode ser importado de novo depois.</p>
      </Dialog>
    </>
  )
}
