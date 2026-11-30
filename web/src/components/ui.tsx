import { AlertCircle, CheckCircle2, Info, Inbox, TriangleAlert, X } from 'lucide-react'
import { useEffect, useId, type ReactNode } from 'react'
import type { Classificacao } from '../api/types'
import { corClassificacao, rotuloClassificacao } from '../lib/format'

export function PageHeader({ titulo, descricao, children }: { titulo: string; descricao?: ReactNode; children?: ReactNode }) {
  return (
    <header className="page-header">
      <div>
        <h1>{titulo}</h1>
        {descricao && <p>{descricao}</p>}
      </div>
      {children && <div className="toolbar">{children}</div>}
    </header>
  )
}

export function Card({ titulo, descricao, acoes, children, className = '' }: {
  titulo?: ReactNode; descricao?: ReactNode; acoes?: ReactNode; children: ReactNode; className?: string
}) {
  return (
    <section className={`card ${className}`}>
      {(titulo || acoes) && (
        <div className="card-header">
          <div>
            {titulo && <h2>{titulo}</h2>}
            {descricao && <p>{descricao}</p>}
          </div>
          {acoes && <div className="toolbar">{acoes}</div>}
        </div>
      )}
      {children}
    </section>
  )
}

export function Stat({ rotulo, valor, nota, swatch }: { rotulo: string; valor: ReactNode; nota?: ReactNode; swatch?: string }) {
  return (
    <div className="card stat">
      <span className="stat-label" style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
        {swatch && <span className="swatch" style={{ background: swatch }} />}
        {rotulo}
      </span>
      <span className="stat-value">{valor}</span>
      {nota && <span className="stat-note">{nota}</span>}
    </div>
  )
}

export function Segmented<T extends string>({ valor, opcoes, onChange, rotulo }: {
  valor: T; opcoes: { valor: T; rotulo: string; icone?: ReactNode; desabilitado?: boolean; dica?: string }[]; onChange: (v: T) => void; rotulo: string
}) {
  return (
    <div className="segmented" role="group" aria-label={rotulo}>
      {opcoes.map((o) => (
        <button key={o.valor} type="button" aria-pressed={valor === o.valor} disabled={o.desabilitado} title={o.dica}
          onClick={() => onChange(o.valor)}>
          {o.icone}{o.rotulo}
        </button>
      ))}
    </div>
  )
}

export function Dialog({ titulo, aberto, onFechar, children, rodape, largo }: {
  titulo: string; aberto: boolean; onFechar: () => void; children: ReactNode; rodape?: ReactNode; largo?: boolean
}) {
  const id = useId()
  useEffect(() => {
    if (!aberto) return
    const esc = (e: KeyboardEvent) => e.key === 'Escape' && onFechar()
    window.addEventListener('keydown', esc)
    return () => window.removeEventListener('keydown', esc)
  }, [aberto, onFechar])
  if (!aberto) return null
  return (
    <div className="overlay" onMouseDown={(e) => e.target === e.currentTarget && onFechar()}>
      <div className={`dialog ${largo ? 'wide' : ''}`} role="dialog" aria-modal="true" aria-labelledby={id}>
        <div className="dialog-header">
          <h2 id={id}>{titulo}</h2>
          <button className="btn ghost icon" onClick={onFechar} aria-label="Fechar"><X /></button>
        </div>
        <div className="dialog-body">{children}</div>
        {rodape && <div className="dialog-footer">{rodape}</div>}
      </div>
    </div>
  )
}

export function Carregando({ texto = 'Carregando…' }: { texto?: string }) {
  return <div className="loading" role="status"><span className="spinner" />{texto}</div>
}

export function Vazio({ children, icone }: { children: ReactNode; icone?: ReactNode }) {
  return <div className="empty">{icone ?? <Inbox />}<div>{children}</div></div>
}

export function Alerta({ tipo = 'info', children }: { tipo?: 'info' | 'good' | 'warn' | 'bad'; children: ReactNode }) {
  const Icone = { info: Info, good: CheckCircle2, warn: TriangleAlert, bad: AlertCircle }[tipo]
  return <div className={`alert ${tipo}`} role={tipo === 'bad' ? 'alert' : 'status'}><Icone /><div>{children}</div></div>
}

export function Erro({ erro }: { erro: unknown }) {
  if (!erro) return null
  return <Alerta tipo="bad">{erro instanceof Error ? erro.message : 'Erro inesperado.'}</Alerta>
}

export function ClassificacaoBadge({ valor, onClick }: { valor: Classificacao; onClick?: () => void }) {
  return (
    <span className={`badge ${onClick ? 'clickable' : ''}`} onClick={onClick} role={onClick ? 'button' : undefined}
      tabIndex={onClick ? 0 : undefined} onKeyDown={(e) => onClick && (e.key === 'Enter' || e.key === ' ') && onClick()}>
      <span className="swatch" style={{ background: corClassificacao[valor] }} />
      {rotuloClassificacao(valor)}
    </span>
  )
}

export function Field({ rotulo, dica, children, className = '' }: { rotulo: string; dica?: ReactNode; children: ReactNode; className?: string }) {
  return (
    <label className={`field ${className}`}>
      <span>{rotulo}</span>
      {children}
      {dica && <small>{dica}</small>}
    </label>
  )
}

export function Tabs<T extends string>({ valor, opcoes, onChange }: { valor: T; opcoes: { valor: T; rotulo: ReactNode }[]; onChange: (v: T) => void }) {
  return (
    <div className="tabs" role="tablist">
      {opcoes.map((o) => (
        <button key={o.valor} role="tab" aria-selected={valor === o.valor} onClick={() => onChange(o.valor)}>{o.rotulo}</button>
      ))}
    </div>
  )
}
