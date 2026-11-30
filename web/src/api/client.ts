import type { ProblemDetails, TokenResponse, Usuario } from './types'

/**
 * Cliente HTTP da API.
 * - access token em memória + localStorage (app doméstico; renovação automática com o refresh token)
 * - 401 → tenta renovar uma única vez (single-flight) e repete a chamada
 * - 403 com codigo "troca_senha_obrigatoria" → avisa a aplicação para ir à troca de senha
 */

const CHAVE = 'cf.sessao'

export interface Sessao { accessToken: string; refreshToken: string; usuario: Usuario }

let sessao: Sessao | null = carregar()

function carregar(): Sessao | null {
  try {
    const raw = localStorage.getItem(CHAVE)
    return raw ? (JSON.parse(raw) as Sessao) : null
  } catch {
    return null
  }
}

export function obterSessao() { return sessao }

export function salvarSessao(t: TokenResponse | null) {
  sessao = t ? { accessToken: t.accessToken, refreshToken: t.refreshToken, usuario: t.usuario } : null
  try {
    if (sessao) localStorage.setItem(CHAVE, JSON.stringify(sessao))
    else localStorage.removeItem(CHAVE)
  } catch { /* storage indisponível: segue só em memória */ }
  window.dispatchEvent(new CustomEvent('cf:sessao'))
}

export class ApiError extends Error {
  status: number
  problem: ProblemDetails
  constructor(status: number, problem: ProblemDetails) {
    super(mensagemDe(problem, status))
    this.status = status
    this.problem = problem
  }
}

function mensagemDe(p: ProblemDetails, status: number) {
  if (p.errors) return Object.values(p.errors).flat().join(' ')
  return p.detail || p.title || `Erro ${status}`
}

let renovando: Promise<boolean> | null = null

async function renovar(): Promise<boolean> {
  if (!sessao?.refreshToken) return false
  renovando ??= (async () => {
    try {
      const r = await fetch('/api/auth/refresh', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ refreshToken: sessao!.refreshToken }),
      })
      if (!r.ok) { salvarSessao(null); return false }
      salvarSessao(await r.json())
      return true
    } catch {
      return false
    } finally {
      setTimeout(() => { renovando = null })
    }
  })()
  return renovando
}

type Corpo = object | FormData | undefined

export async function api<T>(caminho: string, opcoes: { method?: string; body?: Corpo; semAuth?: boolean } = {}, tentativa = 0): Promise<T> {
  const headers: Record<string, string> = {}
  let body: BodyInit | undefined
  if (opcoes.body instanceof FormData) body = opcoes.body
  else if (opcoes.body !== undefined) { body = JSON.stringify(opcoes.body); headers['Content-Type'] = 'application/json' }
  if (!opcoes.semAuth && sessao) headers.Authorization = `Bearer ${sessao.accessToken}`

  const r = await fetch(caminho, { method: opcoes.method ?? 'GET', headers, body })

  if (r.status === 401 && !opcoes.semAuth && tentativa === 0 && (await renovar())) return api<T>(caminho, opcoes, 1)
  if (r.status === 401 && !opcoes.semAuth) salvarSessao(null)

  if (!r.ok) {
    let problem: ProblemDetails = { status: r.status }
    try { problem = await r.json() } catch { try { problem.detail = await r.text() } catch { /* vazio */ } }
    if (r.status === 403 && problem.codigo === 'troca_senha_obrigatoria') window.dispatchEvent(new CustomEvent('cf:trocar-senha'))
    throw new ApiError(r.status, problem)
  }
  if (r.status === 204) return undefined as T
  const tipo = r.headers.get('content-type') ?? ''
  return (tipo.includes('json') ? await r.json() : await r.blob()) as T
}

/** Monta query string ignorando vazios. */
export function qs(params: Record<string, string | number | boolean | null | undefined>) {
  const p = new URLSearchParams()
  for (const [k, v] of Object.entries(params)) if (v !== undefined && v !== null && v !== '') p.set(k, String(v))
  const s = p.toString()
  return s ? `?${s}` : ''
}

/** Baixa um arquivo autenticado (ex.: extrato original). */
export async function baixar(caminho: string, nome: string) {
  const blob = await api<Blob>(caminho)
  const url = URL.createObjectURL(blob)
  const a = document.createElement('a')
  a.href = url
  a.download = nome
  a.click()
  URL.revokeObjectURL(url)
}
