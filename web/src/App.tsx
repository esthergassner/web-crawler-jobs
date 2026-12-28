import { BrowserRouter, Link, NavLink, Route, Routes } from 'react-router-dom'
import { HistoryPage } from './pages/HistoryPage'
import { JobDetailsPage } from './pages/JobDetailsPage'
import { StartCrawlPage } from './pages/StartCrawlPage'

export function App() {
  return (
    <BrowserRouter>
      <header>
        <nav>
          <strong>Web crawler</strong>
          <NavLink to="/">Start crawl</NavLink>
          <NavLink to="/history">History</NavLink>
        </nav>
      </header>
      <main>
        <Routes>
          <Route path="/" element={<StartCrawlPage />} />
          <Route path="/history" element={<HistoryPage />} />
          <Route path="/jobs/:jobId" element={<JobDetailsPage />} />
          <Route path="*" element={<NotFound />} />
        </Routes>
      </main>
    </BrowserRouter>
  )
}

function NotFound() {
  return (
    <p>
      This page doesn't exist. <Link to="/">Start a crawl</Link>
    </p>
  )
}
