import { DataPage, Tabs } from '../ui/DataPage'
import type { Column, Field, PageDef, Resource } from '../ui/types'

const base: Field[] = [{ key: 'code', label: 'Code', required: true }, { key: 'name', label: 'Name', required: true }]
const active: Field = { key: 'isActive', label: 'Active', type: 'bool', default: true }
const cols: Column[] = [{ key: 'code', label: 'Code' }, { key: 'name', label: 'Name' }]
const tail: Column = { key: 'isActive', label: 'Active', type: 'bool' }
const master = (endpoint: string, extra: Field[] = [], extraCols: Column[] = [], permission = 'masterdata.manage'): Resource => ({
  endpoint, createPermission: permission, editable: true, deletable: true,
  fields: [...base, ...extra, active], columns: [...cols, ...extraCols, tail]
})

const tabs: [string, Resource][] = [
  ['Plants', master('/plants', [{ key: 'location', label: 'Location' }, { key: 'timeZoneId', label: 'Time zone (IANA)', default: 'UTC', required: true }], [{ key: 'location', label: 'Location' }])],
  ['Departments', master('/departments', [{ key: 'plantId', label: 'Plant', type: 'ref', ref: '/plants', required: true }], [{ key: 'plantId', label: 'Plant', ref: '/plants' }])],
  ['Lines', master('/production-lines', [{ key: 'departmentId', label: 'Department', type: 'ref', ref: '/departments', required: true }, { key: 'hourlyTarget', label: 'Target units per hour', type: 'number', required: true }],
    [{ key: 'departmentId', label: 'Department', ref: '/departments' }, { key: 'hourlyTarget', label: 'Target/h' }])],
  ['Machine types', master('/machine-types')],
  ['Units', master('/units')],
  ['Products', master('/products', [{ key: 'unitId', label: 'Unit', type: 'ref', ref: '/units', required: true }, { key: 'idealCycleSeconds', label: 'Ideal cycle time (s)', type: 'number', required: true }],
    [{ key: 'idealCycleSeconds', label: 'Cycle (s)' }])],
  ['Shifts', master('/shifts', [{ key: 'plantId', label: 'Plant', type: 'ref', ref: '/plants', required: true }, { key: 'startTime', label: 'Start', type: 'time', required: true },
    { key: 'endTime', label: 'End', type: 'time', required: true }, { key: 'breakMinutes', label: 'Break minutes', type: 'number', required: true }, { key: 'workingDays', label: 'Working days', default: 'Mon,Tue,Wed,Thu,Fri', required: true }],
    [{ key: 'startTime', label: 'Start' }, { key: 'endTime', label: 'End' }, { key: 'workingDays', label: 'Days' }])],
  ['Calendar', { endpoint: '/calendar-exceptions', createPermission: 'masterdata.manage', editable: true, deletable: true,
    fields: [{ key: 'plantId', label: 'Plant', type: 'ref', ref: '/plants', required: true }, { key: 'date', label: 'Date', type: 'date', required: true }, { key: 'isWorkingDay', label: 'Working day', type: 'bool' }, { key: 'description', label: 'Description' }],
    columns: [{ key: 'plantId', label: 'Plant', ref: '/plants' }, { key: 'date', label: 'Date' }, { key: 'isWorkingDay', label: 'Working', type: 'bool' }, { key: 'description', label: 'Description' }] }]
]

const machines = master('/machines', [
  { key: 'machineTypeId', label: 'Type', type: 'ref', ref: '/machine-types', required: true },
  { key: 'productionLineId', label: 'Production line', type: 'ref', ref: '/production-lines' },
  { key: 'manufacturer', label: 'Manufacturer' }, { key: 'serialNumber', label: 'Serial number' },
  { key: 'installationDate', label: 'Installed', type: 'date' }, { key: 'allowsConcurrentOperations', label: 'Allows concurrent operations', type: 'bool' }
], [{ key: 'productionLineId', label: 'Line', ref: '/production-lines' }, { key: 'status', label: 'Status', type: 'status' }, { key: 'nextMaintenanceDate', label: 'Next maintenance' }], 'machines.manage')

const roles = ['SuperAdmin', 'PlantManager', 'ProductionManager', 'ProductionSupervisor', 'MachineOperator', 'QualityInspector', 'MaintenanceEngineer', 'InventoryManager', 'Management']
const users: Resource = {
  endpoint: '/users', createPermission: 'users.manage', editable: true,
  fields: [{ key: 'fullName', label: 'Full name', required: true }, { key: 'email', label: 'Email', required: true },
    { key: 'role', label: 'Role', type: 'select', options: roles, required: true }, { key: 'password', label: 'Password (blank keeps current)', type: 'password' }, active],
  columns: [{ key: 'fullName', label: 'Name' }, { key: 'email', label: 'Email' }, { key: 'role', label: 'Role' }, tail]
}

export const pages: PageDef[] = [
  { path: '/machines', title: 'Machines', permission: 'masterdata.view', order: 30, element: <DataPage title="Machines" resource={machines} /> },
  { path: '/setup', title: 'Plant setup', permission: 'masterdata.manage', order: 90, element: <Tabs tabs={tabs.map(([title, r]) => ({ title, node: <DataPage title={title} resource={r} /> }))} /> },
  { path: '/users', title: 'Users', permission: 'users.manage', order: 91, element: <DataPage title="Users" resource={users} /> },
  { path: '/audit', title: 'Audit', permission: 'audit.view', order: 92, element: <Tabs tabs={[
    { title: 'Changes', node: <DataPage title="Audit trail" resource={{ endpoint: '/audit-logs', columns: [{ key: 'createdAt', label: 'When', type: 'datetime' }, { key: 'createdBy', label: 'User' }, { key: 'action', label: 'Action' }, { key: 'entityType', label: 'Record' },
      { key: 'oldValues', label: 'Old', render: r => <details><summary>view</summary><pre>{r.oldValues}</pre></details> }, { key: 'newValues', label: 'New', render: r => <details><summary>view</summary><pre>{r.newValues}</pre></details> }] }} /> },
    { title: 'Logins', node: <DataPage title="Login activity" resource={{ endpoint: '/login-activity', columns: [{ key: 'createdAt', label: 'When', type: 'datetime' }, { key: 'email', label: 'Email' }, { key: 'succeeded', label: 'Succeeded', type: 'bool' }, { key: 'ipAddress', label: 'IP' }] }} /> }]} /> }
]
