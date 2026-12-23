import { useEffect, useState } from 'react'
import { api, type Row } from '../api'
import { DataPage, Modal, Tabs } from '../ui/DataPage'
import { refRows } from '../ui/Form'
import { useAuth } from '../auth'
import type { Field, PageDef, Resource } from '../ui/types'

const types = ['Incoming', 'InProcess', 'Final']
const code: Field[] = [{ key: 'code', label: 'Code', required: true }, { key: 'name', label: 'Name', required: true }, { key: 'isActive', label: 'Active', type: 'bool', default: true }]

/** Entry form built from the chosen template's parameters. */
function NewInspection({ done, close }: { done: () => void; close: () => void }) {
  const [templates, setTemplates] = useState<Row[]>([])
  const [orders, setOrders] = useState<Row[]>([])
  const [template, setTemplate] = useState<Row>()
  const [params, setParams] = useState<Row[]>([])
  const [values, setValues] = useState<Record<string, string>>({})
  const [head, setHead] = useState({ orderId: '', lotNumber: '', remarks: '' })
  const [defect, setDefect] = useState({ code: '', description: '', quantity: '1' })
  const [error, setError] = useState('')
  useEffect(() => { refRows('/inspection-templates').then(setTemplates); refRows('/production-orders').then(setOrders) }, [])
  useEffect(() => { setValues({}); if (template) api(`/quality/templates/${template.id}/parameters`).then(setParams); else setParams([]) }, [template])
  const samples = Array.from({ length: template?.sampleSize ?? 0 }, (_, i) => i + 1)
  const out = (p: Row, v: string) => v !== '' && ((p.minimum != null && +v < p.minimum) || (p.maximum != null && +v > p.maximum))
  const failed = params.some(p => samples.some(s => out(p, values[`${p.id}:${s}`] ?? '')))

  async function submit(e: React.FormEvent) {
    e.preventDefault(); setError('')
    try {
      await api('/quality/inspections', 'POST', {
        templateId: template!.id, orderId: head.orderId || null, lotNumber: head.lotNumber || null, remarks: head.remarks || null,
        results: params.flatMap(p => samples.map(s => ({ parameterId: p.id, sample: s, value: Number(values[`${p.id}:${s}`]) }))),
        defects: failed ? [{ ...defect, quantity: Number(defect.quantity), orderId: head.orderId || null }] : []
      })
      done()
    } catch (ex) { setError((ex as Error).message) }
  }
  return <Modal title="New inspection"><form className="form" onSubmit={submit}>
    <label><span>Template *</span><select required value={template?.id ?? ''} onChange={e => setTemplate(templates.find(t => t.id === e.target.value))}>
      <option value="">—</option>{templates.map(t => <option key={t.id} value={t.id}>{t.name} ({t.type})</option>)}</select></label>
    {template?.type === 'Incoming'
      ? <label><span>Lot number *</span><input required value={head.lotNumber} onChange={e => setHead({ ...head, lotNumber: e.target.value })} /></label>
      : <label><span>Order *</span><select required value={head.orderId} onChange={e => setHead({ ...head, orderId: e.target.value })}>
        <option value="">—</option>{orders.map(o => <option key={o.id} value={o.id}>{o.orderNumber}</option>)}</select></label>}
    {params.flatMap(p => samples.map(s => { const k = `${p.id}:${s}`; return <label key={k}>
      <span>{p.name}{samples.length > 1 && ` #${s}`} ({p.minimum ?? '−∞'} to {p.maximum ?? '∞'} {p.unit})</span>
      <input required type="number" step="any" value={values[k] ?? ''} onChange={e => setValues({ ...values, [k]: e.target.value })} />
      {out(p, values[k] ?? '') && <small className="error">Out of specification</small>}</label> }))}
    {failed && <>
      <label><span>Defect code *</span><input required value={defect.code} onChange={e => setDefect({ ...defect, code: e.target.value })} /></label>
      <label><span>Defect description *</span><input required value={defect.description} onChange={e => setDefect({ ...defect, description: e.target.value })} /></label>
      <label><span>Defective quantity *</span><input required type="number" min="0.0001" step="any" value={defect.quantity} onChange={e => setDefect({ ...defect, quantity: e.target.value })} /></label>
    </>}
    <label><span>Remarks</span><textarea value={head.remarks} onChange={e => setHead({ ...head, remarks: e.target.value })} /></label>
    {error && <p className="error">{error}</p>}
    <div className="buttons"><button>Save</button><button type="button" className="secondary" onClick={close}>Cancel</button></div>
  </form></Modal>
}

