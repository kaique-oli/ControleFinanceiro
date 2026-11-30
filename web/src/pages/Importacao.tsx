import { useMutation, useQuery } from '@tanstack/react-query'
import { ArrowLeftRight, FileUp, RefreshCw, Undo2 } from 'lucide-react'
import { useRef, useState, type DragEvent } from 'react'
import { useNavigate } from 'react-router-dom'
import { api, ApiError, qs } from '../api/client'
import type { ArquivoImportado, ResultadoImportacao, Transferencia } from '../api/types'
import { useAuth } from '../auth/AuthContext'
import { useInvalidarMovimentos } from '../components/EditarMovimento'
import { Alerta, Card, Carregando, Erro, PageHeader, Tabs, Vazio } from '../components/ui'
import { MESES, data, moeda } from '../lib/format'

type Resultado = { arquivo: string; ok: true; r: ResultadoImportacao } | { arquivo: string; ok: false; erro: string }

export function Importacao() {
  const [aba, setAba] = useState<'arquivos' | 'transferencias'>('arquivos')
  return (
    <>
      <PageHeader titulo="Importação" descricao="Os extratos são a fonte dos lançamentos. Linhas repetidas entre extratos (OFX, PDF, CSV) nunca entram duas vezes." />
      <Tabs valor={aba} onChange={setAba} opcoes={[
        { valor: 'arquivos', rotulo: 'Extratos' },
        { valor: 'transferencias', rotulo: 'Transferências entre contas' },
      ]} />
      {aba === 'arquivos' ? <Arquivos /> : <Transferencias />}
    </>
  )
}

