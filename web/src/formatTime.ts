/** Shows a time from the API in the user's own language and time zone. */
export function formatTime(time: string | null) {
  return time ? new Date(time).toLocaleString() : '–'
}
