import { Wallet } from 'lucide-react'
import { useState, type FormEvent } from 'react'
import { useLocation, useNavigate } from 'react-router-dom'
import { useAuth } from '../auth/AuthContext'
import { Erro, Field } from '../components/ui'

export function Login() {
  const { entrar } = useAuth()
  const navegar = useNavigate()
  const local = useLocation() as { state?: { de?: string } }
  const [email, setEmail] = useState('')
  const [senha, setSenha] = useState('')
  const [erro, setErro] = useState<unknown>(null)
  const [enviando, setEnviando] = useState(false)

  async function enviar(e: FormEvent) {
    e.preventDefault()
    setErro(null)
    setEnviando(true)
    try {
      const u = await entrar(email.trim(), senha)
      navegar(u.deveTrocarSenha ? '/trocar-senha' : (local.state?.de ?? '/'), { replace: true })
    } catch (err) {
      setErro(err instanceof Error && /401|Unauthorized/i.test(err.message) ? new Error('E-mail ou senha incorretos.') : err)
    } finally {
      setEnviando(false)
    }
  }

  return (
    <div className="auth-page">
      <form className="card auth-card stack" onSubmit={enviar}>
        <div className="brand"><span className="brand-mark"><Wallet size={16} /></span>Controle Financeiro</div>
        <div>
          <h1>Entrar</h1>
          <p className="secondary" style={{ margin: '4px 0 0' }}>Acesse com o e-mail e a senha da sua conta.</p>
        </div>
        <Erro erro={erro} />
        <Field rotulo="E-mail">
          <input className="input" type="email" autoComplete="username" required value={email} onChange={(e) => setEmail(e.target.value)} autoFocus />
        </Field>
        <Field rotulo="Senha">
          <input className="input" type="password" autoComplete="current-password" required value={senha} onChange={(e) => setSenha(e.target.value)} />
        </Field>
        <button className="btn primary" disabled={enviando}>{enviando ? 'Entrando…' : 'Entrar'}</button>
      </form>
    </div>
  )
}
