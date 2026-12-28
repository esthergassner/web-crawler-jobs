import type { JobStatus } from '../api'

export function JobStatusLabel({ status }: { status: JobStatus }) {
  return <span className={`status status-${status.toLowerCase()}`}>{status}</span>
}
