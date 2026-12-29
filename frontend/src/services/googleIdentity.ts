interface GoogleId {
  initialize: (config: {
    client_id: string
    callback: (response: { credential?: string }) => void
  }) => void
  renderButton: (
    element: HTMLElement,
    options: { theme: string; size: string; text: string; shape: string; width: number; locale: string },
  ) => void
}

declare global {
  interface Window {
    google?: { accounts: { id: GoogleId } }
  }
}

type CredentialHandler = (credential: string) => void

let initialized = false
let activeHandler: CredentialHandler | undefined

export function activateGoogleIdentity(handler: CredentialHandler) {
  const clientId = import.meta.env.VITE_GOOGLE_CLIENT_ID
  const googleId = window.google?.accounts.id
  if (!clientId || !googleId) return

  if (!initialized) {
    googleId.initialize({
      client_id: clientId,
      callback: ({ credential }) => {
        if (credential) activeHandler?.(credential)
      },
    })
    initialized = true
  }

  activeHandler = handler
  return () => {
    if (activeHandler === handler) activeHandler = undefined
  }
}
