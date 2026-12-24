import { useEffect, useRef, useState } from 'react'
import './App.css'

const GREETING = {
  id: 'greeting',
  role: 'agent',
  text: 'Hi! Ask me about an order (try ORD-1001) or about returns, cancellation and warranty.',
}

function newMessage(role, text) {
  return { id: crypto.randomUUID(), role, text }
}

function App() {
  // State = data that, when it changes, makes React redraw the screen.
  const [messages, setMessages] = useState([GREETING])
  const [draft, setDraft] = useState('')
  const [isSending, setIsSending] = useState(false)
  // One session ID per conversation; the API uses it to remember the last order.
  const [sessionId, setSessionId] = useState(() => crypto.randomUUID())

  const inputRef = useRef(null)
  const endRef = useRef(null)

  // Empty dependency list []: run ONCE, right after the first render (focus the box).
  useEffect(() => {
    inputRef.current?.focus()
  }, [])

  // Dependency [isSending]: when a send finishes, the input is enabled again, so we can
  // put the cursor back. (A disabled input cannot take focus, so we can't do it earlier.)
  useEffect(() => {
    if (!isSending) inputRef.current?.focus()
  }, [isSending])

  // Dependency [messages]: run again every time the messages change (scroll down).
  useEffect(() => {
    endRef.current?.scrollIntoView({ behavior: 'smooth' })
  }, [messages])

  async function handleSubmit(event) {
    event.preventDefault() // stop the browser's default full-page form submit
    const text = draft.trim()
    if (!text || isSending) return

    setMessages((current) => [...current, newMessage('user', text)])
    setDraft('')
    setIsSending(true)

    try {
      const response = await fetch('/chat', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ message: text, sessionId }),
      })
      if (!response.ok) throw new Error(`The server answered ${response.status}`)
      const data = await response.json()
      setMessages((current) => [...current, newMessage('agent', data.reply)])
    } catch (error) {
      setMessages((current) => [
        ...current,
        newMessage('error', `Sorry, something went wrong. ${error.message}`),
      ])
    } finally {
      setIsSending(false)
    }
  }

  function handleNewChat() {
    setMessages([GREETING])
    setSessionId(crypto.randomUUID()) // a new ID = the API forgets the old order
    setDraft('')
    inputRef.current?.focus()
  }

  return (
    <main className="chat">
      <header className="chat-header">
        <div>
          <h1>Support desk</h1>
          <p>Orders and policies</p>
        </div>
        <nav className="header-actions">
          <a className="button-link" href="/upload">
            Policy documents
          </a>
          <button type="button" className="ghost" onClick={handleNewChat}>
            New chat
          </button>
        </nav>
      </header>

      <ol className="messages" aria-live="polite">
        {messages.map((message) => (
          <li key={message.id} className={`bubble ${message.role}`}>
            {message.text}
          </li>
        ))}
        {isSending && <li className="bubble agent pending">Looking that up…</li>}
        <li ref={endRef} aria-hidden="true" />
      </ol>

      <form className="composer" onSubmit={handleSubmit}>
        <input
          ref={inputRef}
          value={draft}
          onChange={(event) => setDraft(event.target.value)}
          placeholder="Where is ORD-1001?"
          aria-label="Your message"
          disabled={isSending}
        />
        <button type="submit" disabled={isSending || !draft.trim()}>
          Send
        </button>
      </form>
    </main>
  )
}

export default App
