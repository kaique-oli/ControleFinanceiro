import { Check, KeyRound, X } from 'lucide-react'
import { useState, type FormEvent } from 'react'
import { useNavigate } from 'react-router-dom'
import { useAuth } from '../auth/AuthContext'
import { Alerta, Erro, Field } from '../components/ui'

const regras = [
  { texto: 'Pelo menos 8 caracteres', ok: (s: string) => s.length >= 8 },
  { texto: 'Uma letra maiúscula', ok: (s: string) => /[A-Z]/.test(s) },
  { texto: 'Uma letra minúscula', ok: (s: string) => /[a-z]/.test(s) },
  { texto: 'Um número', ok: (s: string) => /\d/.test(s) },
]

export function TrocarSenha() {
  const { usuario, trocarSenha, sair } = useAuth()
  const navegar = useNavigate()
  const [atual, setAtual] = useState('')
  const [nova, setNova] = useState('')
  const [confirmar, setConfirmar] = useState('')
  const [erro, setErro] = useState<unknown>(null)
  const [enviando, setEnviando] = useState(false)

  const valida = regras.every((r) => r.ok(nova)) && nova === confirmar && nova !== atual

  async function enviar(e: FormEvent) {
    e.preventDefault()
    setErro(null)
    setEnviando(true)
    try {
      await trocarSenha(atual, nova)
      navegar('/', { replace: true })
    } catch (err) {
      setErro(err)
    } finally {
      setEnviando(false)
    }
  }

  return (
    <div className="auth-page">
      <form className="card auth-card stack" onSubmit={enviar}>
        <div className="brand"><span className="brand-mark"><KeyRound size={16} /></span>Definir nova senha</div>
        {usuario?.deveTrocarSenha
          ? <Alerta tipo="warn">Olá, {usuario.nome}. Sua senha atual é temporária — escolha uma nova senha para continuar.</Alerta>
          : <p className="secondary" style={{ margin: 0 }}>Altere a senha da sua conta.</p>}
        <Erro erro={erro} />
        <Field rotulo="Senha atual (temporária)">
          <input className="input" type="password" autoComplete="current-password" required value={atual} onChange={(e) => setAtual(e.target.value)} autoFocus />
        </Field>
        <Field rotulo="Nova senha">
          <input className="input" type="password" autoComplete="new-password" required value={nova} onChange={(e) => setNova(e.target.value)} />
        </Field>
        <ul style={{ listStyle: 'none', padding: 0, margin: 0, display: 'grid', gap: 4, fontSize: 13 }}>
          {regras.map((r) => {
            const ok = r.ok(nova)
            return (
              <li key={r.texto} style={{ display: 'flex', alignItems: 'center', gap: 6, color: ok ? 'var(--good)' : 'var(--ink-muted)' }}>
                {ok ? <Check size={14} /> : <X size={14} />}{r.texto}
              </li>
            )
          })}
        </ul>
        <Field rotulo="Confirmar nova senha" dica={confirmar && nova !== confirmar ? 'As senhas não conferem.' : nova && nova === atual ? 'A nova senha deve ser diferente da atual.' : undefined}>
          <input className="input" type="password" autoComplete="new-password" required value={confirmar} onChange={(e) => setConfirmar(e.target.value)} />
        </Field>
        <button className="btn primary" disabled={!valida || enviando}>{enviando ? 'Salvando…' : 'Salvar nova senha'}</button>
        <button type="button" className="btn ghost" onClick={() => void sair()}>Sair</button>
      </form>
    </div>
  )
}
