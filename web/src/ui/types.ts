import type { ReactNode } from 'react'
import type { Row } from '../api'

export type Field = {
  key: string; label: string
  type?: 'text' | 'number' | 'date' | 'time' | 'datetime' | 'bool' | 'password' | 'select' | 'ref' | 'textarea'
  options?: string[]; ref?: string; required?: boolean; default?: any
}
export type Column = { key: string; label: string; ref?: string; type?: 'status' | 'datetime' | 'bool' | 'percent'; render?: (r: Row) => ReactNode }
export type Action = { label: string; path: (r: Row) => string; method?: 'POST' | 'PUT' | 'DELETE'; fields?: Field[]; permission: string; show?: (r: Row) => boolean; confirm?: string }
export type Resource = {
  endpoint: string; columns: Column[]; fields?: Field[]; createPermission?: string
  editable?: boolean; deletable?: boolean; actions?: Action[]; createLabel?: string
}
export type PageDef = { path: string; title: string; permission?: string; order: number; element: ReactNode }
