import { useState } from 'react'
import { api } from './api'
import { useAuth } from './auth'
import { Form } from './ui/Form'

export default function Login() {
  const { signIn } = useAuth()
  const [mode, setMode] = useState<'in' | 'forgot' | 'reset'>('in')
  const email = { key: 'email', label: 'Email', required: true }
  return (
    <div className="login">
      <h1>Manufacturing Execution System</h1>
      {mode === 'in' && <>
        <Form key="in" submitLabel="Sign in" fields={[email, { key: 'password', label: 'Password', type: 'password', required: true }]}
          onSubmit={b => signIn(b.email, b.password)} />
        <button className="link" onClick={() => setMode('forgot')}>Forgot password?</button>
      </>}
      {mode === 'forgot' && <>
        <Form key="forgot" submitLabel="Email me a reset code" fields={[email]} onCancel={() => setMode('in')}
          onSubmit={async b => { await api('/auth/forgot-password', 'POST', b); setMode('reset') }} />
      </>}
      {mode === 'reset' && <>
        <p>If the account exists, a code has been sent.</p>
        <Form key="reset" submitLabel="Set new password" onCancel={() => setMode('in')}
          fields={[email, { key: 'token', label: 'Reset code', required: true }, { key: 'newPassword', label: 'New password', type: 'password', required: true }]}
          onSubmit={async b => { await api('/auth/reset-password', 'POST', b); setMode('in') }} />
      </>}
    </div>
  )
}
