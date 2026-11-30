import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { api } from '../api/client'
import type { Financiamento, FinanciamentoRequest, Sistema } from '../api/types'
import { hojeIso } from '../lib/format'
import { Dialog, Erro, Field } from './ui'

const vazio: FinanciamentoRequest = {
  descricao: '', instituicao: 'Caixa Econômica Federal', numeroContrato: '', sistema: 'Sac',
  valorFinanciado: 0, prazoContratadoMeses: 360, taxaJurosNominalAnual: 0, taxaJurosEfetivaAnual: 0,
  saldoDevedor: 0, prazoRestanteMeses: 0, dataReferenciaSaldo: hojeIso(), valorParcelaAtual: null, indiceCorrecao: 'TR',
  identificadorExtrato: null,
}

function deFinanciamento(f: Financiamento): FinanciamentoRequest {
  return {
    descricao: f.descricao, instituicao: f.instituicao, numeroContrato: f.numeroContrato, sistema: f.sistema,
    valorFinanciado: f.valorFinanciado, prazoContratadoMeses: f.prazoContratadoMeses,
    taxaJurosNominalAnual: f.taxaJurosNominalAnual, taxaJurosEfetivaAnual: f.taxaJurosEfetivaAnual,
    saldoDevedor: f.saldoDevedor, prazoRestanteMeses: f.prazoRestanteMeses, dataReferenciaSaldo: f.dataReferenciaSaldo,
    encargosMensais: f.encargosMensais, indiceCorrecao: f.indiceCorrecao, dataContratacao: f.dataContratacao,
    diaVencimento: f.diaVencimento, contaId: f.contaId, ativo: f.ativo, identificadorExtrato: f.identificadorExtrato ?? '',
  }
}

export function FinanciamentoForm({ financiamento, onFechar }: { financiamento?: Financiamento; onFechar: () => void }) {
  const qc = useQueryClient()
  const [f, setF] = useState<FinanciamentoRequest>(financiamento ? deFinanciamento(financiamento) : vazio)
  const set = <K extends keyof FinanciamentoRequest>(k: K, v: FinanciamentoRequest[K]) => setF((x) => ({ ...x, [k]: v }))
  const n = (v: string) => (v === '' ? 0 : Number(v))

  const salvar = useMutation({
    mutationFn: () => {
      const corpo = { ...f, identificadorExtrato: f.identificadorExtrato === '' && !financiamento ? null : f.identificadorExtrato }
      return financiamento
        ? api<Financiamento>(`/api/financiamentos/${financiamento.id}`, { method: 'PUT', body: corpo })
        : api<Financiamento>('/api/financiamentos', { method: 'POST', body: corpo })
    },
    onSuccess: () => {
      for (const k of ['financiamentos', 'resumo', 'movimentos']) void qc.invalidateQueries({ queryKey: [k] })
      onFechar()
    },
  })

  return (
    <Dialog titulo={financiamento ? 'Editar financiamento' : 'Novo financiamento'} aberto onFechar={onFechar} largo
      rodape={<>
        <button className="btn" onClick={onFechar}>Cancelar</button>
        <button className="btn primary" disabled={salvar.isPending} onClick={() => salvar.mutate()}>{salvar.isPending ? 'Salvando…' : 'Salvar'}</button>
      </>}>
      <div className="stack">
        <Erro erro={salvar.error} />
        <div className="form-grid">
          <Field rotulo="Descrição"><input className="input" value={f.descricao} onChange={(e) => set('descricao', e.target.value)} placeholder="Apto Santa Paula" /></Field>
          <Field rotulo="Instituição"><input className="input" value={f.instituicao} onChange={(e) => set('instituicao', e.target.value)} /></Field>
          <Field rotulo="Nº do contrato"><input className="input" value={f.numeroContrato} onChange={(e) => set('numeroContrato', e.target.value)} /></Field>
          <Field rotulo="Sistema de amortização">
            <select className="select" value={f.sistema} onChange={(e) => set('sistema', e.target.value as Sistema)}>
              <option value="Sac">SAC (amortização constante)</option>
              <option value="Price">Price (parcela constante)</option>
            </select>
          </Field>
          <Field rotulo="Valor financiado (R$)"><input className="input" type="number" step="0.01" value={f.valorFinanciado} onChange={(e) => set('valorFinanciado', n(e.target.value))} /></Field>
          <Field rotulo="Prazo contratado (meses)"><input className="input" type="number" value={f.prazoContratadoMeses} onChange={(e) => set('prazoContratadoMeses', n(e.target.value))} /></Field>
          <Field rotulo="Juros nominais (% a.a.)"><input className="input" type="number" step="0.0001" value={f.taxaJurosNominalAnual} onChange={(e) => set('taxaJurosNominalAnual', n(e.target.value))} /></Field>
          <Field rotulo="Juros efetivos (% a.a.)"><input className="input" type="number" step="0.0001" value={f.taxaJurosEfetivaAnual} onChange={(e) => set('taxaJurosEfetivaAnual', n(e.target.value))} /></Field>
          <Field rotulo="Saldo devedor (R$)"><input className="input" type="number" step="0.01" value={f.saldoDevedor} onChange={(e) => set('saldoDevedor', n(e.target.value))} /></Field>
          <Field rotulo="Prazo restante (meses)"><input className="input" type="number" value={f.prazoRestanteMeses} onChange={(e) => set('prazoRestanteMeses', n(e.target.value))} /></Field>
          <Field rotulo="Data do saldo" dica="Pagamentos posteriores a esta data, vindos do extrato, atualizam o saldo">
            <input className="input" type="date" value={f.dataReferenciaSaldo} onChange={(e) => set('dataReferenciaSaldo', e.target.value)} />
          </Field>
          {financiamento ? (
            <Field rotulo="Encargos mensais (R$)" dica="Seguros MIP/DFI e taxa de administração">
              <input className="input" type="number" step="0.01" value={f.encargosMensais ?? 0} onChange={(e) => set('encargosMensais', n(e.target.value))} />
            </Field>
          ) : (
            <Field rotulo="Parcela atual (R$)" dica="Usada para calcular seguros e taxas embutidos">
              <input className="input" type="number" step="0.01" value={f.valorParcelaAtual ?? ''} onChange={(e) => set('valorParcelaAtual', e.target.value ? Number(e.target.value) : null)} />
            </Field>
          )}
          <Field rotulo="Identificador no extrato" className="full"
            dica="Texto do pagamento no extrato (ex.: CAIXA - HABITACAO). Em branco: padrão da Caixa no cadastro.">
            <input className="input" value={f.identificadorExtrato ?? ''} onChange={(e) => set('identificadorExtrato', e.target.value)} />
          </Field>
        </div>
      </div>
    </Dialog>
  )
}
