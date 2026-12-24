import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import './index.css'
import App from './App.jsx'
import UploadPage from './UploadPage.jsx'

// Two pages, so no router library: /upload shows the upload page, everything else the chat.
const isUploadPage = window.location.pathname.startsWith('/upload')

createRoot(document.getElementById('root')).render(
  <StrictMode>
    {isUploadPage ? <UploadPage /> : <App />}
  </StrictMode>,
)
