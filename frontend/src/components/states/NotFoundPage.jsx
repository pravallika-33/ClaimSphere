import { Link } from 'react-router-dom'
import './states.css'

export default function NotFoundPage() {
  return (
    <div className="state-fullpage">
      <h1>404</h1>
      <p>We couldn&apos;t find that page.</p>
      <Link to="/">Go back home</Link>
    </div>
  )
}
