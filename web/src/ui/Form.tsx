import { useEffect, useState } from 'react'
import { api, type Row } from '../api'
import type { Field } from './types'

const label = (r: Row) => r.code ? `${r.code} – ${r.name}` : r.orderNumber ?? r.lotNumber ?? r.number ?? r.fullName ?? r.name ?? r.id
const cache = new Map<string, Promise<Row[]>>()
export const clearRefs = () => cache.clear()
export function refRows(path: string) {
  if (!cache.has(path)) cache.set(path, api(path + (path.includes('?') ? '&' : '?') + 'pageSize=500')
    .then((r: any) => (Array.isArray(r) ? r : r.items) as Row[]).catch(() => { cache.delete(path); return [] }))
  return cache.get(path)!
}
export function useRefs(paths: string[]) {
  const [maps, setMaps] = useState<Record<string, Map<string, string>>>({})
  const key = paths.join('|')
  useEffect(() => {
    let live = true
    Promise.all(paths.map(async p => [p, new Map((await refRows(p)).map(r => [r.id, label(r)]))] as const))
      .then(e => { if (live) setMaps(Object.fromEntries(e)) })
    return () => { live = false }
  }, [key])
  return maps
}

const pad = (n: number) => String(n).padStart(2, '0')
function toInput(f: Field, v: any) {
  if (v === undefined || v === null || v === '') return ''
  if (f.type === 'datetime') { const d = new Date(v); return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}` }
  if (f.type === 'time') return String(v).slice(0, 5)
  return v
}
function toValue(f: Field, v: any) {
  if (f.type === 'bool') return !!v
  if (v === '' || v === undefined) return f.type === 'number' && f.required ? 0 : null
  if (f.type === 'number') return Number(v)
  if (f.type === 'datetime') return new Date(v).toISOString()
  if (f.type === 'time' && String(v).length === 5) return v + ':00'
  return v
}

export function Form({ fields, initial, submitLabel = 'Save', onSubmit, onCancel }:
  { fields: Field[]; initial?: Row; submitLabel?: string; onSubmit: (body: Row) => Promise<void>; onCancel?: () => void }) {
  const [values, setValues] = useState<Row>(() => Object.fromEntries(fields.map(f =>
    [f.key, toInput(f, initial?.[f.key] ?? f.default ?? (f.type === 'bool' ? false : f.type === 'select' && f.required ? f.options?.[0] : ''))])))
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)
  const [refs, setRefs] = useState<Record<string, Row[]>>({})
  useEffect(() => { fields.filter(f => f.ref).forEach(f => refRows(f.ref!).then(rows => setRefs(r => ({ ...r, [f.ref!]: rows })))) }, [])
  const set = (k: string, v: any) => setValues(s => ({ ...s, [k]: v }))

  async function submit(e: React.FormEvent) {
    e.preventDefault(); setBusy(true); setError('')
    try { await onSubmit(Object.fromEntries(fields.map(f => [f.key, toValue(f, values[f.key])]))) }
    catch (ex) { setError((ex as Error).message) }
    finally { setBusy(false) }
  }
  return (
    <form className="form" onSubmit={submit}>
      {fields.map(f => (
        <label key={f.key} className={f.type === 'bool' ? 'check' : ''}>
          <span>{f.label}{f.required && ' *'}</span>
          {f.type === 'select' || f.type === 'ref' ? (
            <select required={f.required} value={values[f.key]} onChange={e => set(f.key, e.target.value)}>
              <option value="">—</option>
              {f.type === 'select' ? f.options!.map(o => <option key={o}>{o}</option>) : (refs[f.ref!] ?? []).map(r => <option key={r.id} value={r.id}>{label(r)}</option>)}
            </select>
          ) : f.type === 'bool' ? <input type="checkbox" checked={!!values[f.key]} onChange={e => set(f.key, e.target.checked)} />
            : f.type === 'textarea' ? <textarea required={f.required} value={values[f.key]} onChange={e => set(f.key, e.target.value)} />
            : <input type={f.type === 'datetime' ? 'datetime-local' : f.type ?? 'text'} step={f.type === 'number' ? 'any' : undefined}
                required={f.required} value={values[f.key]} onChange={e => set(f.key, e.target.value)} />}
        </label>
      ))}
      {error && <p className="error" role="alert">{error}</p>}
      <div className="buttons">
        <button disabled={busy}>{submitLabel}</button>
        {onCancel && <button type="button" className="secondary" onClick={onCancel}>Cancel</button>}
      </div>
    </form>
  )
}
