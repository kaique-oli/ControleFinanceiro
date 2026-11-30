import { Navigate, Route, Routes, useLocation } from 'react-router-dom'
import { useAuth } from './auth/AuthContext'
import { Layout } from './components/Layout'
import { Contas } from './pages/Contas'
import { Dashboard } from './pages/Dashboard'
import { FinanciamentoDetalhe } from './pages/FinanciamentoDetalhe'
import { Financiamentos } from './pages/Financiamentos'
import { Importacao } from './pages/Importacao'
import { ImportacaoDetalhe } from './pages/ImportacaoDetalhe'
import { Login } from './pages/Login'
import { Movimentos } from './pages/Movimentos'
import { Projecao } from './pages/Projecao'
import { TagsPagina } from './pages/Tags'
import { TrocarSenha } from './pages/TrocarSenha'
import { Usuarios } from './pages/Usuarios'

function Protegido({ children }: { children: React.ReactNode }) {
  const { usuario } = useAuth()
  const local = useLocation()
  if (!usuario) return <Navigate to="/login" replace state={{ de: local.pathname }} />
  if (usuario.deveTrocarSenha) return <Navigate to="/trocar-senha" replace />
  return <>{children}</>
}

function SoAdmin({ children }: { children: React.ReactNode }) {
  const { ehAdmin } = useAuth()
  return ehAdmin ? <>{children}</> : <Navigate to="/" replace />
}

export default function App() {
  const { usuario } = useAuth()
  return (
    <Routes>
      <Route path="/login" element={usuario && !usuario.deveTrocarSenha ? <Navigate to="/" replace /> : <Login />} />
      <Route path="/trocar-senha" element={usuario ? <TrocarSenha /> : <Navigate to="/login" replace />} />
      <Route element={<Protegido><Layout /></Protegido>}>
        <Route index element={<Dashboard />} />
        <Route path="projecao" element={<Projecao />} />
        <Route path="gastos" element={<Movimentos key="gastos" tipo="Debito" />} />
        <Route path="receitas" element={<Movimentos key="receitas" tipo="Credito" />} />
        <Route path="importacao" element={<Importacao />} />
        <Route path="importacao/:id" element={<ImportacaoDetalhe />} />
        <Route path="financiamentos" element={<Financiamentos />} />
        <Route path="financiamentos/:id" element={<FinanciamentoDetalhe />} />
        <Route path="contas" element={<Contas />} />
        <Route path="tags" element={<TagsPagina />} />
        <Route path="usuarios" element={<SoAdmin><Usuarios /></SoAdmin>} />
      </Route>
      <Route path="*" element={<Navigate to="/" replace />} />
    </Routes>
  )
}
