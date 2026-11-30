import { useMutation, useQueryClient } from '@tanstack/react-query'
import { Pencil, Plus, Tags as TagsIcon, Trash2 } from 'lucide-react'
import { useState } from 'react'
import { Link } from 'react-router-dom'
import { api } from '../api/client'
import type { Tag } from '../api/types'
import { useTags } from '../components/EditarMovimento'
import { Carregando, Dialog, Erro, Field, PageHeader, Vazio } from '../components/ui'

// cores sugeridas = paleta categórica (mesmos tons dos gráficos)
const CORES = ['#3f6fa8', '#c0703e', '#00908a', '#b8862a', '#a65f86', '#5e7f35', '#6a5aa8', '#b24f4c']

export function TagsPagina() {
  const qc = useQueryClient()
  const tags = useTags()
  const [editando, setEditando] = useState<{ id?: string; nome: string; cor: string | null } | null>(null)
  const invalidar = () => { void qc.invalidateQueries({ queryKey: ['tags'] }); void qc.invalidateQueries({ queryKey: ['movimentos'] }) }

  const salvar = useMutation({
    mutationFn: () => editando!.id
      ? api(`/api/tags/${editando!.id}`, { method: 'PUT', body: { nome: editando!.nome, cor: editando!.cor } })
      : api('/api/tags', { method: 'POST', body: { nome: editando!.nome, cor: editando!.cor } }),
    onSuccess: () => { invalidar(); setEditando(null) },
  })
  const remover = useMutation({ mutationFn: (id: string) => api(`/api/tags/${id}`, { method: 'DELETE' }), onSuccess: invalidar })

  return (
    <>
      <PageHeader titulo="Tags" descricao="Agrupe lançamentos livremente (ex.: moradia, pets, mercado). Uma linha pode ter várias tags.">
        <button className="btn primary" onClick={() => { salvar.reset(); setEditando({ nome: '', cor: CORES[0] }) }}><Plus />Nova tag</button>
      </PageHeader>
      <section className="card">
        <Erro erro={tags.error ?? remover.error} />
        {tags.isLoading ? <Carregando /> : !tags.data?.length ? <Vazio icone={<TagsIcon />}>Nenhuma tag ainda — crie aqui ou ao classificar um gasto.</Vazio> : (
          <div style={{ display: 'flex', flexWrap: 'wrap', gap: 8 }}>
            {tags.data.map((t: Tag) => (
              <div key={t.id} className="badge" style={{ height: 32, paddingRight: 4 }}>
                <span className="swatch" style={{ background: t.cor ?? 'var(--ink-muted)' }} />
                <Link to={`/gastos?tag=${encodeURIComponent(t.nome)}`} style={{ color: 'inherit' }}>{t.nome}</Link>
                <button className="btn sm ghost icon" aria-label={`Editar ${t.nome}`} onClick={() => { salvar.reset(); setEditando({ id: t.id, nome: t.nome, cor: t.cor }) }}><Pencil /></button>
                <button className="btn sm ghost icon danger" aria-label={`Excluir ${t.nome}`} onClick={() => remover.mutate(t.id)}><Trash2 /></button>
              </div>
            ))}
          </div>
        )}
      </section>

      {editando && (
        <Dialog titulo={editando.id ? 'Editar tag' : 'Nova tag'} aberto onFechar={() => setEditando(null)} rodape={<>
          <button className="btn" onClick={() => setEditando(null)}>Cancelar</button>
          <button className="btn primary" disabled={!editando.nome.trim() || salvar.isPending} onClick={() => salvar.mutate()}>Salvar</button>
        </>}>
          <div className="stack">
            <Erro erro={salvar.error} />
            <Field rotulo="Nome"><input className="input" value={editando.nome} onChange={(e) => setEditando({ ...editando, nome: e.target.value })} autoFocus /></Field>
            <Field rotulo="Cor">
              <div style={{ display: 'flex', gap: 8 }}>
                {CORES.map((c) => (
                  <button key={c} type="button" aria-label={`Cor ${c}`} aria-pressed={editando.cor === c} onClick={() => setEditando({ ...editando, cor: c })}
                    style={{ width: 28, height: 28, borderRadius: 8, background: c, cursor: 'pointer',
                      border: editando.cor === c ? '2px solid var(--ink)' : '2px solid transparent', outline: '2px solid var(--surface)', outlineOffset: -4 }} />
                ))}
              </div>
            </Field>
          </div>
        </Dialog>
      )}
    </>
  )
}
