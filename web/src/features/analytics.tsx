import { useCallback, useEffect, useState } from 'react'
import { api, download, type Row } from '../api'
import { DataPage, Tabs } from '../ui/DataPage'
import { refRows } from '../ui/Form'
import { useLive } from '../realtime'
import type { PageDef, Resource } from '../ui/types'

const day = (offset: number) => { const d = new Date(); d.setDate(d.getDate() + offset); return d.toLocaleDateString('en-CA') }
type Filters = Record<string, string>
const query = (f: Filters) => new URLSearchParams(Object.entries(f).filter(([, v]) => v)).toString()

function FilterBar({ value, onChange }: { value: Filters; onChange: (f: Filters) => void }) {
  const [lists, setLists] = useState<Record<string, Row[]>>({})
  useEffect(() => {
    for (const [k, path] of [['plantId', '/plants'], ['departmentId', '/departments'], ['lineId', '/production-lines'], ['shiftId', '/shifts']])
      refRows(path).then(rows => setLists(l => ({ ...l, [k]: rows })))
  }, [])
  const set = (k: string, v: string) => onChange({ ...value, [k]: v })
  return <div className="filters">
    <label>From<input type="date" value={value.from} onChange={e => set('from', e.target.value)} /></label>
    <label>To<input type="date" value={value.to} onChange={e => set('to', e.target.value)} /></label>
    {[['plantId', 'Plant'], ['departmentId', 'Department'], ['lineId', 'Line'], ['shiftId', 'Shift']].map(([k, l]) =>
      <label key={k}>{l}<select value={value[k] ?? ''} onChange={e => set(k, e.target.value)}><option value="">All</option>
        {(lists[k] ?? []).map(r => <option key={r.id} value={r.id}>{r.name}</option>)}</select></label>)}
  </div>
}

function Dashboard() {
  const [filters, setFilters] = useState<Filters>({ from: day(-6), to: day(0) })
  const [data, setData] = useState<Row>()
  const [machines, setMachines] = useState<Row[]>([])
  const [error, setError] = useState('')
  const load = useCallback(() => {
    if (!filters.from || !filters.to) return
    Promise.all([api(`/dashboard/overview?${query(filters)}`), api(`/analytics/machines?${query(filters)}`)])
      .then(([d, m]) => { setData(d); setMachines(m); setError('') }).catch(e => setError(e.message))
  }, [filters])
  useEffect(load, [load])
  useLive(['machine', 'line'], load)

  const card = (label: string, key: string, unit = '', lowerIsBetter = false) => {
    const now = data!.current[key], before = data!.previous[key], diff = Math.round((now - before) * 100) / 100
    return <div className="card" key={key}><small>{label}</small><b>{now.toLocaleString()}{unit}</b>
      {data!.previous.totalProduction === 0 ? <small>No output in previous period</small> :
      <small style={{ color: diff === 0 ? undefined : (diff > 0) !== lowerIsBetter ? '#1b6e33' : '#a1261b' }}>
        {diff > 0 ? '▲' : diff < 0 ? '▼' : '='} {Math.abs(diff).toLocaleString()}{unit} vs previous period</small>}</div>
  }
  const max = Math.max(1, ...(data?.trend.map((t: Row) => t.total) ?? []))
  return <section>
    <div className="toolbar"><h1>Dashboard</h1></div>
    <FilterBar value={filters} onChange={setFilters} />
    {error && <p className="error">{error}</p>}
    {data && <>
      <div className="cards">
        {card('Total production', 'totalProduction')}{card('Planned target', 'target')}{card('Achievement', 'achievement', '%')}{card('OEE', 'oee', '%')}
        {card('Availability', 'availability', '%')}{card('Performance', 'performance', '%')}{card('Quality rate', 'quality', '%')}{card('Rejection rate', 'rejectionRate', '%', true)}{card('Downtime', 'downtimeHours', ' h', true)}
      </div>
      <h2>Daily output (units) and OEE</h2>
      <div className="card" style={{ marginBottom: 16 }}>{data.trend.map((t: Row) =>
        <div key={t.date} style={{ display: 'grid', gridTemplateColumns: '90px 1fr 180px', gap: 10, alignItems: 'center' }}>
          <span>{t.date}</span><div className="bar"><i style={{ width: `${t.total / max * 100}%` }} /></div><small>{t.total} units · OEE {t.oee}%</small></div>)}
        {!data.trend.length && <p>No working shifts or production in this period.</p>}</div>
      <h2>Lines</h2>
      <div className="table"><table><thead><tr>{['Line', 'Good', 'Target', 'Achieved %', 'Availability %', 'Performance %', 'Quality %', 'OEE %', 'Downtime h'].map(h => <th key={h}>{h}</th>)}</tr></thead>
        <tbody>{data.lines.map((l: Row) => <tr key={l.id}><td>{l.code} – {l.name}</td><td>{l.good}</td><td>{l.target}</td><td>{l.achievement}</td><td>{l.availability}</td>
          <td>{l.performance}{l.performance > 100 && <span title="Check the product's ideal cycle time"> ⚠</span>}</td><td>{l.quality}</td><td>{l.oee}</td><td>{l.downtimeHours}</td></tr>)}</tbody></table></div>
      <h2>Machines</h2>
      <div className="table"><table><thead><tr>{['Machine', 'Utilization %', 'Availability %', 'Downtime h'].map(h => <th key={h}>{h}</th>)}</tr></thead>
        <tbody>{machines.map(m => <tr key={m.id}><td>{m.code} – {m.name}</td><td>{m.utilization}</td><td>{m.availability}</td><td>{m.downtimeHours}</td></tr>)}</tbody></table></div>
    </>}
  </section>
}

