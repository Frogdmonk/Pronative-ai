import { useEffect, useRef, useState } from 'react'
import './App.css'
import './UploadPage.css'

// The API refuses uploads without this header. A form on another website cannot add it,
// so only this page can upload (see DocumentEndpoints.cs).
const UPLOAD_HEADERS = { 'X-Upload-Client': 'web' }

// Our API answers errors either as { error } (bad input) or as ProblemDetails { detail }.
async function readError(response) {
  try {
    const body = await response.json()
    return body.error ?? body.detail ?? `Request failed (${response.status})`
  } catch {
    return `Request failed (${response.status})`
  }
}

function byTitle(a, b) {
  return a.title.localeCompare(b.title, undefined, { sensitivity: 'base' })
}

function UploadPage() {
  const [documents, setDocuments] = useState([])
  const [file, setFile] = useState(null)
  const [title, setTitle] = useState('')
  const [status, setStatus] = useState(null) // { kind: 'ok' | 'error', text }
  const [isBusy, setIsBusy] = useState(false)
  const fileInputRef = useRef(null)

  // Load the uploaded documents once, when the page opens.
  useEffect(() => {
    const controller = new AbortController()

    async function load() {
      try {
        const response = await fetch('/documents', { signal: controller.signal })
        if (response.ok) {
          setDocuments((await response.json()).toSorted(byTitle))
        } else {
          setStatus({ kind: 'error', text: await readError(response) })
        }
      } catch (error) {
        if (error.name !== 'AbortError') {
          setStatus({ kind: 'error', text: 'Could not reach the API. Is it running?' })
        }
      }
    }

    load()
    return () => controller.abort()
  }, [])

  async function handleUpload(event) {
    event.preventDefault()
    if (!file || isBusy) return

    const form = new FormData()
    form.append('file', file)
    form.append('title', title)

    setIsBusy(true)
    setStatus(null)
    try {
      const response = await fetch('/documents', { method: 'POST', headers: UPLOAD_HEADERS, body: form })
      if (!response.ok) {
        setStatus({ kind: 'error', text: await readError(response) })
        return
      }

      const added = await response.json()
      // Uploading the same title again replaces the old copy, so replace it in the list too.
      setDocuments((current) => [...current.filter((d) => d.id !== added.id), added].toSorted(byTitle))
      setStatus({
        kind: 'ok',
        text: `Indexed "${added.title}" in ${added.chunks} chunk(s). Ask the agent about it in the chat.`,
      })
      setFile(null)
      setTitle('')
      fileInputRef.current.value = ''
    } catch {
      setStatus({ kind: 'error', text: 'Could not reach the API. Is it running?' })
    } finally {
      setIsBusy(false)
    }
  }

  async function handleRemove(document) {
    setIsBusy(true)
    setStatus(null)
    try {
      const response = await fetch(`/documents/${encodeURIComponent(document.id)}`, { method: 'DELETE' })
      if (!response.ok) {
        setStatus({ kind: 'error', text: await readError(response) })
        return
      }

      setDocuments((current) => current.filter((d) => d.id !== document.id))
      setStatus({ kind: 'ok', text: `Removed "${document.title}".` })
    } catch {
      setStatus({ kind: 'error', text: 'Could not reach the API. Is it running?' })
    } finally {
      setIsBusy(false)
    }
  }

  return (
    <main className="chat upload">
      <header className="chat-header">
        <div>
          <h1>Policy documents</h1>
          <p>Add policies the agent can search</p>
        </div>
        <a className="button-link" href="/">
          Back to chat
        </a>
      </header>

      <div className="upload-body">
        <form className="upload-form" onSubmit={handleUpload}>
          <label>
            <span>File (.txt or .md, up to 50 KB)</span>
            <input
              ref={fileInputRef}
              type="file"
              accept=".txt,.md"
              onChange={(event) => setFile(event.target.files[0] ?? null)}
              disabled={isBusy}
            />
          </label>
          <label>
            <span>Title (optional, uses the file name if empty)</span>
            <input
              type="text"
              value={title}
              maxLength={80}
              placeholder="Gift cards"
              onChange={(event) => setTitle(event.target.value)}
              disabled={isBusy}
            />
          </label>
          <button type="submit" disabled={!file || isBusy}>
            {isBusy ? 'Working…' : 'Upload and index'}
          </button>
        </form>

        {status && (
          <p role="status" className={`upload-status ${status.kind}`}>
            {status.text}
          </p>
        )}

        <h2>Uploaded documents</h2>
        {documents.length === 0 ? (
          <p className="upload-empty">None yet. The four built-in policies are always searched too.</p>
        ) : (
          <ul className="doc-list">
            {documents.map((document) => (
              <li key={document.id}>
                <span>
                  <strong>{document.title}</strong>
                  <small>{document.chunks} chunk(s)</small>
                </span>
                <button type="button" className="ghost" onClick={() => handleRemove(document)} disabled={isBusy}>
                  Remove
                </button>
              </li>
            ))}
          </ul>
        )}
      </div>
    </main>
  )
}

export default UploadPage
