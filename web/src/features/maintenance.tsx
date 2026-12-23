import { DataPage, Tabs } from '../ui/DataPage'
import type { PageDef, Resource } from '../ui/types'
import type { Row } from '../api'

const notes = [{ key: 'notes', label: 'Work done', type: 'textarea' as const, required: true }]
const open = (r: Row) => r.status !== 'Completed' && r.status !== 'Cancelled'
const orders: Resource = {
  endpoint: '/maintenance/orders', createPermission: 'maintenance.request', createLabel: 'Report breakdown',
  fields: [{ key: 'machineId', label: 'Machine', type: 'ref', ref: '/machines', required: true }, { key: 'type', label: 'Type', type: 'select', options: ['Corrective', 'Preventive'], required: true }, { key: 'description', label: 'Description', type: 'textarea', required: true }],
  columns: [{ key: 'number', label: 'Number' }, { key: 'machineId', label: 'Machine', ref: '/machines' }, { key: 'type', label: 'Type' }, { key: 'status', label: 'Status', type: 'status' }, { key: 'description', label: 'Description' },
    { key: 'assigneeId', label: 'Engineer', ref: '/staff' }, { key: 'reportedAt', label: 'Reported', type: 'datetime' }, { key: 'startedAt', label: 'Started', type: 'datetime' }, { key: 'completedAt', label: 'Completed', type: 'datetime' },
    { key: 'activityLog', label: 'Activity', render: r => r.activityLog ? <details><summary>view</summary><pre>{r.activityLog}</pre></details> : '—' }],
  actions: [
    { label: 'Assign', path: r => `/maintenance/orders/${r.id}/assign`, permission: 'maintenance.manage', show: open, fields: [{ key: 'assigneeId', label: 'Engineer', type: 'ref', ref: '/staff', required: true }] },
    { label: 'Start', path: r => `/maintenance/orders/${r.id}/start`, permission: 'maintenance.manage', show: r => ['Open', 'Assigned'].includes(r.status) },
    { label: 'Log activity', path: r => `/maintenance/orders/${r.id}/log`, permission: 'maintenance.manage', show: open, fields: notes },
    { label: 'Use part', path: r => `/maintenance/orders/${r.id}/spare-parts`, permission: 'maintenance.manage', show: r => r.status === 'InProgress',
      fields: [{ key: 'materialId', label: 'Spare part', type: 'ref', ref: '/materials', required: true }, { key: 'lotNumber', label: 'Lot', required: true }, { key: 'quantity', label: 'Quantity', type: 'number', required: true }] },
    { label: 'Complete', path: r => `/maintenance/orders/${r.id}/complete`, permission: 'maintenance.manage', show: r => r.status === 'InProgress', fields: notes }
  ]
}
const schedules: Resource = {
  endpoint: '/maintenance-schedules', createPermission: 'maintenance.manage', editable: true, deletable: true,
  fields: [{ key: 'machineId', label: 'Machine', type: 'ref', ref: '/machines', required: true }, { key: 'title', label: 'Task', required: true }, { key: 'intervalDays', label: 'Every (days)', type: 'number', required: true }, { key: 'nextDue', label: 'Next due', type: 'date', required: true }, { key: 'isActive', label: 'Active', type: 'bool', default: true }],
  columns: [{ key: 'machineId', label: 'Machine', ref: '/machines' }, { key: 'title', label: 'Task' }, { key: 'intervalDays', label: 'Days' }, { key: 'nextDue', label: 'Next due' }, { key: 'isActive', label: 'Active', type: 'bool' }]
}

export const pages: PageDef[] = [{ path: '/maintenance', title: 'Maintenance', permission: 'maintenance.view', order: 61, element: <Tabs tabs={[
  { title: 'Work orders', node: <DataPage title="Work orders" resource={orders} /> },
  { title: 'Preventive schedule', node: <DataPage title="Preventive schedule" resource={schedules} /> },
  { title: 'MTBF / MTTR (30 days)', node: <DataPage title="Reliability" resource={{ endpoint: '/maintenance/reliability', columns: [{ key: 'code', label: 'Machine' }, { key: 'name', label: 'Name' }, { key: 'failures', label: 'Failures' }, { key: 'mtbfHours', label: 'MTBF (h)' }, { key: 'mttrHours', label: 'MTTR (h)' }] }} /> }
]} /> }]
