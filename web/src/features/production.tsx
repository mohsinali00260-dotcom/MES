import type { Row } from '../api'
import { DataPage, Tabs } from '../ui/DataPage'
import type { Action, Field, PageDef, Resource } from '../ui/types'

const is = (...s: string[]) => (r: Row) => s.includes(r.status)
const move = (label: string, action: string, from: string[], confirm?: string): Action =>
  ({ label, path: r => `/production-orders/${r.id}/${action}`, permission: 'production.manage', show: is(...from), confirm })

const qty: Field[] = [
  { key: 'goodQuantity', label: 'Good', type: 'number', required: true },
  { key: 'rejectedQuantity', label: 'Rejected', type: 'number', default: 0, required: true },
  { key: 'scrapQuantity', label: 'Scrap', type: 'number', default: 0, required: true }
]

const orders: Resource = {
  endpoint: '/production-orders', createPermission: 'production.manage', createLabel: 'New order',
  fields: [
    { key: 'orderNumber', label: 'Order number', required: true },
    { key: 'productId', label: 'Product', type: 'ref', ref: '/products', required: true },
    { key: 'productionLineId', label: 'Line', type: 'ref', ref: '/production-lines', required: true },
    { key: 'plannedQuantity', label: 'Planned quantity', type: 'number', required: true },
    { key: 'plannedStart', label: 'Planned start', type: 'datetime', required: true },
    { key: 'plannedEnd', label: 'Planned end', type: 'datetime', required: true },
    { key: 'shiftId', label: 'Shift', type: 'ref', ref: '/shifts' },
    { key: 'supervisorId', label: 'Supervisor', type: 'ref', ref: '/staff' }
  ],
  columns: [
    { key: 'orderNumber', label: 'Order' }, { key: 'productId', label: 'Product', ref: '/products' }, { key: 'productionLineId', label: 'Line', ref: '/production-lines' },
    { key: 'status', label: 'Status', type: 'status' }, { key: 'plannedQuantity', label: 'Planned' }, { key: 'actualQuantity', label: 'Actual' },
    { key: 'rejectedQuantity', label: 'Rejected' }, { key: 'achievementPercent', label: 'Achieved', type: 'percent' }, { key: 'supervisorId', label: 'Supervisor', ref: '/staff' }
  ],
  actions: [
    move('Plan', 'plan', ['Draft']), move('Release', 'release', ['Planned']), move('Start', 'start', ['Released']),
    move('Pause', 'pause', ['InProgress']), move('Resume', 'resume', ['Paused']),
    move('Complete', 'complete', ['InProgress', 'Paused'], 'Complete this order? Its records become final.'),
    move('Cancel', 'cancel', ['Draft', 'Planned', 'Released', 'Paused'], 'Cancel this order?'),
    { label: 'Add operation', path: r => `/production-orders/${r.id}/routing`, permission: 'production.manage', show: r => !['Completed', 'Cancelled'].includes(r.status),
      fields: [{ key: 'sequence', label: 'Sequence', type: 'number', required: true }, { key: 'name', label: 'Operation', required: true }, { key: 'machineId', label: 'Machine', type: 'ref', ref: '/machines' }] },
    { label: 'Record output', path: () => '/production-records', permission: 'production.record', show: is('Released', 'InProgress'),
      fields: [{ key: 'orderId', label: 'Order', type: 'ref', ref: '/production-orders', required: true }, { key: 'shiftId', label: 'Shift', type: 'ref', ref: '/shifts', required: true }, ...qty] }
  ]
}

const records: Resource = {
  endpoint: '/production-records', createPermission: 'production.record', createLabel: 'Record output',
  fields: [
    { key: 'orderId', label: 'Order', type: 'ref', ref: '/production-orders', required: true },
    { key: 'shiftId', label: 'Shift', type: 'ref', ref: '/shifts', required: true },
    { key: 'machineId', label: 'Machine', type: 'ref', ref: '/machines' }, ...qty,
    { key: 'startedAt', label: 'Started', type: 'datetime' }, { key: 'endedAt', label: 'Ended', type: 'datetime' }
  ],
  columns: [
    { key: 'shiftDate', label: 'Shift date' }, { key: 'orderId', label: 'Order', ref: '/production-orders' }, { key: 'shiftId', label: 'Shift', ref: '/shifts' },
    { key: 'goodQuantity', label: 'Good' }, { key: 'rejectedQuantity', label: 'Rejected' }, { key: 'scrapQuantity', label: 'Scrap' },
    { key: 'isFinal', label: 'Final', type: 'bool' }, { key: 'createdBy', label: 'By' }
  ],
  actions: [{ label: 'Correct', path: r => `/production-records/${r.id}/correct`, permission: 'production.record',
    fields: [...qty, { key: 'reason', label: 'Reason', required: true }] }]
}

const lineShift: Field[] = [
  { key: 'productionLineId', label: 'Line', type: 'ref', ref: '/production-lines', required: true },
  { key: 'shiftId', label: 'Shift', type: 'ref', ref: '/shifts', required: true },
  { key: 'date', label: 'Date', type: 'date', required: true }
]
const lineCols = [{ key: 'date', label: 'Date' }, { key: 'productionLineId', label: 'Line', ref: '/production-lines' }, { key: 'shiftId', label: 'Shift', ref: '/shifts' }]
const assignments: Resource = {
  endpoint: '/assignments', createPermission: 'workforce.manage', editable: true, deletable: true,
  fields: [{ key: 'userId', label: 'Person', type: 'ref', ref: '/staff', required: true }, ...lineShift],
  columns: [{ key: 'userId', label: 'Person', ref: '/staff' }, ...lineCols]
}
const handovers: Resource = {
  endpoint: '/handovers', createPermission: 'production.record', editable: true,
  fields: [...lineShift, { key: 'notes', label: 'Notes', type: 'textarea', required: true }],
  columns: [...lineCols, { key: 'notes', label: 'Notes' }, { key: 'createdBy', label: 'From' }, { key: 'acknowledgedBy', label: 'Acknowledged by' }],
  actions: [{ label: 'Acknowledge', path: r => `/handovers/${r.id}/acknowledge`, permission: 'production.record', show: r => !r.acknowledgedBy }]
}

export const pages: PageDef[] = [
  { path: '/orders', title: 'Production', permission: 'production.view', order: 20, element: <Tabs tabs={[
    { title: 'Orders', node: <DataPage title="Production orders" resource={orders} /> },
    { title: 'Output records', node: <DataPage title="Output records" resource={records} /> }]} /> },
  { path: '/workforce', title: 'Workforce', permission: 'production.view', order: 70, element: <Tabs tabs={[
    { title: 'Assignments', node: <DataPage title="Assignments" resource={assignments} /> },
    { title: 'Shift handover', node: <DataPage title="Shift handover" resource={handovers} /> }]} /> }
]
