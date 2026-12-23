import { useCallback, useEffect, useState, type ReactNode } from 'react'
import { api, type Row } from '../api'
import { useAuth } from '../auth'
import { Form, useRefs, clearRefs } from './Form'
import type { Action, Column, Resource } from './types'

export const fmt = (c: Column, r: Row, refs: Record<string, Map<string, string>>): ReactNode => {
  if (c.render) return c.render(r)
  const v = r[c.key]
  if (v === null || v === undefined || v === '') return '—'
  if (c.ref) return refs[c.ref]?.get(v) ?? '…'
  if (c.type === 'datetime') return new Date(v).toLocaleString()
  if (c.type === 'bool') return v ? 'Yes' : 'No'
  if (c.type === 'percent') return `${v}%`
  if (c.type === 'status') return <span className={`badge ${v}`}>{v}</span>
  return String(v)
}

export function Modal({ title, children }: { title: string; children: ReactNode }) {
  return <div className="backdrop"><div className="modal" role="dialog" aria-label={title}><h2>{title}</h2>{children}</div></div>
}

export function DataPage({ title, resource: res, refresh = 0, header }: { title: string; resource: Resource; refresh?: number; header?: ReactNode }) {
  const { can } = useAuth()
  const [rows, setRows] = useState<Row[]>([])
  const [total, setTotal] = useState(0)
  const [page, setPage] = useState(1)
  const [search, setSearch] = useState('')
  const [error, setError] = useState('')
  const [edit, setEdit] = useState<Row | 'new' | null>(null)
  const [acting, setActing] = useState<{ action: Action; row: Row } | null>(null)
  const refs = useRefs(res.columns.flatMap(c => c.ref ? [c.ref] : []))
  const size = 20

  const load = useCallback(async () => {
    try {
      const sep = res.endpoint.includes('?') ? '&' : '?'
      const data = await api(`${res.endpoint}${sep}page=${page}&pageSize=${size}&search=${encodeURIComponent(search)}`)
      if (Array.isArray(data)) {
        // Summary endpoints return everything, so filter and page here.
        const found = data.filter(r => JSON.stringify(r).toLowerCase().includes(search.toLowerCase()))
        setRows(found.slice((page - 1) * size, page * size)); setTotal(found.length)
      } else { setRows(data.items); setTotal(data.total) }
      setError('')
    } catch (e) { setError((e as Error).message) }
  }, [res.endpoint, page, search])
  useEffect(() => { load() }, [load, refresh])

  const base = res.endpoint.split('?')[0]
  const done = async () => { setEdit(null); setActing(null); clearRefs(); await load() }
  const run = async (action: Action, row: Row) => {
    if (action.fields) return setActing({ action, row })
    if (action.confirm && !window.confirm(action.confirm)) return
    try { await api(action.path(row), action.method ?? 'POST'); await done() } catch (e) { setError((e as Error).message) }
  }
  const remove = (r: Row) => run({ label: 'Delete', path: () => `${base}/${r.id}`, method: 'DELETE', permission: '', confirm: 'Delete this record?' }, r)
  const writable = !!res.createPermission && can(res.createPermission)

  return (
    <section>
      <div className="toolbar">
        <h1>{title}</h1>
        <input placeholder="Search" aria-label="Search" value={search} onChange={e => { setSearch(e.target.value); setPage(1) }} />
        {writable && res.fields && <button onClick={() => setEdit('new')}>{res.createLabel ?? 'Add'}</button>}
      </div>
      {header}
      {error && <p className="error" role="alert">{error}</p>}
      <div className="table"><table>
        <thead><tr>{res.columns.map(c => <th key={c.key}>{c.label}</th>)}<th /></tr></thead>
        <tbody>
          {rows.map(r => (
            <tr key={r.id}>
              {res.columns.map(c => <td key={c.key}>{fmt(c, r, refs)}</td>)}
              <td className="actions">
                {writable && res.editable && <button className="link" onClick={() => setEdit(r)}>Edit</button>}
                {writable && res.deletable && <button className="link" onClick={() => remove(r)}>Delete</button>}
                {res.actions?.filter(a => can(a.permission) && (a.show?.(r) ?? true)).map(a =>
                  <button key={a.label} className="link" onClick={() => run(a, r)}>{a.label}</button>)}
              </td>
            </tr>
          ))}
          {!rows.length && <tr><td colSpan={res.columns.length + 1} className="empty">No records</td></tr>}
        </tbody>
      </table></div>
      {total > size && <div className="pager">
        <button className="secondary" disabled={page === 1} onClick={() => setPage(page - 1)}>Previous</button>
        <span>Page {page} of {Math.ceil(total / size)}</span>
        <button className="secondary" disabled={page * size >= total} onClick={() => setPage(page + 1)}>Next</button>
      </div>}
      {edit && <Modal title={edit === 'new' ? res.createLabel ?? `New ${title}` : `Edit`}>
        <Form fields={res.fields!} initial={edit === 'new' ? undefined : edit} onCancel={() => setEdit(null)}
          onSubmit={async body => { await api(edit === 'new' ? base : `${base}/${edit.id}`, edit === 'new' ? 'POST' : 'PUT', body); await done() }} />
      </Modal>}
      {acting && <Modal title={acting.action.label}>
        <Form fields={acting.action.fields!} initial={{ ...acting.row, machineCode: acting.row.code, orderId: acting.row.id, eventTimestamp: new Date().toISOString() }} submitLabel={acting.action.label} onCancel={() => setActing(null)}
          onSubmit={async body => { await api(acting.action.path(acting.row), acting.action.method ?? 'POST', body); await done() }} />
      </Modal>}
    </section>
  )
}

export function Tabs({ tabs }: { tabs: { title: string; node: ReactNode }[] }) {
  const [i, setI] = useState(0)
  return <>
    <div className="tabs">{tabs.map((t, n) => <button key={t.title} className={n === i ? 'on' : ''} onClick={() => setI(n)}>{t.title}</button>)}</div>
    <div key={i}>{tabs[i].node}</div>
  </>
}
