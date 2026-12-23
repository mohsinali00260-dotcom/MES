import { createContext, useContext, useEffect, useState, type ReactNode } from 'react'
import { api, loadSession, saveSession, setUnauthorized, type Session } from './api'
import { clearRefs } from './ui/Form'

type Auth = { session: Session | null; signIn: (email: string, password: string) => Promise<void>; signOut: () => Promise<void>; can: (p: string) => boolean }
const Context = createContext<Auth>(null!)
export const useAuth = () => useContext(Context)

export function AuthProvider({ children }: { children: ReactNode }) {
  const [session, set] = useState(loadSession)
  const update = (s: Session | null) => { saveSession(s); clearRefs(); set(s) }
  useEffect(() => { setUnauthorized(() => update(null)) }, [])
  useEffect(() => {
    if (!session) return
    const t = setTimeout(() => update(null), Math.max(0, new Date(session.expires).getTime() - Date.now()))
    return () => clearTimeout(t)
  }, [session])
  return <Context.Provider value={{
    session,
    signIn: async (email, password) => update(await api<Session>('/auth/login', 'POST', { email, password })),
    signOut: async () => { try { await api('/auth/logout', 'POST') } finally { update(null) } },
    can: p => !!session?.permissions.includes(p)
  }}>{children}</Context.Provider>
}
