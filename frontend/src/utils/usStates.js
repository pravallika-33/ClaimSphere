// US state (and DC) names to their 2-letter codes. The address autocomplete returns full
// names ("Illinois"), while the claim form asks for the code ("IL").
const STATE_CODES = {
  alabama: 'AL', alaska: 'AK', arizona: 'AZ', arkansas: 'AR', california: 'CA', colorado: 'CO',
  connecticut: 'CT', delaware: 'DE', 'district of columbia': 'DC', florida: 'FL', georgia: 'GA',
  hawaii: 'HI', idaho: 'ID', illinois: 'IL', indiana: 'IN', iowa: 'IA', kansas: 'KS',
  kentucky: 'KY', louisiana: 'LA', maine: 'ME', maryland: 'MD', massachusetts: 'MA',
  michigan: 'MI', minnesota: 'MN', mississippi: 'MS', missouri: 'MO', montana: 'MT',
  nebraska: 'NE', nevada: 'NV', 'new hampshire': 'NH', 'new jersey': 'NJ', 'new mexico': 'NM',
  'new york': 'NY', 'north carolina': 'NC', 'north dakota': 'ND', ohio: 'OH', oklahoma: 'OK',
  oregon: 'OR', pennsylvania: 'PA', 'rhode island': 'RI', 'south carolina': 'SC',
  'south dakota': 'SD', tennessee: 'TN', texas: 'TX', utah: 'UT', vermont: 'VT', virginia: 'VA',
  washington: 'WA', 'west virginia': 'WV', wisconsin: 'WI', wyoming: 'WY',
}

// "Illinois" -> "IL"; a code or an unknown name comes back unchanged (upper-cased if 2 letters).
export function toStateCode(value) {
  const trimmed = (value ?? '').trim()
  if (/^[A-Za-z]{2}$/.test(trimmed)) return trimmed.toUpperCase()
  return STATE_CODES[trimmed.toLowerCase()] ?? trimmed
}

export function isStateCode(value) {
  return /^[A-Za-z]{2}$/.test((value ?? '').trim())
}

// Every state (and DC) for a picker, by name: [{ code: 'AL', name: 'Alabama' }, …].
export const STATE_OPTIONS = Object.entries(STATE_CODES)
  .map(([name, code]) => ({ code, name: name.replace(/\b\w/g, (c) => c.toUpperCase()).replace(' Of ', ' of ') }))
  .sort((a, b) => a.name.localeCompare(b.name))
