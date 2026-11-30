import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from 'react'
import { api, obterSessao, salvarSessao } from '../api/client'
import type { TokenResponse, Usuario } from '../api/types'

interface AuthValor {
  usuario: Usuario | null
  ehAdmin: boolean
  entrar: (email: string, senha: string) => Promise<Usuario>
  sair: () => Promise<void>
  trocarSenha: (senhaAtual: string, novaSenha: string) => Promise<void>
}

const AuthCtx = createContext<AuthValor | null>(null)

export function AuthProvider({ children }: { children: ReactNode }) {
  const [usuario, setUsuario] = useState<Usuario | null>(() => obterSessao()?.usuario ?? null)

  useEffect(() => {
    const sync = () => setUsuario(obterSessao()?.usuario ?? null)
    // 403 "troca_senha_obrigatoria" vindo de qualquer chamada: marca a sessão para o roteador redirecionar
    const exigirTroca = () => {
      const s = obterSessao()
      if (s && !s.usuario.deveTrocarSenha) {
        salvarSessao({ accessToken: s.accessToken, refreshToken: s.refreshToken, usuario: { ...s.usuario, deveTrocarSenha: true } } as TokenResponse)
      }
    }
    window.addEventListener('cf:sessao', sync)
    window.addEventListener('cf:trocar-senha', exigirTroca)
    return () => {
      window.removeEventListener('cf:sessao', sync)
      window.removeEventListener('cf:trocar-senha', exigirTroca)
    }
  }, [])

  const entrar = useCallback(async (email: string, senha: string) => {
    const t = await api<TokenResponse>('/api/auth/login', { method: 'POST', body: { email, senha }, semAuth: true })
    salvarSessao(t)
    return t.usuario
  }, [])

  const sair = useCallback(async () => {
    const s = obterSessao()
    try { if (s) await api('/api/auth/logout', { method: 'POST', body: { refreshToken: s.refreshToken } }) } catch { /* sessão já inválida */ }
    salvarSessao(null)
  }, [])

  const trocarSenha = useCallback(async (senhaAtual: string, novaSenha: string) => {
    const t = await api<TokenResponse>('/api/auth/alterar-senha', { method: 'POST', body: { senhaAtual, novaSenha } })
    salvarSessao(t)
  }, [])

  const valor = useMemo<AuthValor>(() => ({
    usuario,
    ehAdmin: usuario?.papeis.includes('Admin') ?? false,
    entrar,
    sair,
    trocarSenha,
  }), [usuario, entrar, sair, trocarSenha])

  return <AuthCtx.Provider value={valor}>{children}</AuthCtx.Provider>
}

// eslint-disable-next-line react-refresh/only-export-components
export function useAuth() {
  const c = useContext(AuthCtx)
  if (!c) throw new Error('useAuth fora do AuthProvider')
  return c
}
