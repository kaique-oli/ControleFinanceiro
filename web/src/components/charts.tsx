import { BarChart3, Table2 } from 'lucide-react'
import { useState, type ReactNode } from 'react'
import {
  Bar, BarChart, CartesianGrid, Line, LineChart, ReferenceLine, ResponsiveContainer, Tooltip, XAxis, YAxis,
} from 'recharts'
import { moeda, moedaCompacta } from '../lib/format'
import { Card, Vazio } from './ui'

/* Especificações (dataviz): colunas ≤ 24px com topo arredondado 4px e base reta; 2px de vão entre colunas;
   linhas 2px; grade hairline sólida e recessiva; texto sempre em tinta neutra, nunca na cor da série. */

export interface Serie { chave: string; nome: string; cor: string }

const eixo = { fill: 'var(--ink-muted)', fontSize: 12 }

export function Legenda({ series, linha }: { series: Serie[]; linha?: boolean }) {
  if (series.length < 2) return null
  return (
    <div className="legend" aria-hidden="true">
      {series.map((s) => (
        <span key={s.chave}>
          {linha ? <span className="line-key" style={{ background: s.cor }} /> : <span className="swatch" style={{ background: s.cor }} />}
          {s.nome}
        </span>
      ))}
    </div>
  )
}

interface ItemTooltip { dataKey?: string | number; value?: number | string; color?: string; name?: string }
function DicaGrafico({ active, payload, label, series, rotulo }: {
  active?: boolean; payload?: ItemTooltip[]; label?: string | number; series: Serie[]; rotulo?: (l: string | number) => string
}) {
  if (!active || !payload?.length) return null
  return (
    <div className="tooltip">
      <div className="tooltip-title">{rotulo ? rotulo(label ?? '') : label}</div>
      {series.map((s) => {
        const p = payload.find((x) => x.dataKey === s.chave)
        if (!p) return null
        return (
          <div className="tooltip-row" key={s.chave}>
            <span><span className="swatch" style={{ background: s.cor }} />{s.nome}</span>
            <strong className="num">{moeda(Number(p.value))}</strong>
          </div>
        )
      })}
    </div>
  )
}

/** Card de gráfico com alternância Gráfico | Tabela (a tabela é a versão acessível dos mesmos dados). */
export function ChartCard({ titulo, descricao, series, linha, grafico, tabela, acoes, className }: {
  titulo: string; descricao?: ReactNode; series?: Serie[]; linha?: boolean; grafico: ReactNode; tabela: ReactNode; acoes?: ReactNode; className?: string
}) {
  const [modo, setModo] = useState<'grafico' | 'tabela'>('grafico')
  return (
    <Card titulo={titulo} descricao={descricao} className={className} acoes={
      <>
        {acoes}
        <div className="segmented" role="group" aria-label="Visualização">
          <button aria-pressed={modo === 'grafico'} onClick={() => setModo('grafico')} title="Gráfico"><BarChart3 /><span className="sr-only">Gráfico</span></button>
          <button aria-pressed={modo === 'tabela'} onClick={() => setModo('tabela')} title="Tabela"><Table2 /><span className="sr-only">Tabela</span></button>
        </div>
      </>
    }>
      {modo === 'grafico' ? (
        <div className="stack" style={{ gap: 12 }}>
          {series && <Legenda series={series} linha={linha} />}
          {grafico}
        </div>
      ) : <div className="table-wrap">{tabela}</div>}
    </Card>
  )
}

/** Colunas agrupadas (ex.: receita × despesa por mês). */
export function Colunas({ dados, x, series, rotuloX, rotuloDica, alto }: {
  dados: object[]; x: string; series: Serie[]; rotuloX?: (v: string | number) => string; rotuloDica?: (v: string | number) => string; alto?: boolean
}) {
  if (!dados.length) return <Vazio>Sem dados no período.</Vazio>
  return (
    <div className={`chart ${alto ? 'tall' : ''}`}>
      <ResponsiveContainer>
        <BarChart data={dados} barGap={2} barCategoryGap="28%" margin={{ top: 8, right: 4, bottom: 0, left: 4 }}>
          <CartesianGrid vertical={false} stroke="var(--grid)" />
          <XAxis dataKey={x} tick={eixo} tickLine={false} axisLine={{ stroke: 'var(--axis)' }} tickFormatter={rotuloX} interval="preserveStartEnd" />
          <YAxis tick={eixo} tickLine={false} axisLine={false} tickFormatter={moedaCompacta} width={72} />
          <ReferenceLine y={0} stroke="var(--axis)" />
          <Tooltip cursor={{ fill: 'var(--surface-hover)' }}
            content={(p) => <DicaGrafico {...(p as object)} series={series} rotulo={rotuloDica ?? rotuloX} />} />
          {series.map((s) => (
            <Bar key={s.chave} dataKey={s.chave} name={s.nome} fill={s.cor} maxBarSize={24} radius={[4, 4, 0, 0]} isAnimationActive={false} />
          ))}
        </BarChart>
      </ResponsiveContainer>
    </div>
  )
}

