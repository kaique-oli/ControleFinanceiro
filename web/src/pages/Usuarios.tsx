import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { KeyRound, Lock, LockOpen, Plus, Trash2, Users as UsersIcon } from 'lucide-react'
import { useState } from 'react'
import { api } from '../api/client'
import type { Usuario } from '../api/types'
import { useAuth } from '../auth/AuthContext'
import { Alerta, Carregando, Dialog, Erro, Field, PageHeader, Vazio } from '../components/ui'

interface FamiliaLista { id: string; nome: string; membros: { id: string; nome: string; email: string }[] }

export function Usuarios() {
  const qc = useQueryClient()
  const { usuario: eu } = useAuth()
  const [novo, setNovo] = useState(false)
  const [senhaDe, setSenhaDe] = useState<Usuario | null>(null)
  const [familiaDe, setFamiliaDe] = useState<Usuario | null>(null)
  const [excluir, setExcluir] = useState<Usuario | null>(null)

  const lista = useQuery({ queryKey: ['usuarios'], queryFn: () => api<Usuario[]>('/api/usuarios') })
  const familias = useQuery({ queryKey: ['familias'], queryFn: () => api<FamiliaLista[]>('/api/usuarios/familias') })
  const invalidar = () => { void qc.invalidateQueries({ queryKey: ['usuarios'] }); void qc.invalidateQueries({ queryKey: ['familias'] }) }

  const bloqueio = useMutation({
    mutationFn: ({ u, bloquear }: { u: Usuario; bloquear: boolean }) => api(`/api/usuarios/${u.id}/${bloquear ? 'bloquear' : 'desbloquear'}`, { method: 'POST' }),
    onSuccess: invalidar,
  })
  const remover = useMutation({
    mutationFn: (id: string) => api(`/api/usuarios/${id}`, { method: 'DELETE' }),
    onSuccess: () => { invalidar(); setExcluir(null) },
  })

  return (
    <>
      <PageHeader titulo="Usuários" descricao="Senhas definidas aqui são temporárias: a pessoa troca no primeiro acesso.">
        <button className="btn primary" onClick={() => setNovo(true)}><Plus />Novo usuário</button>
      </PageHeader>
      <Erro erro={lista.error ?? bloqueio.error} />
      <section className="card flush">
        {lista.isLoading ? <Carregando /> : !lista.data?.length ? <Vazio icone={<UsersIcon />}>Nenhum usuário.</Vazio> : (
          <div className="table-wrap">
            <table className="table">
              <thead><tr><th>Nome</th><th>E-mail</th><th>Papéis</th><th>Família</th><th>Situação</th><th /></tr></thead>
              <tbody>
                {lista.data.map((u) => (
                  <tr key={u.id}>
                    <td>{u.nome}{u.id === eu?.id && <span className="muted"> (você)</span>}</td>
                    <td className="secondary">{u.email}</td>
                    <td><div className="tags">{u.papeis.map((p) => <span className="tag" key={p}>{p}</span>)}</div></td>
                    <td><button className="btn sm ghost" onClick={() => setFamiliaDe(u)}>{u.familia ?? <span className="muted">definir</span>}</button></td>
                    <td>
                      {u.bloqueado ? <span className="badge bad"><Lock size={12} />Bloqueado</span>
                        : u.deveTrocarSenha ? <span className="badge warn"><KeyRound size={12} />Senha temporária</span>
                          : <span className="badge good">Ativo</span>}
                    </td>
                    <td className="right nowrap">
                      <button className="btn sm ghost" onClick={() => setSenhaDe(u)}><KeyRound />Redefinir senha</button>
                      {u.id !== eu?.id && (<>
                        <button className="btn sm ghost icon" aria-label={u.bloqueado ? 'Desbloquear' : 'Bloquear'} title={u.bloqueado ? 'Desbloquear' : 'Bloquear'}
                          onClick={() => bloqueio.mutate({ u, bloquear: !u.bloqueado })}>{u.bloqueado ? <LockOpen /> : <Lock />}</button>
                        <button className="btn sm ghost icon danger" aria-label="Excluir" onClick={() => { remover.reset(); setExcluir(u) }}><Trash2 /></button>
                      </>)}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>

      {novo && <NovoUsuario onFechar={() => { setNovo(false); invalidar() }} />}
      {senhaDe && <RedefinirSenha usuario={senhaDe} onFechar={() => { setSenhaDe(null); invalidar() }} />}
      {familiaDe && <DefinirFamilia usuario={familiaDe} familias={familias.data ?? []} onFechar={() => { setFamiliaDe(null); invalidar() }} />}
      <Dialog titulo={`Excluir ${excluir?.nome}?`} aberto={!!excluir} onFechar={() => setExcluir(null)} rodape={<>
        <button className="btn" onClick={() => setExcluir(null)}>Cancelar</button>
        <button className="btn primary" style={{ background: 'var(--bad)', borderColor: 'var(--bad)' }} disabled={remover.isPending} onClick={() => excluir && remover.mutate(excluir.id)}>Excluir definitivamente</button>
      </>}>
        <div className="stack">
          <Erro erro={remover.error} />
          <Alerta tipo="bad">Todos os dados financeiros deste usuário (contas, extratos, lançamentos, financiamentos) serão apagados. Não há como desfazer.</Alerta>
        </div>
      </Dialog>
    </>
  )
}

function NovoUsuario({ onFechar }: { onFechar: () => void }) {
  const [f, setF] = useState({ nome: '', email: '', senha: '', admin: false })
  const salvar = useMutation({
    mutationFn: () => api('/api/usuarios', { method: 'POST', body: { nome: f.nome, email: f.email, senha: f.senha, papeis: f.admin ? ['Admin', 'Usuario'] : ['Usuario'] } }),
    onSuccess: onFechar,
  })
  return (
    <Dialog titulo="Novo usuário" aberto onFechar={onFechar} rodape={<>
      <button className="btn" onClick={onFechar}>Cancelar</button>
      <button className="btn primary" disabled={salvar.isPending} onClick={() => salvar.mutate()}>Criar</button>
    </>}>
      <div className="stack">
        <Erro erro={salvar.error} />
        <Field rotulo="Nome"><input className="input" value={f.nome} onChange={(e) => setF({ ...f, nome: e.target.value })} /></Field>
        <Field rotulo="E-mail"><input className="input" type="email" value={f.email} onChange={(e) => setF({ ...f, email: e.target.value })} /></Field>
        <Field rotulo="Senha temporária" dica="8+ caracteres com maiúscula, minúscula e número. A pessoa troca no primeiro acesso.">
          <input className="input" type="password" autoComplete="new-password" value={f.senha} onChange={(e) => setF({ ...f, senha: e.target.value })} />
        </Field>
        <label className="check"><input type="checkbox" checked={f.admin} onChange={(e) => setF({ ...f, admin: e.target.checked })} />Administrador</label>
      </div>
    </Dialog>
  )
}

function RedefinirSenha({ usuario, onFechar }: { usuario: Usuario; onFechar: () => void }) {
  const [senha, setSenha] = useState('')
  const salvar = useMutation({ mutationFn: () => api(`/api/usuarios/${usuario.id}/redefinir-senha`, { method: 'POST', body: { novaSenha: senha } }), onSuccess: onFechar })
  return (
    <Dialog titulo={`Redefinir senha de ${usuario.nome}`} aberto onFechar={onFechar} rodape={<>
      <button className="btn" onClick={onFechar}>Cancelar</button>
      <button className="btn primary" disabled={salvar.isPending || senha.length < 8} onClick={() => salvar.mutate()}>Redefinir</button>
    </>}>
      <div className="stack">
        <Erro erro={salvar.error} />
        <Field rotulo="Senha temporária" dica="Todas as sessões da pessoa são encerradas; ela troca a senha no próximo acesso.">
          <input className="input" type="password" autoComplete="new-password" value={senha} onChange={(e) => setSenha(e.target.value)} />
        </Field>
      </div>
    </Dialog>
  )
}

function DefinirFamilia({ usuario, familias, onFechar }: { usuario: Usuario; familias: FamiliaLista[]; onFechar: () => void }) {
  const [nome, setNome] = useState(usuario.familia ?? '')
  const salvar = useMutation({ mutationFn: () => api(`/api/usuarios/${usuario.id}/familia`, { method: 'PUT', body: { nome } }), onSuccess: onFechar })
  return (
    <Dialog titulo={`Família de ${usuario.nome}`} aberto onFechar={onFechar} rodape={<>
      <button className="btn" onClick={onFechar}>Cancelar</button>
      <button className="btn primary" disabled={salvar.isPending} onClick={() => salvar.mutate()}>Salvar</button>
    </>}>
      <div className="stack">
        <Erro erro={salvar.error} />
        <Field rotulo="Família" dica="Escolha uma existente ou digite um nome novo. Em branco remove da família.">
          <input className="input" list="familias" value={nome} onChange={(e) => setNome(e.target.value)} />
          <datalist id="familias">{familias.map((f) => <option key={f.id} value={f.nome} />)}</datalist>
        </Field>
        <Alerta tipo="info">Membros da mesma família: transferências entre eles não contam como receita nem despesa, e o dashboard ganha a visão “Família”.</Alerta>
      </div>
    </Dialog>
  )
}
