// Backend DateOnly fields serialize as a bare "yyyy-MM-dd" string. Parsing that directly
// with `new Date(string)` and formatting can shift the displayed day by one in
// negative-UTC-offset timezones, so parse the parts and build the Date from local components.
export function formatIncidentDate(isoDate) {
  const [year, month, day] = isoDate.split('-').map(Number)
  return new Date(year, month - 1, day).toLocaleDateString('en-US', {
    month: 'short',
    day: 'numeric',
    year: 'numeric',
  })
}

// Backend TimeOnly fields serialize as a bare "HH:mm:ss" string.
export function formatIncidentTime(isoTime) {
  const [hour, minute] = isoTime.split(':').map(Number)
  return new Date(2000, 0, 1, hour, minute).toLocaleTimeString('en-US', {
    hour: 'numeric',
    minute: '2-digit',
  })
}

// Backend DateTime fields serialize as a full ISO 8601 timestamp (with time + zone), so
// `new Date(...)` has no ambiguity here — unlike the bare DateOnly string above.
export function formatEventDate(isoDateTime) {
  return new Date(isoDateTime).toLocaleDateString('en-US', {
    month: 'short',
    day: 'numeric',
    year: 'numeric',
  })
}
