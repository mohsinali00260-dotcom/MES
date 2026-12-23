import { createRoot } from 'react-dom/client'
import { BrowserRouter, NavLink, Navigate, Route, Routes } from 'react-router-dom'
import { AuthProvider, useAuth } from './auth'
import Login from './Login'
import type { PageDef } from './ui/types'
import './styles.css'

// Every file in features/ contributes its pages, so adding a module needs no edits here.
const modules = import.meta.glob<{ pages: PageDef[] }>('./features/*.tsx', { eager: true })
const pages = Object.values(modules).flatMap(m => m.pages).sort((a, b) => a.order - b.order)

function Shell() {
  const { session, signOut, can } = useAuth()
  if (!session) return <Login />
  const mine = pages.filter(p => !p.permission || can(p.permission))
  return (
    <div className="shell">
      <nav>
        <strong>MES</strong>
        {mine.map(p => <NavLink key={p.path} to={p.path} end>{p.title}</NavLink>)}
        <div className="me"><span>{session.fullName}<br /><small>{session.role}</small></span><button className="secondary" onClick={signOut}>Sign out</button></div>
      </nav>
      <main>
        <Routes>
          {mine.map(p => <Route key={p.path} path={p.path} element={<div key={p.path}>{p.element}</div>} />)}
          <Route path="*" element={mine[0] ? <Navigate to={mine[0].path} replace /> : <p>No modules available.</p>} />
        </Routes>
      </main>
    </div>
  )
}
createRoot(document.getElementById('root')!).render(<AuthProvider><BrowserRouter><Shell /></BrowserRouter></AuthProvider>)