const inspections: Resource = {
  endpoint: '/quality/inspections',
  columns: [{ key: 'number', label: 'Number' }, { key: 'type', label: 'Type' }, { key: 'templateId', label: 'Template', ref: '/inspection-templates' }, { key: 'orderId', label: 'Order', ref: '/production-orders' },
    { key: 'lotNumber', label: 'Lot' }, { key: 'outcome', label: 'Result', type: 'status' }, { key: 'approval', label: 'Approval', type: 'status' }, { key: 'createdBy', label: 'Inspector' }],
  actions: [
    { label: 'Approve', path: r => `/quality/inspections/${r.id}/approve`, permission: 'quality.manage', show: r => r.approval === 'Pending' },
    { label: 'Reject', path: r => `/quality/inspections/${r.id}/reject`, permission: 'quality.manage', show: r => r.approval === 'Pending', confirm: 'Reject this inspection?' },
    { label: 'Raise NCR', path: r => `/quality/inspections/${r.id}/ncr`, permission: 'quality.manage', show: r => r.outcome === 'Fail' || r.approval === 'Rejected' }
  ]
}

function Inspections() {
  const { can } = useAuth()
  const [open, setOpen] = useState(false)
  const [version, setVersion] = useState(0)
  return <>
    <DataPage title="Inspections" resource={inspections} refresh={version}
      header={can('quality.record') && <p><button onClick={() => setOpen(true)}>New inspection</button></p>} />
    {open && <NewInspection close={() => setOpen(false)} done={() => { setOpen(false); setVersion(v => v + 1) }} />}
  </>
}

const ncrs: Resource = {
  endpoint: '/quality/non-conformances',
  columns: [{ key: 'number', label: 'Number' }, { key: 'title', label: 'Title' }, { key: 'description', label: 'Description' }, { key: 'status', label: 'Status', type: 'status' }],
  actions: [
    { label: 'Assign CAPA', path: r => `/quality/non-conformances/${r.id}/actions`, permission: 'quality.manage', show: r => r.status !== 'Closed',
      fields: [{ key: 'type', label: 'Type', type: 'select', options: ['Corrective', 'Preventive'], required: true }, { key: 'title', label: 'Action', required: true },
        { key: 'assigneeId', label: 'Assignee', type: 'ref', ref: '/staff', required: true }, { key: 'dueDate', label: 'Due', type: 'date', required: true }] },
    { label: 'Close', path: r => `/quality/non-conformances/${r.id}/close`, permission: 'quality.manage', show: r => r.status !== 'Closed' }
  ]
}
const actions: Resource = {
  endpoint: '/quality/actions',
  columns: [{ key: 'nonConformanceId', label: 'NCR', ref: '/quality/non-conformances' }, { key: 'type', label: 'Type' }, { key: 'title', label: 'Action' }, { key: 'assigneeId', label: 'Assignee', ref: '/staff' },
    { key: 'dueDate', label: 'Due' }, { key: 'completedAt', label: 'Completed', type: 'datetime' }],
  actions: [{ label: 'Complete', path: r => `/quality/actions/${r.id}/complete`, permission: 'quality.record', show: r => !r.completedAt, fields: [{ key: 'notes', label: 'Notes', type: 'textarea', required: true }] }]
}
const defects: Resource = {
  endpoint: '/quality/defects', createPermission: 'quality.record', createLabel: 'Record defect',
  fields: [{ key: 'orderId', label: 'Order', type: 'ref', ref: '/production-orders' }, { key: 'code', label: 'Code', required: true }, { key: 'description', label: 'Rejection reason', required: true }, { key: 'quantity', label: 'Quantity', type: 'number', required: true }],
  columns: [{ key: 'createdAt', label: 'When', type: 'datetime' }, { key: 'orderId', label: 'Order', ref: '/production-orders' }, { key: 'code', label: 'Code' }, { key: 'description', label: 'Description' }, { key: 'quantity', label: 'Qty' }]
}
const templates: Resource = {
  endpoint: '/inspection-templates', createPermission: 'quality.manage', editable: true, deletable: true,
  fields: [...code, { key: 'type', label: 'Type', type: 'select', options: types, required: true }, { key: 'productId', label: 'Product', type: 'ref', ref: '/products' },
    { key: 'sampleSize', label: 'Sample size', type: 'number', default: 1, required: true }, { key: 'frequencyMinutes', label: 'Frequency (minutes)', type: 'number' }],
  columns: [{ key: 'code', label: 'Code' }, { key: 'name', label: 'Name' }, { key: 'type', label: 'Type' }, { key: 'productId', label: 'Product', ref: '/products' }, { key: 'sampleSize', label: 'Samples' }, { key: 'frequencyMinutes', label: 'Every (min)' }]
}
const parameters: Resource = {
  endpoint: '/inspection-parameters', createPermission: 'quality.manage', editable: true, deletable: true,
  fields: [{ key: 'templateId', label: 'Template', type: 'ref', ref: '/inspection-templates', required: true }, { key: 'name', label: 'Parameter', required: true }, { key: 'unit', label: 'Unit' }, { key: 'minimum', label: 'Minimum', type: 'number' }, { key: 'maximum', label: 'Maximum', type: 'number' }],
  columns: [{ key: 'templateId', label: 'Template', ref: '/inspection-templates' }, { key: 'name', label: 'Parameter' }, { key: 'unit', label: 'Unit' }, { key: 'minimum', label: 'Min' }, { key: 'maximum', label: 'Max' }]
}

