import { useCallback, useEffect, useState } from 'react'
import { api, type Row } from '../api'
import { useLive } from '../realtime'
import { DataPage, Tabs } from '../ui/DataPage'
import type { PageDef, Resource } from '../ui/types'

function LineBoard() {
  const [lines, setLines] = useState<Row[]>([])
  const [error, setError] = useState('')
  const load = useCallback(() => { api('/monitoring/lines').then(l => { setLines(l); setError('') }).catch(e => setError(e.message)) }, [])
  useEffect(load, [load])
  const live = useLive(['machine', 'line', 'notification'], load)
  return (
    <section>
      <div className="toolbar"><h1>Line monitor</h1><span className={`badge ${live ? 'Running' : 'Idle'}`}>{live ? 'Live' : 'Polling'}</span></div>
      {error && <p className="error">{error}</p>}
      <div className="cards">
        {lines.map(l => (
          <div className="card" key={l.id}>
            <div className="toolbar"><strong style={{ marginRight: 'auto' }}>{l.code} – {l.name}</strong><span className={`badge ${l.status}`}>{l.status}</span></div>
            <p>{l.order ? <>Order <strong>{l.order}</strong> ({l.orderStatus})</> : 'No active order'}<br /><small>Shift: {l.shift ?? 'none'} · Alerts (8 h): {l.alerts}</small></p>
            <b>{l.achievement}%</b>
            <div className="bar"><i style={{ width: `${Math.min(100, l.achievement)}%` }} /></div>
            <small>{l.good} good of {l.planned} planned · {l.rejected} rejected</small>
            <p>{l.machines.map((m: Row) => <span key={m.id} className={`badge ${m.status}`} title={m.name} style={{ marginRight: 4 }}>{m.code}: {m.status}</span>)}</p>
          </div>
        ))}
        {!lines.length && !error && <p>No production lines configured.</p>}
      </div>
    </section>
  )
}

const events: Resource = { endpoint: '/machine-event-history?sort=timestamp&desc=true', columns: [
  { key: 'timestamp', label: 'When', type: 'datetime' }, { key: 'machineId', label: 'Machine', ref: '/machines' }, { key: 'status', label: 'Status', type: 'status' },
  { key: 'goodCount', label: 'Good counter' }, { key: 'rejectedCount', label: 'Rejected counter' }, { key: 'faultCode', label: 'Fault' }, { key: 'source', label: 'Source' }] }
const thresholds: Resource = {
  endpoint: '/thresholds', createPermission: 'machines.manage', editable: true, deletable: true,
  fields: [{ key: 'machineId', label: 'Machine', type: 'ref', ref: '/machines', required: true }, { key: 'parameter', label: 'Parameter (temperature, pressure, speed…)', required: true },
    { key: 'minimum', label: 'Minimum', type: 'number' }, { key: 'maximum', label: 'Maximum', type: 'number' }],
  columns: [{ key: 'machineId', label: 'Machine', ref: '/machines' }, { key: 'parameter', label: 'Parameter' }, { key: 'minimum', label: 'Min' }, { key: 'maximum', label: 'Max' }]
}
const manual: Resource = {
  endpoint: '/machines', createPermission: 'production.view', columns: [{ key: 'code', label: 'Machine' }, { key: 'name', label: 'Name' }, { key: 'status', label: 'Status', type: 'status' }],
  actions: [
    { label: 'Set status', path: () => '/machine-events/manual', permission: 'production.record', fields: [
      { key: 'machineCode', label: 'Machine code', required: true }, { key: 'status', label: 'Status', type: 'select', options: ['Running', 'Idle', 'Stopped', 'Maintenance', 'Offline'], required: true },
      { key: 'faultCode', label: 'Fault code' }, { key: 'eventTimestamp', label: 'Time', type: 'datetime', required: true }] },
    { label: 'Use counter for line output', path: r => `/machines/${r.id}/monitoring?countsLineOutput=true`, permission: 'machines.manage' },
    { label: 'Stop using counter', path: r => `/machines/${r.id}/monitoring?countsLineOutput=false`, permission: 'machines.manage' }
  ]
}

function Notifications() {
  const [items, setItems] = useState<Row[]>([])
  const load = useCallback(() => { api('/notifications').then(setItems).catch(() => {}) }, [])
  useEffect(load, [load])
  useLive(['notification'], load)
  return <section><div className="toolbar"><h1>Alerts</h1></div><div className="table"><table><tbody>
    {items.map(n => <tr key={n.id} style={{ opacity: n.read ? .55 : 1 }}>
      <td><span className={`badge ${n.severity}`}>{n.severity}</span></td><td><strong>{n.title}</strong><br />{n.message}</td><td>{new Date(n.createdAt).toLocaleString()}</td>
      <td>{!n.read && <button className="link" onClick={() => api(`/notifications/${n.id}/read`, 'POST').then(load)}>Mark read</button>}</td></tr>)}
    {!items.length && <tr><td className="empty">No alerts</td></tr>}
  </tbody></table></div></section>
}

export const pages: PageDef[] = [
  { path: '/monitor', title: 'Line monitor', permission: 'production.view', order: 10, element: <LineBoard /> },
  { path: '/monitoring', title: 'Machine data', permission: 'production.view', order: 31, element: <Tabs tabs={[
    { title: 'Status', node: <DataPage title="Machine status" resource={manual} /> },
    { title: 'Event history', node: <DataPage title="Machine events" resource={events} /> },
    { title: 'Thresholds', node: <DataPage title="Thresholds" resource={thresholds} /> }]} /> },
  { path: '/alerts', title: 'Alerts', order: 80, element: <Notifications /> }
]
