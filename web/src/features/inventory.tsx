import { DataPage, Tabs } from '../ui/DataPage'
import type { Field, PageDef, Resource } from '../ui/types'

const materials: Resource = {
  endpoint: '/materials', createPermission: 'inventory.manage', editable: true, deletable: true,
  fields: [{ key: 'code', label: 'Code', required: true }, { key: 'name', label: 'Name', required: true }, { key: 'unitId', label: 'Unit', type: 'ref', ref: '/units', required: true },
    { key: 'reorderLevel', label: 'Reorder level', type: 'number', default: 0, required: true }, { key: 'allowNegativeStock', label: 'Allow negative stock (authorized exception)', type: 'bool' }, { key: 'isActive', label: 'Active', type: 'bool', default: true }],
  columns: [{ key: 'code', label: 'Code' }, { key: 'name', label: 'Name' }, { key: 'unitId', label: 'Unit', ref: '/units' }, { key: 'reorderLevel', label: 'Reorder at' }]
}
const txFields: Field[] = [
  { key: 'type', label: 'Movement', type: 'select', options: ['Receipt', 'Issue', 'Consumption', 'Return', 'Waste', 'Adjustment'], required: true },
  { key: 'materialId', label: 'Material', type: 'ref', ref: '/materials', required: true }, { key: 'lotNumber', label: 'Lot / batch', required: true },
  { key: 'quantity', label: 'Quantity', type: 'number', required: true }, { key: 'orderId', label: 'Production order', type: 'ref', ref: '/production-orders' },
  { key: 'expiryDate', label: 'Expiry (new lot)', type: 'date' }, { key: 'note', label: 'Note / reason' }
]
const transactions: Resource = {
  endpoint: '/inventory/transactions', createPermission: 'inventory.manage', createLabel: 'New movement', fields: txFields,
  columns: [{ key: 'createdAt', label: 'When', type: 'datetime' }, { key: 'type', label: 'Type' }, { key: 'materialId', label: 'Material', ref: '/materials' }, { key: 'lotId', label: 'Lot', ref: '/inventory/lots?sort=lotNumber' },
    { key: 'quantity', label: 'Qty' }, { key: 'orderId', label: 'Order', ref: '/production-orders' }, { key: 'note', label: 'Note' }, { key: 'createdBy', label: 'By' }]
}
const view = (endpoint: string, columns: Resource['columns']): Resource => ({ endpoint, columns })

export const pages: PageDef[] = [{ path: '/inventory', title: 'Inventory', permission: 'inventory.view', order: 60, element: <Tabs tabs={[
  { title: 'Stock', node: <DataPage title="Stock" resource={view('/inventory/stock', [{ key: 'code', label: 'Code' }, { key: 'name', label: 'Material' }, { key: 'onHand', label: 'On hand' }, { key: 'reorderLevel', label: 'Reorder at' },
    { key: 'short', label: 'State', render: r => <span className={`badge ${r.short ? 'Fail' : 'Pass'}`}>{r.short ? 'Short' : 'OK'}</span> }])} /> },
  { title: 'Movements', node: <DataPage title="Movements" resource={transactions} /> },
  { title: 'Work in progress', node: <DataPage title="Work in progress" resource={view('/inventory/wip', [{ key: 'order', label: 'Order' }, { key: 'material', label: 'Material' }, { key: 'lot', label: 'Lot' }, { key: 'issued', label: 'Issued' }, { key: 'consumed', label: 'Consumed' }, { key: 'wasted', label: 'Wasted' }, { key: 'returned', label: 'Returned' }, { key: 'inProcess', label: 'In process' }])} /> },
  { title: 'Finished goods', node: <DataPage title="Finished goods produced" resource={view('/inventory/finished-goods', [{ key: 'code', label: 'Product' }, { key: 'name', label: 'Name' }, { key: 'produced', label: 'Good quantity' }])} /> },
  { title: 'Materials', node: <DataPage title="Materials" resource={materials} /> }
]} /> }]
