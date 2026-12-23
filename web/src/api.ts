export type Row = Record<string, any>
export type Session = { token: string; expires: string; fullName: string; role: string; permissions: string[] }

const KEY = 'mes.session'
export function loadSession(): Session | null {
  try {
    const s = JSON.parse(sessionStorage.getItem(KEY) ?? 'null') as Session | null
    return s && new Date(s.expires) > new Date() ? s : null
  } catch { return null }
}
export function saveSession(s: Session | null) {
  try { s ? sessionStorage.setItem(KEY, JSON.stringify(s)) : sessionStorage.removeItem(KEY) } catch { /* storage unavailable */ }
  current = s
}
let current = loadSession()
export const token = () => current?.token ?? ''
export let onUnauthorized = () => {}
export const setUnauthorized = (f: () => void) => { onUnauthorized = f }

async function send(path: string, method: string, body?: unknown) {
  const res = await fetch('/api/v1' + path, {
    method,
    headers: { ...(body ? { 'Content-Type': 'application/json' } : {}), ...(current ? { Authorization: `Bearer ${current.token}` } : {}) },
    body: body ? JSON.stringify(body) : undefined
  })
  if (res.status === 401 && current) onUnauthorized()
  if (!res.ok) {
    const problem = await res.json().catch(() => null)
    throw new Error(problem?.title ?? `Request failed (${res.status})`)
  }
  return res
}
export async function api<T = any>(path: string, method = 'GET', body?: unknown): Promise<T> {
  const res = await send(path, method, body)
  const text = await res.text()
  return (text ? JSON.parse(text) : undefined) as T
}
export async function download(path: string, fileName: string) {
  const url = URL.createObjectURL(await (await send(path, 'GET')).blob())
  const a = document.createElement('a')
  a.href = url; a.download = fileName; a.click()
  URL.revokeObjectURL(url)
}
