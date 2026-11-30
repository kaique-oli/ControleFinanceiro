import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Building2, Pencil, Plus, Trash2 } from 'lucide-react'
import { useState } from 'react'
import { api } from '../api/client'
import type { Conta, TipoConta } from '../api/types'
import { Alerta, Carregando, Dialog, Erro, Field, PageHeader, Vazio } from '../components/ui'

const TIPOS: { valor: TipoConta; rotulo: string }[] = [
  { valor: 'ContaCorrente', rotulo: 'Conta corrente' },
  { valor: 'Poupanca', rotulo: 'Poupança' },
  { valor: 'CartaoCredito', rotulo: 'Cartão de crédito' },
  { valor: 'Investimento', rotulo: 'Investimento' },
  { valor: 'Outro', rotulo: 'Outro' },
]

type Form = Omit<Conta, 'id'>
const vazio: Form = { banco: '', codigoBanco: '', agencia: '', numero: '', tipo: 'ContaCorrente', apelido: '', ativa: true, titular: '' }

export function Contas() {
  const qc = useQueryClient()
  const [editando, setEditando] = useState<{ id?: string; f: Form } | null>(null)
  const [excluir, setExcluir] = useState<Conta | null>(null)
  const lista = useQuery({ queryKey: ['contas'], queryFn: () => api<Conta[]>('/api/contas') })
  const invalidar = () => void qc.invalidateQueries({ queryKey: ['contas'] })

  const salvar = useMutation({
    mutationFn: () => editando!.id
      ? api(`/api/contas/${editando!.id}`, { method: 'PUT', body: editando!.f })
      : api('/api/contas', { method: 'POST', body: editando!.f }),
    onSuccess: () => { invalidar(); setEditando(null) },
  })
  const remover = useMutation({
    mutationFn: (id: string) => api(`/api/contas/${id}`, { method: 'DELETE' }),
    onSuccess: () => { invalidar(); setExcluir(null) },
  })
  const set = <K extends keyof Form>(k: K, v: Form[K]) => setEditando((e) => e && { ...e, f: { ...e.f, [k]: v } })

  return (
    <>
      <PageHeader titulo="Contas" descricao="Criadas automaticamente pelos extratos (banco, agência, conta e titular). Dê um apelido para reconhecê-las fácil.">
        <button className="btn primary" onClick={() => { salvar.reset(); setEditando({ f: vazio }) }}><Plus />Nova conta</button>
      </PageHeader>
      <section className="card flush">
        <Erro erro={lista.error} />
        {lista.isLoading ? <Carregando /> : !lista.data?.length ? <Vazio icone={<Building2 />}>Nenhuma conta. Importe um extrato para criá-la.</Vazio> : (
          <div className="table-wrap">
            <table className="table">
              <thead><tr><th>Apelido</th><th>Banco</th><th>Agência</th><th>Conta</th><th>Tipo</th><th>Titular</th><th /></tr></thead>
              <tbody>
                {lista.data.map((c) => (
                  <tr key={c.id}>
                    <td>{c.apelido ?? <span className="muted">—</span>} {!c.ativa && <span className="badge">inativa</span>}</td>
                    <td>{c.banco} {c.codigoBanco && <span className="muted">({c.codigoBanco})</span>}</td>
                    <td className="num" style={{ textAlign: 'left' }}>{c.agencia}</td>
                    <td className="num" style={{ textAlign: 'left' }}>{c.numero}</td>
                    <td className="secondary">{TIPOS.find((t) => t.valor === c.tipo)?.rotulo}</td>
                    <td className="secondary">{c.titular ?? '—'}</td>
                    <td className="right nowrap">
                      <button className="btn sm ghost icon" aria-label="Editar" onClick={() => { salvar.reset(); setEditando({ id: c.id, f: { ...c, apelido: c.apelido ?? '', codigoBanco: c.codigoBanco ?? '', titular: c.titular ?? '' } }) }}><Pencil /></button>
                      <button className="btn sm ghost icon danger" aria-label="Excluir" onClick={() => { remover.reset(); setExcluir(c) }}><Trash2 /></button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>

      {editando && (
        <Dialog titulo={editando.id ? 'Editar conta' : 'Nova conta'} aberto onFechar={() => setEditando(null)} rodape={<>
          <button className="btn" onClick={() => setEditando(null)}>Cancelar</button>
          <button className="btn primary" disabled={salvar.isPending} onClick={() => salvar.mutate()}>Salvar</button>
        </>}>
          <div className="stack">
            <Erro erro={salvar.error} />
            <div className="form-grid">
              <Field rotulo="Apelido" className="full"><input className="input" value={editando.f.apelido ?? ''} onChange={(e) => set('apelido', e.target.value)} placeholder="Nubank Kaique" /></Field>
              <Field rotulo="Banco"><input className="input" value={editando.f.banco} onChange={(e) => set('banco', e.target.value)} /></Field>
              <Field rotulo="Código do banco" dica="Ex.: 0260 Nubank, 0341 Itaú"><input className="input" value={editando.f.codigoBanco ?? ''} onChange={(e) => set('codigoBanco', e.target.value)} /></Field>
              <Field rotulo="Agência"><input className="input" value={editando.f.agencia} onChange={(e) => set('agencia', e.target.value)} /></Field>
              <Field rotulo="Conta"><input className="input" value={editando.f.numero} onChange={(e) => set('numero', e.target.value)} /></Field>
              <Field rotulo="Tipo">
                <select className="select" value={editando.f.tipo} onChange={(e) => set('tipo', e.target.value as TipoConta)}>
                  {TIPOS.map((t) => <option key={t.valor} value={t.valor}>{t.rotulo}</option>)}
                </select>
              </Field>
              <Field rotulo="Titular" dica="Ajuda a reconhecer transferências da família"><input className="input" value={editando.f.titular ?? ''} onChange={(e) => set('titular', e.target.value)} /></Field>
              <label className="check full"><input type="checkbox" checked={editando.f.ativa} onChange={(e) => set('ativa', e.target.checked)} />Conta ativa</label>
            </div>
          </div>
        </Dialog>
      )}
      <Dialog titulo="Excluir conta?" aberto={!!excluir} onFechar={() => setExcluir(null)} rodape={<>
        <button className="btn" onClick={() => setExcluir(null)}>Cancelar</button>
        <button className="btn primary" style={{ background: 'var(--bad)', borderColor: 'var(--bad)' }} disabled={remover.isPending} onClick={() => excluir && remover.mutate(excluir.id)}>Excluir</button>
      </>}>
        <div className="stack">
          <Erro erro={remover.error} />
          <Alerta tipo="warn">Contas com extratos importados não podem ser excluídas — desative-as ou desfaça as importações antes.</Alerta>
        </div>
      </Dialog>
    </>
  )
}
