import { ArrowLeftRight, Landmark } from 'lucide-react'
import type { Movimento } from '../api/types'
import { data, moeda } from '../lib/format'
import { ClassificacaoBadge, Vazio } from './ui'

export function MovimentosTabela({ itens, selecionados, onSelecionar, onEditar, mostrarConta = true }: {
  itens: Movimento[]
  selecionados: Set<string>
  onSelecionar: (ids: Set<string>) => void
  onEditar: (m: Movimento) => void
  mostrarConta?: boolean
}) {
  if (!itens.length) return <Vazio>Nenhum lançamento encontrado com esses filtros.</Vazio>
  const todos = itens.every((i) => selecionados.has(i.id))
  const alternar = (id: string) => {
    const s = new Set(selecionados)
    if (s.has(id)) s.delete(id); else s.add(id)
    onSelecionar(s)
  }
  return (
    <div className="table-wrap">
      <table className="table">
        <thead>
          <tr>
            <th style={{ width: 36 }}>
              <input type="checkbox" aria-label="Selecionar todos" checked={todos}
                onChange={() => onSelecionar(todos ? new Set() : new Set(itens.map((i) => i.id)))} />
            </th>
            <th>Data</th>
            <th>Descrição</th>
            <th>Categoria</th>
            <th>Classificação</th>
            <th>Tags</th>
            {mostrarConta && <th>Conta</th>}
            <th className="num">Valor</th>
          </tr>
        </thead>
        <tbody>
          {itens.map((m) => (
            <tr key={m.id} className="clickable" onClick={() => onEditar(m)}>
              <td onClick={(e) => e.stopPropagation()}>
                <input type="checkbox" aria-label={`Selecionar ${m.descricao}`} checked={selecionados.has(m.id)} onChange={() => alternar(m.id)} />
              </td>
              <td className="nowrap secondary">{data(m.data)}</td>
              <td style={{ maxWidth: 340 }}>
                <div className="truncate" title={m.descricaoOriginal ?? m.descricao}>{m.descricao}</div>
                {(m.transferenciaParId || m.financiamentoId) && (
                  <div className="muted" style={{ fontSize: 12, display: 'flex', alignItems: 'center', gap: 4 }}>
                    {m.transferenciaParId ? <><ArrowLeftRight size={12} /> com par em outra conta</> : <><Landmark size={12} /> parcela de financiamento</>}
                  </div>
                )}
              </td>
              <td className="secondary">{m.categoria ?? <span className="muted">—</span>}</td>
              <td><ClassificacaoBadge valor={m.classificacao} /></td>
              <td><div className="tags">{m.tags.map((t) => <span className="tag" key={t.id}>{t.nome}</span>)}</div></td>
              {mostrarConta && <td className="secondary nowrap">{m.conta ?? '—'}</td>}
              <td className="num">{m.tipo === 'Debito' ? '−' : '+'} {moeda(m.valor)}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}
