import { useParams } from 'react-router-dom'

export function JobDetailsPage() {
  const { jobId } = useParams()

  return (
    <>
      <h1>Crawl job</h1>
      <p>{jobId}</p>
    </>
  )
}
