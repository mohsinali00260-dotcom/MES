import { HubConnectionBuilder, LogLevel, type HubConnection } from '@microsoft/signalr'
import { useEffect, useRef, useState } from 'react'
import { token } from './api'

/** Calls onChange (at most once per second) when the server pushes any of the given events. */
export function useLive(events: string[], onChange: () => void) {
  const callback = useRef(onChange)
  callback.current = onChange
  const [connected, setConnected] = useState(false)
  useEffect(() => {
    const hub: HubConnection = new HubConnectionBuilder().withUrl('/hubs/mes', { accessTokenFactory: token })
      .withAutomaticReconnect().configureLogging(LogLevel.Warning).build()
    let timer: number | undefined, stopped = false
    events.forEach(e => hub.on(e, () => { timer ??= window.setTimeout(() => { timer = undefined; callback.current() }, 1000) }))
    hub.onreconnecting(() => setConnected(false))
    hub.onreconnected(() => { setConnected(true); callback.current() })
    const started = hub.start().then(() => { if (!stopped) setConnected(true) }).catch(() => {})
    // Polling keeps screens current if the live connection is blocked.
    const poll = window.setInterval(() => callback.current(), 30000)
    return () => { stopped = true; clearInterval(poll); clearTimeout(timer); started.then(() => hub.stop()) }
  }, [])
  return connected
}
