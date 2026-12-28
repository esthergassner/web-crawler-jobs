import { useState, type FormEvent } from 'react'
import { useNavigate } from 'react-router-dom'
import { createJob } from '../api'

const DEFAULT_DEPTH = 2
const DEPTHS = [0, 1, 2, 3, 4, 5]

export function StartCrawlPage() {
  const navigate = useNavigate()
  const [url, setUrl] = useState('')
  const [maxDepth, setMaxDepth] = useState(DEFAULT_DEPTH)
  const [isSubmitting, setIsSubmitting] = useState(false)
  const [error, setError] = useState<string>()

  async function handleSubmit(event: FormEvent) {
    event.preventDefault()
    setIsSubmitting(true)
    setError(undefined)
    try {
      const { jobId } = await createJob(url, maxDepth)
      navigate(`/jobs/${jobId}`)
    } catch (error) {
      setError((error as Error).message)
      setIsSubmitting(false)
    }
  }

  return (
    <>
      <h1>Start a crawl</h1>
      <form onSubmit={handleSubmit}>
        <label>
          Website address
          <input
            value={url}
            onChange={(event) => {
              setUrl(event.target.value)
              setError(undefined)
            }}
            placeholder="https://example.com"
            autoFocus
          />
        </label>
        <label>
          Depth
          <select value={maxDepth} onChange={(event) => setMaxDepth(Number(event.target.value))}>
            {DEPTHS.map((depth) => (
              <option key={depth} value={depth}>
                {depth}
              </option>
            ))}
          </select>
          <small>How many clicks from the starting page to go. 0 crawls only that page.</small>
        </label>
        {error && (
          <p className="error" role="alert">
            {error}
          </p>
        )}
        <button disabled={isSubmitting}>{isSubmitting ? 'Starting…' : 'Start Crawl'}</button>
      </form>
    </>
  )
}