/** Linha(s) ao longo do tempo (ex.: saldo devedor). */
export function Linhas({ dados, x, series, rotuloX, rotuloDica }: {
  dados: object[]; x: string; series: Serie[]; rotuloX?: (v: string | number) => string; rotuloDica?: (v: string | number) => string
}) {
  if (!dados.length) return <Vazio>Sem dados.</Vazio>
  return (
    <div className="chart">
      <ResponsiveContainer>
        <LineChart data={dados} margin={{ top: 8, right: 12, bottom: 0, left: 4 }}>
          <CartesianGrid vertical={false} stroke="var(--grid)" />
          <XAxis dataKey={x} tick={eixo} tickLine={false} axisLine={{ stroke: 'var(--axis)' }} tickFormatter={rotuloX} minTickGap={32} />
          <YAxis tick={eixo} tickLine={false} axisLine={false} tickFormatter={moedaCompacta} width={72} />
          <Tooltip cursor={{ stroke: 'var(--axis)' }}
            content={(p) => <DicaGrafico {...(p as object)} series={series} rotulo={rotuloDica ?? rotuloX} />} />
          {series.map((s) => (
            <Line key={s.chave} dataKey={s.chave} name={s.nome} stroke={s.cor} strokeWidth={2} dot={false}
              activeDot={{ r: 5, stroke: 'var(--surface)', strokeWidth: 2 }} isAnimationActive={false} />
          ))}
        </LineChart>
      </ResponsiveContainer>
    </div>
  )
}

/** Ranking em barras horizontais finas (HTML): rótulo e valor em tinta neutra, barra na cor da entidade. */
export function Ranking({ itens, cor, limite = 8, total, rotulo }: {
  itens: { item: string; valor: number }[]; cor: string | ((item: string) => string); limite?: number; total?: number; rotulo?: (item: string) => string
}) {
  if (!itens.length) return <Vazio>Sem lançamentos.</Vazio>
  const topo = itens.slice(0, limite)
  const resto = itens.slice(limite).reduce((s, i) => s + i.valor, 0)
  const linhas = resto > 0 ? [...topo, { item: `Outras (${itens.length - limite})`, valor: resto }] : topo
  const max = Math.max(...linhas.map((l) => l.valor), 1)
  const soma = total ?? itens.reduce((s, i) => s + i.valor, 0)
  return (
    <div className="bars">
      {linhas.map((l) => (
        <div className="bar-row" key={l.item} title={`${rotulo ? rotulo(l.item) : l.item}: ${moeda(l.valor)}`}>
          <span className="truncate">{rotulo ? rotulo(l.item) : l.item}</span>
          <span className="num secondary">{moeda(l.valor)} <span className="muted">· {soma ? Math.round((l.valor / soma) * 100) : 0}%</span></span>
          <div className="bar-track">
            <div className="bar-fill" style={{ width: `${(l.valor / max) * 100}%`, background: typeof cor === 'function' ? cor(l.item) : cor }} />
          </div>
        </div>
      ))}
    </div>
  )
}

export function TabelaValores({ linhas, colunas }: { linhas: { rotulo: string; valores: number[] }[]; colunas: string[] }) {
  return (
    <table className="table">
      <thead><tr><th />{colunas.map((c) => <th key={c} className="num">{c}</th>)}</tr></thead>
      <tbody>
        {linhas.map((l) => (
          <tr key={l.rotulo}><td>{l.rotulo}</td>{l.valores.map((v, i) => <td key={i} className="num">{moeda(v)}</td>)}</tr>
        ))}
      </tbody>
    </table>
  )
}
