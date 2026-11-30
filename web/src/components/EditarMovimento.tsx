import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useEffect, useState } from 'react'
import { api } from '../api/client'
import type { CategoriaUso, Classificacao, EditarMovimento, Financiamento, FinanciamentosResposta, Movimento, Tag } from '../api/types'
import { CLASSIFICACOES, MESES, data, moeda } from '../lib/format'
import { Dialog, Erro, Field } from './ui'

/** Texto "a, b, c" ⇄ lista de tags. */
const paraLista = (s: string) => s.split(',').map((x) => x.trim()).filter(Boolean)

export function useCategorias(tipo: 'Debito' | 'Credito') {
  return useQuery({
    queryKey: ['categorias', tipo],
    queryFn: () => api<CategoriaUso[]>(tipo === 'Debito' ? '/api/gastos/categorias' : '/api/receitas/categorias'),
  })
}

export function useTags() {
  return useQuery({ queryKey: ['tags'], queryFn: () => api<Tag[]>('/api/tags') })
}

/** Invalida tudo que depende de lançamentos. */
export function useInvalidarMovimentos() {
  const qc = useQueryClient()
  return () => {
    for (const k of ['movimentos', 'resumo', 'evolucao', 'categorias', 'tags', 'importacoes', 'linhas', 'transferencias', 'financiamentos'])
      void qc.invalidateQueries({ queryKey: [k] })
  }
}

export function EditarMovimentoDialog({ movimento, onFechar }: { movimento: Movimento | null; onFechar: () => void }) {
  const invalidar = useInvalidarMovimentos()
  const categorias = useCategorias(movimento?.tipo ?? 'Debito')
  const tags = useTags()
  const financiamentos = useQuery({
    queryKey: ['financiamentos', 'lista'],
    queryFn: () => api<FinanciamentosResposta>('/api/financiamentos'),
    enabled: movimento?.tipo === 'Debito',
  })

  const [f, setF] = useState({ descricao: '', categoria: '', classificacao: 'NaoClassificado' as Classificacao, tags: '', ano: 0, mes: 0,
    excluirDaProjecao: false, financiamentoId: '', observacao: '', aplicarEmSemelhantes: false })

  useEffect(() => {
    if (!movimento) return
    setF({
      descricao: movimento.descricao, categoria: movimento.categoria ?? '', classificacao: movimento.classificacao,
      tags: movimento.tags.map((t) => t.nome).join(', '), ano: movimento.ano, mes: movimento.mes,
      excluirDaProjecao: movimento.excluirDaProjecao, financiamentoId: movimento.financiamentoId ?? '',
      observacao: movimento.observacao ?? '', aplicarEmSemelhantes: movimento.classificacao === 'NaoClassificado',
    })
  }, [movimento])

  const salvar = useMutation({
    mutationFn: () => {
      const corpo: EditarMovimento = {
        descricao: f.descricao, categoria: f.categoria, classificacao: f.classificacao, tags: paraLista(f.tags),
        ano: f.ano, mes: f.mes, excluirDaProjecao: f.excluirDaProjecao, observacao: f.observacao,
        financiamentoId: f.financiamentoId || null, aplicarEmSemelhantes: f.aplicarEmSemelhantes,
      }
      const base = movimento!.tipo === 'Debito' ? '/api/gastos' : '/api/receitas'
      return api(`${base}/${movimento!.id}`, { method: 'PUT', body: corpo })
    },
    onSuccess: () => { invalidar(); onFechar() },
  })

  if (!movimento) return null
  const ehReceita = movimento.tipo === 'Credito'

  return (
    <Dialog titulo={ehReceita ? 'Classificar receita' : 'Classificar gasto'} aberto onFechar={onFechar}
      rodape={<>
        <button className="btn" onClick={onFechar}>Cancelar</button>
        <button className="btn primary" disabled={salvar.isPending} onClick={() => salvar.mutate()}>{salvar.isPending ? 'Salvando…' : 'Salvar'}</button>
      </>}>
      <div className="stack">
        <div className="card" style={{ background: 'var(--surface-2)', boxShadow: 'none', padding: '12px 14px' }}>
          <div style={{ display: 'flex', justifyContent: 'space-between', gap: 12 }}>
            <span className="secondary">{data(movimento.data)} · {movimento.conta ?? 'sem conta'}</span>
            <strong className="num">{moeda(movimento.valor)}</strong>
          </div>
          {movimento.descricaoOriginal && <div className="muted" style={{ fontSize: 12, marginTop: 4 }}>{movimento.descricaoOriginal}</div>}
        </div>
        <Erro erro={salvar.error} />
        <div className="form-grid">
          <Field rotulo="Descrição" className="full">
            <input className="input" value={f.descricao} onChange={(e) => setF({ ...f, descricao: e.target.value })} />
          </Field>
          <Field rotulo="Categoria" dica={ehReceita ? 'Ex.: salario k, aluguel BH' : 'Ex.: supermercado e feira, condominio BH'}>
            <input className="input" list="categorias" value={f.categoria} onChange={(e) => setF({ ...f, categoria: e.target.value })} />
            <datalist id="categorias">{categorias.data?.map((c) => <option key={c.categoria} value={c.categoria} />)}</datalist>
          </Field>
          <Field rotulo="Classificação" dica={ehReceita
            ? 'Recorrente = receita fixa (projeção usa a média dos últimos 3 meses). Pontual = única, não se repete.'
            : 'Recorrente: todo mês · Anual: mesmo mês todo ano (IPTU) · Pontual: gasto único, não entra na projeção'}>
            <select className="select" value={f.classificacao} onChange={(e) => setF({ ...f, classificacao: e.target.value as Classificacao })}>
              {CLASSIFICACOES.map((c) => <option key={c.valor} value={c.valor}>{c.rotulo}</option>)}
            </select>
          </Field>
          <Field rotulo="Tags" dica="Separe por vírgula" className="full">
            <input className="input" list="tags-lista" value={f.tags} onChange={(e) => setF({ ...f, tags: e.target.value })} />
            <datalist id="tags-lista">{tags.data?.map((t) => <option key={t.id} value={t.nome} />)}</datalist>
          </Field>
          <Field rotulo="Mês de competência">
            <select className="select" value={f.mes} onChange={(e) => setF({ ...f, mes: Number(e.target.value) })}>
              {MESES.map((m, i) => <option key={m} value={i + 1}>{m}</option>)}
            </select>
          </Field>
          <Field rotulo="Ano">
            <input className="input" type="number" value={f.ano} onChange={(e) => setF({ ...f, ano: Number(e.target.value) })} />
          </Field>
          {!ehReceita && (
            <Field rotulo="Financiamento" dica="Parcela paga — sai da média de gastos da projeção" className="full">
              <select className="select" value={f.financiamentoId} onChange={(e) => setF({ ...f, financiamentoId: e.target.value })}>
                <option value="">Nenhum</option>
                {financiamentos.data?.itens.map((x: Financiamento) => <option key={x.id} value={x.id}>{x.descricao}</option>)}
              </select>
            </Field>
          )}
          <Field rotulo="Observação" className="full">
            <input className="input" value={f.observacao} onChange={(e) => setF({ ...f, observacao: e.target.value })} />
          </Field>
          <label className="check full">
            <input type="checkbox" checked={f.excluirDaProjecao} onChange={(e) => setF({ ...f, excluirDaProjecao: e.target.checked })} />
            Não considerar na projeção (gasto que não se repete)
          </label>
          <label className="check full">
            <input type="checkbox" checked={f.aplicarEmSemelhantes} onChange={(e) => setF({ ...f, aplicarEmSemelhantes: e.target.checked })} />
            Aplicar também aos lançamentos não classificados com a mesma descrição
          </label>
        </div>
      </div>
    </Dialog>
  )
}