const categories = ['MachineBreakdown', 'MaterialShortage', 'PowerFailure', 'Changeover', 'Maintenance', 'OperatorShortage', 'QualityIssue', 'ProductionPlanning', 'Other']
const downtime: Resource = {
  endpoint: '/downtime', createPermission: 'downtime.record', createLabel: 'Record downtime', editable: true,
  fields: [{ key: 'productionLineId', label: 'Line', type: 'ref', ref: '/production-lines', required: true }, { key: 'machineId', label: 'Machine', type: 'ref', ref: '/machines' },
    { key: 'reasonId', label: 'Reason', type: 'ref', ref: '/downtime-reasons' }, { key: 'startedAt', label: 'Started', type: 'datetime', required: true }, { key: 'endedAt', label: 'Ended (blank if ongoing)', type: 'datetime' },
    { key: 'description', label: 'Description', type: 'textarea' }, { key: 'responsibility', label: 'Responsibility' }],
  columns: [{ key: 'productionLineId', label: 'Line', ref: '/production-lines' }, { key: 'machineId', label: 'Machine', ref: '/machines' }, { key: 'reasonId', label: 'Reason', ref: '/downtime-reasons' },
    { key: 'startedAt', label: 'Started', type: 'datetime' }, { key: 'endedAt', label: 'Ended', type: 'datetime' },
    { key: 'min', label: 'Minutes', render: r => Math.round(((r.endedAt ? new Date(r.endedAt).getTime() : Date.now()) - new Date(r.startedAt).getTime()) / 60000) },
    { key: 'description', label: 'Description' }, { key: 'responsibility', label: 'Responsibility' }, { key: 'isAutomatic', label: 'Auto', type: 'bool' }],
  actions: [{ label: 'End now', path: r => `/downtime/${r.id}/close`, permission: 'downtime.record', show: r => !r.endedAt }]
}
const reasons: Resource = {
  endpoint: '/downtime-reasons', createPermission: 'production.manage', editable: true, deletable: true,
  fields: [...code, { key: 'category', label: 'Category', type: 'select', options: categories, required: true }, { key: 'isPlanned', label: 'Planned stop', type: 'bool' }],
  columns: [{ key: 'code', label: 'Code' }, { key: 'name', label: 'Name' }, { key: 'category', label: 'Category' }, { key: 'isPlanned', label: 'Planned', type: 'bool' }]
}

export const pages: PageDef[] = [
  { path: '/quality', title: 'Quality', permission: 'quality.view', order: 40, element: <Tabs tabs={[
    { title: 'Inspections', node: <Inspections /> }, { title: 'Defects', node: <DataPage title="Defects" resource={defects} /> },
    { title: 'Non-conformance', node: <DataPage title="Non-conformance reports" resource={ncrs} /> }, { title: 'CAPA', node: <DataPage title="CAPA actions" resource={actions} /> },
    { title: 'Templates', node: <DataPage title="Templates" resource={templates} /> }, { title: 'Parameters', node: <DataPage title="Parameters" resource={parameters} /> }]} /> },
  { path: '/downtime', title: 'Downtime', permission: 'production.view', order: 50, element: <Tabs tabs={[
    { title: 'Records', node: <DataPage title="Downtime" resource={downtime} /> }, { title: 'Reasons', node: <DataPage title="Downtime reasons" resource={reasons} /> }]} /> }
]