function Arquivos() {
  const { usuario } = useAuth()
  const navegar = useNavigate()
  const invalidar = useInvalidarMovimentos()
  const input = useRef<HTMLInputElement>(null)
  const [sobre, setSobre] = useState(false)
  const [enviando, setEnviando] = useState<string | null>(null)
  const [resultados, setResultados] = useState<Resultado[]>([])
  const lista = useQuery({ queryKey: ['importacoes'], queryFn: () => api<ArquivoImportado[]>('/api/importacao') })

  async function enviar(arquivos: FileList | File[]) {
    const novos: Resultado[] = []
    // sequencial: cada extrato considera o que os anteriores já trouxeram (sem duplicar)
    for (const arq of Array.from(arquivos)) {
      setEnviando(arq.name)
      const fd = new FormData()
      fd.append('arquivo', arq)
      try {
        novos.push({ arquivo: arq.name, ok: true, r: await api<ResultadoImportacao>('/api/importacao', { method: 'POST', body: fd }) })
      } catch (e) {
        novos.push({ arquivo: arq.name, ok: false, erro: e instanceof ApiError ? e.message : 'Falha no envio.' })
      }
    }
    setEnviando(null)
    setResultados(novos)
    invalidar()
  }

  const soltar = (e: DragEvent) => { e.preventDefault(); setSobre(false); if (e.dataTransfer.files.length) void enviar(e.dataTransfer.files) }

  return (
    <div className="stack">
      {usuario?.inicioExtratos && (
        <Alerta tipo="info">
          Controle por extratos a partir de <strong>{data(usuario.inicioExtratos)}</strong>. O período anterior vem do histórico da planilha;
          lançamentos de extrato anteriores a essa data são ignorados para não duplicar.
        </Alerta>
      )}
      <div className={`dropzone ${sobre ? 'over' : ''}`} role="button" tabIndex={0}
        onClick={() => input.current?.click()} onKeyDown={(e) => (e.key === 'Enter' || e.key === ' ') && input.current?.click()}
        onDragOver={(e) => { e.preventDefault(); setSobre(true) }} onDragLeave={() => setSobre(false)} onDrop={soltar}>
        {enviando ? <><span className="spinner" /><span>Importando {enviando}…</span></> : (
          <>
            <FileUp />
            <strong>Arraste os extratos aqui ou clique para escolher</strong>
            <span className="muted">OFX e CSV de qualquer banco · PDF do Itaú e do Nubank · até 5 MB cada</span>
          </>
        )}
        <input ref={input} type="file" multiple hidden accept=".ofx,.qfx,.csv,.pdf"
          onChange={(e) => { if (e.target.files?.length) void enviar(e.target.files); e.target.value = '' }} />
      </div>

      {resultados.map((x) => x.ok ? (
        <Alerta key={x.arquivo} tipo={x.r.linhasImportadas > 0 ? 'good' : 'info'}>
          <strong>{x.arquivo}</strong> · {x.r.conta}<br />
          {x.r.linhasImportadas} lançamento(s) novo(s) de {x.r.linhasNoArquivo}
          {x.r.duplicadasIgnoradas > 0 && <> · {x.r.duplicadasIgnoradas} já existiam</>}
          {x.r.anterioresAoInicioIgnoradas > 0 && <> · {x.r.anterioresAoInicioIgnoradas} anteriores ao início do controle (vêm da planilha)</>}
          {x.r.classificadasAutomaticamente > 0 && <> · {x.r.classificadasAutomaticamente} classificados automaticamente</>}
          {(x.r.transferenciasConciliadas + x.r.transferenciasInternasSemPar) > 0 && <> · {x.r.transferenciasConciliadas + x.r.transferenciasInternasSemPar} transferência(s) entre contas da família</>}
          {x.r.pagamentosFinanciamentoVinculados > 0 && <> · {x.r.pagamentosFinanciamentoVinculados} parcela(s) de financiamento</>}
        </Alerta>
      ) : <Alerta key={x.arquivo} tipo="bad"><strong>{x.arquivo}</strong>: {x.erro}</Alerta>)}

      <Card titulo="Extratos importados" className="flush">
        <Erro erro={lista.error} />
        {lista.isLoading ? <Carregando /> : !lista.data?.length ? <Vazio>Nenhum extrato importado ainda.</Vazio> : (
          <div className="table-wrap">
            <table className="table">
              <thead><tr>
                <th>Arquivo</th><th>Conta</th><th>Período</th><th className="num">Lançamentos</th>
                <th className="num">A classificar</th><th className="num">Débitos</th><th className="num">Créditos</th><th>Importado em</th>
              </tr></thead>
              <tbody>
                {lista.data.map((a) => (
                  <tr key={a.id} className="clickable" onClick={() => navegar(`/importacao/${a.id}`)}>
                    <td className="nowrap"><span className="badge">{a.formato.toUpperCase()}</span> {a.nomeArquivo}</td>
                    <td className="secondary nowrap">{a.conta}</td>
                    <td className="secondary nowrap">{data(a.periodoInicio)} – {data(a.periodoFim)}</td>
                    <td className="num">{a.quantidadeLinhas}{a.quantidadeDuplicadas > 0 && <span className="muted"> (+{a.quantidadeDuplicadas} repetidos)</span>}</td>
                    <td className="num">{a.naoClassificadas > 0 ? <span className="badge warn">{a.naoClassificadas}</span> : <span className="muted">0</span>}</td>
                    <td className="num">{moeda(a.totalDebitos)}</td>
                    <td className="num">{moeda(a.totalCreditos)}</td>
                    <td className="secondary nowrap">{new Date(a.importadoEm).toLocaleString('pt-BR', { dateStyle: 'short', timeStyle: 'short' })}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </Card>
    </div>
  )
}

function Transferencias() {
  const invalidar = useInvalidarMovimentos()
  const agora = new Date()
  const [ano, setAno] = useState(agora.getFullYear())
  const [mes, setMes] = useState<number | ''>(agora.getMonth() + 1)
  const lista = useQuery({
    queryKey: ['transferencias', ano, mes],
    queryFn: () => api<Transferencia[]>(`/api/importacao/transferencias${qs({ ano, mes })}`),
  })
  const conciliar = useMutation({
    mutationFn: () => api<{ pares: number; internasSemPar: number }>('/api/importacao/conciliar', { method: 'POST' }),
    onSuccess: invalidar,
  })
  const desfazer = useMutation({
    mutationFn: (id: string) => api(`/api/importacao/transferencias/${id}`, { method: 'DELETE' }),
    onSuccess: invalidar,
  })

  return (
    <div className="stack">
      <Alerta tipo="info">
        Movimentações entre contas da família (suas e dos outros membros) não contam como receita nem despesa.
        Com <strong>par</strong>, as duas pontas foram importadas; <strong>sem par</strong>, a descrição cita alguém ou uma conta da família.
        Se algo foi marcado por engano, use <em>Desfazer</em> — a linha não é remarcada depois.
      </Alerta>
      <Card titulo="Transferências identificadas" className="flush" acoes={<>
        <select className="select" aria-label="Ano" value={ano} onChange={(e) => setAno(Number(e.target.value))}>
          {[agora.getFullYear(), agora.getFullYear() - 1].map((a) => <option key={a} value={a}>{a}</option>)}
        </select>
        <select className="select" aria-label="Mês" value={mes} onChange={(e) => setMes(e.target.value ? Number(e.target.value) : '')}>
          <option value="">Ano inteiro</option>
          {MESES.map((m, i) => <option key={m} value={i + 1}>{m}</option>)}
        </select>
        <button className="btn" disabled={conciliar.isPending} onClick={() => conciliar.mutate()}><RefreshCw />Reprocessar</button>
      </>}>
        <Erro erro={lista.error ?? desfazer.error ?? conciliar.error} />
        {conciliar.data && <div style={{ padding: '0 20px 12px' }}><Alerta tipo="good">{conciliar.data.pares} par(es) e {conciliar.data.internasSemPar} interna(s) identificadas.</Alerta></div>}
        {lista.isLoading ? <Carregando /> : !lista.data?.length ? <Vazio icone={<ArrowLeftRight />}>Nenhuma transferência no período.</Vazio> : (
          <div className="table-wrap">
            <table className="table">
              <thead><tr><th>Data</th><th>Descrição</th><th>Conta</th><th>Outra ponta</th><th className="num">Valor</th><th /></tr></thead>
              <tbody>
                {lista.data.map((t) => (
                  <tr key={t.id}>
                    <td className="nowrap secondary">{data(t.data)}</td>
                    <td style={{ maxWidth: 320 }}><div className="truncate" title={t.descricao}>{t.descricao}</div></td>
                    <td className="secondary nowrap">{t.conta}</td>
                    <td className="secondary">
                      {t.par ? <span>{t.par.conta} <span className="muted">· {t.par.titular}</span></span> : <span className="badge">sem par</span>}
                    </td>
                    <td className="num">{t.tipo === 'Debito' ? '−' : '+'} {moeda(t.valor)}</td>
                    <td className="right">
                      <button className="btn sm ghost" disabled={desfazer.isPending} onClick={() => desfazer.mutate(t.id)} title="Voltar a contar como receita/despesa">
                        <Undo2 />Desfazer
                      </button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </Card>
    </div>
  )
}
