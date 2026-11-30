import {
  ArrowDownCircle, ArrowUpCircle, Building2, FileUp, Home, Landmark, LineChart, LogOut, Moon, Sun, Tags, Users, Wallet,
} from 'lucide-react'
import { useEffect, useState } from 'react'
import { NavLink, Outlet } from 'react-router-dom'
import { useAuth } from '../auth/AuthContext'

type Tema = 'light' | 'dark' | null

function useTema() {
  const [tema, setTema] = useState<Tema>(() => {
    try { return (localStorage.getItem('cf.tema') as Tema) ?? null } catch { return null }
  })
  useEffect(() => {
    if (tema) document.documentElement.dataset.theme = tema
    else delete document.documentElement.dataset.theme
    try { if (tema) localStorage.setItem('cf.tema', tema); else localStorage.removeItem('cf.tema') } catch { /* sem storage */ }
  }, [tema])
  const escuroAgora = tema ? tema === 'dark' : window.matchMedia('(prefers-color-scheme: dark)').matches
  return { escuro: escuroAgora, alternar: () => setTema(escuroAgora ? 'light' : 'dark') }
}

export function Layout() {
  const { usuario, ehAdmin, sair } = useAuth()
  const { escuro, alternar } = useTema()
  const link = ({ isActive }: { isActive: boolean }) => `nav-link ${isActive ? 'active' : ''}`

  return (
    <div className="shell">
      <aside className="sidebar">
        <div className="brand"><span className="brand-mark"><Wallet size={16} /></span>Controle Financeiro</div>

        <NavLink to="/" end className={link}><Home />Dashboard</NavLink>
        <NavLink to="/projecao" className={link}><LineChart />Projeção</NavLink>

        <div className="nav-section">Lançamentos</div>
        <NavLink to="/gastos" className={link}><ArrowUpCircle />Gastos</NavLink>
        <NavLink to="/receitas" className={link}><ArrowDownCircle />Receitas</NavLink>
        <NavLink to="/importacao" className={link}><FileUp />Importação</NavLink>

        <div className="nav-section">Patrimônio</div>
        <NavLink to="/financiamentos" className={link}><Landmark />Financiamentos</NavLink>
        <NavLink to="/contas" className={link}><Building2 />Contas</NavLink>
        <NavLink to="/tags" className={link}><Tags />Tags</NavLink>

        {ehAdmin && (<>
          <div className="nav-section">Administração</div>
          <NavLink to="/usuarios" className={link}><Users />Usuários</NavLink>
        </>)}

        <div className="sidebar-footer">
          <div className="user-chip">
            <strong>{usuario?.nome}</strong>
            <span className="muted">{usuario?.familia ?? usuario?.email}</span>
          </div>
          <button className="nav-link btn ghost" style={{ justifyContent: 'flex-start' }} onClick={alternar}>
            {escuro ? <Sun /> : <Moon />}{escuro ? 'Tema claro' : 'Tema escuro'}
          </button>
          <button className="nav-link btn ghost" style={{ justifyContent: 'flex-start' }} onClick={() => void sair()}>
            <LogOut />Sair
          </button>
        </div>
      </aside>
      <main className="main"><Outlet /></main>
    </div>
  )
}
