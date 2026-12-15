// Relative, not absolute — resolves against whichever origin served the page, so the same
// build works whether accessed directly (Vite's own dev proxy below forwards /api to the
// backend) or through the NGINX reverse proxy in front of both (nginx/nginx.conf).
export const API_BASE_URL = '/api'

// Inactivity sign-out. Must match the backend login cookie (Program.cs
// ConfigureApplicationCookie: ExpireTimeSpan 60 min, sliding), so the screen signs out
// when the server session would have ended anyway. The warning shows for the last part.
export const SESSION_IDLE_MINUTES = 60
export const SESSION_WARNING_SECONDS = 120

// Fired when any API call finds the session gone (401); AuthContext signs the user out.
export const SESSION_EXPIRED_EVENT = 'claimsphere:session-expired'