const reportNames: [string, string][] = [['production', 'Production summary'], ['shift', 'Shift-wise production'], ['operator', 'Operator performance'], ['machine', 'Machine performance'], ['downtime', 'Downtime'],
  ['downtime-reasons', 'Frequent downtime reasons'], ['quality', 'Quality inspections'], ['rejection', 'Rejection and scrap'], ['oee', 'OEE'], ['material', 'Material consumption'], ['maintenance', 'Maintenance history'], ['audit', 'User activity and audit']]

function Reports() {
  const [filters, setFilters] = useState<Filters>({ from: day(-6), to: day(0) })
  const [name, setName] = useState('production')
  const [report, setReport] = useState<Row>()
  const [error, setError] = useState('')
  const run = async (format?: string) => {
    setError('')
    try {
      const path = `/reports/${name}?${query(filters)}`
      if (format) await download(`${path}&format=${format}`, `${name}.${format}`)
      else setReport(await api(path))
    } catch (e) { setError((e as Error).message) }
  }
  return <section>
    <div className="toolbar"><h1>Reports</h1></div>
    <FilterBar value={filters} onChange={setFilters} />
    <div className="filters"><label>Report<select value={name} onChange={e => { setName(e.target.value); setReport(undefined) }}>{reportNames.map(([v, l]) => <option key={v} value={v}>{l}</option>)}</select></label>
      <button onClick={() => run()}>Show</button><button className="secondary" onClick={() => run('xlsx')}>Export Excel</button><button className="secondary" onClick={() => run('pdf')}>Export PDF</button></div>
    {error && <p className="error">{error}</p>}
    {report && <><h2>{report.title}</h2><div className="table"><table><thead><tr>{report.columns.map((c: string) => <th key={c}>{c}</th>)}</tr></thead>
      <tbody>{report.rows.map((r: any[], i: number) => <tr key={i}>{r.map((v, n) => <td key={n}>{v ?? '—'}</td>)}</tr>)}
        {!report.rows.length && <tr><td className="empty" colSpan={report.columns.length}>No data for this period</td></tr>}</tbody></table></div></>}
  </section>
}

const settings: Resource = {
  endpoint: '/oee-settings', createPermission: 'masterdata.manage', editable: true, deletable: true,
  fields: [{ key: 'plantId', label: 'Plant', type: 'ref', ref: '/plants', required: true }, { key: 'excludePlannedDowntime', label: 'Remove planned stops from planned time', type: 'bool', default: true }, { key: 'excludeBreaks', label: 'Remove breaks from planned time', type: 'bool', default: true }],
  columns: [{ key: 'plantId', label: 'Plant', ref: '/plants' }, { key: 'excludePlannedDowntime', label: 'Exclude planned stops', type: 'bool' }, { key: 'excludeBreaks', label: 'Exclude breaks', type: 'bool' }]
}

export const pages: PageDef[] = [
  { path: '/', title: 'Dashboard', permission: 'production.view', order: 1, element: <Tabs tabs={[{ title: 'Overview', node: <Dashboard /> }, { title: 'OEE settings', node: <DataPage title="OEE settings" resource={settings} /> }]} /> },
  { path: '/reports', title: 'Reports', permission: 'reports.view', order: 75, element: <Reports /> }
]