export function ClassificarLoteDialog({ ids, tipo, onFechar }: { ids: string[]; tipo: 'Debito' | 'Credito'; onFechar: (ok: boolean) => void }) {
  const invalidar = useInvalidarMovimentos()
  const categorias = useCategorias(tipo)
  const [classificacao, setClassificacao] = useState<Classificacao | ''>('')
  const [categoria, setCategoria] = useState('')
  const [adicionar, setAdicionar] = useState('')
  const [remover, setRemover] = useState('')

  const salvar = useMutation({
    mutationFn: () => api('/api/importacao/linhas/classificar', {
      method: 'POST',
      body: { ids, classificacao: classificacao || null, categoria: categoria || null, adicionarTags: paraLista(adicionar), removerTags: paraLista(remover) },
    }),
    onSuccess: () => { invalidar(); onFechar(true) },
  })

  return (
    <Dialog titulo={`Classificar ${ids.length} lançamento${ids.length > 1 ? 's' : ''}`} aberto onFechar={() => onFechar(false)}
      rodape={<>
        <button className="btn" onClick={() => onFechar(false)}>Cancelar</button>
        <button className="btn primary" disabled={salvar.isPending} onClick={() => salvar.mutate()}>Aplicar</button>
      </>}>
      <div className="stack">
        <Erro erro={salvar.error} />
        <p className="secondary" style={{ margin: 0 }}>Campos em branco não são alterados.</p>
        <div className="form-grid">
          <Field rotulo="Classificação">
            <select className="select" value={classificacao} onChange={(e) => setClassificacao(e.target.value as Classificacao)}>
              <option value="">Manter</option>
              {CLASSIFICACOES.map((c) => <option key={c.valor} value={c.valor}>{c.rotulo}</option>)}
            </select>
          </Field>
          <Field rotulo="Categoria">
            <input className="input" list="categorias-lote" value={categoria} onChange={(e) => setCategoria(e.target.value)} placeholder="Manter" />
            <datalist id="categorias-lote">{categorias.data?.map((c) => <option key={c.categoria} value={c.categoria} />)}</datalist>
          </Field>
          <Field rotulo="Adicionar tags" dica="Separe por vírgula"><input className="input" value={adicionar} onChange={(e) => setAdicionar(e.target.value)} /></Field>
          <Field rotulo="Remover tags" dica="Separe por vírgula"><input className="input" value={remover} onChange={(e) => setRemover(e.target.value)} /></Field>
        </div>
      </div>
    </Dialog>
  )
}
