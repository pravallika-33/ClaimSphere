# ClaimSphere — Concepts (how it works and why)

Plain-language explanations of every technology and idea in ClaimSphere, written so you can
explain each one in a sentence or two during a presentation. Each section answers **what**,
**how it works here**, and **why we chose it**.

## 1. What ClaimSphere is

An auto-insurance claims platform with three roles:

- **Customer** — creates an account, adds their policy and cars, reports a claim (what happened,
  when, where, which car), uploads documents, answers requests, reads updates in Messages and by
  email, and follows the claim to payment.
- **Adjuster** (Alex, Dana, Sam) — reviews assigned claims: looks at the risk and fraud checks,
  checks documents, evaluates the repair cost against company benchmarks, approves or denies,
  records the payment, closes. Senior adjusters also decide car requests.
- **Admin** (Taylor) — issues policies (standing in for the insurer's policy system), manages
  employees (role, level, capacity, active or not) and watches workload and fraud detection.

Claim life cycle: **New → Under review → (More info required) → Approved / Denied →
Settlement in progress → Closed.**

## 2. Architecture: three parts that talk over HTTP

| Part | Technology | Job |
|---|---|---|
| Frontend | **React** (JavaScript) built with **Vite** | The screens in the browser |
| Backend | **ASP.NET Core Web API** (C#, .NET 10) | Rules, security, data |
| Database | **SQL Server 2022** in **Docker** | Stores everything |

The frontend never touches the database; it asks the API (a **REST API**: URLs such as
`GET /api/claims/12`, data as JSON). This separation means security and money rules live in one
trusted place — the server — and the screens can change without touching them.

**React** builds the page from components (a header, a claim row, a wizard step) and updates
only what changes. It is a **single-page app (SPA)**: the browser loads once, then switches
pages without reloading (React Router). **Vite** is the development server and build tool: very
fast reloads while coding, and a small optimized bundle for production.

## 3. Database: SQL Server + Entity Framework Core

- **Entity Framework Core (EF Core)** maps C# classes (`Models/Claim.cs`) to tables, so code
  says `context.Claims.Where(...)` instead of raw SQL — which also prevents SQL injection.
- **Migrations** (`Migrations/`) are the schema's version history. A model change → `dotnet ef
  migrations add` → `dotnet ef database update` applies it. Every developer and database gets
  exactly the same structure.
- **Docker** runs SQL Server in a container (`docker compose up -d sqlserver`) so nobody has to
  install it; the same image runs everywhere.
- **Seeding** (`Data/DbSeeder.cs`) fills an empty database with realistic demo customers,
  policies, vehicles, claims and documents.
- Three databases keep work apart: `ClaimSphere` (development), `ClaimSphere_Demo`
  (presentations, resettable with `scripts/demo-db.sh reset`), `ClaimSphere_Verify` (automated tests).

## 4. Login and security

### What kind of login
**Cookie-based session login with ASP.NET Core Identity.**

1. The user types email + password in the Customer or Employee login window.
2. The API checks the password with **Identity**, Microsoft's membership system. Passwords are
   never stored — only a salted, slow **hash** (PBKDF2), so even a database leak doesn't reveal them.
3. On success the server sets a **cookie**. The browser sends it automatically with every
   request; the server reads the user's id and role from it.

Why cookies and not tokens in JavaScript (JWT in localStorage)? Our cookie is **HttpOnly** —
JavaScript cannot read it — so a malicious script can't steal the session. It's the standard,
safest choice when the frontend and API are served together.

### Details worth mentioning
- **Roles**: Customer, Adjuster, Admin. The API checks the role on every endpoint
  (`[Authorize(Roles = "Adjuster")]`); the frontend's `ProtectedRoute` hides pages of other roles.
- **Two portals**: a customer can't sign in through Employee Access and vice versa — a clear
  message instead of a confusing redirect. Deactivated employees can't sign in.
- **Session length**: 60 minutes, **sliding** (each request extends it). **Remember me** makes the
  cookie survive closing the browser.
- **Idle sign-out**: after 60 minutes without activity the app signs you out, warning 2 minutes
  before ("Still there?"). Activity in any tab counts.
- **CSRF protection** (forged requests from another website): the cookie is `SameSite=Strict`,
  and every change (POST/PUT/DELETE) must carry a custom header `X-Requested-With: ClaimSphere`
  that other sites cannot add.
- **Password reset**: a secure one-time token from Identity, sent by email (to the Mailpit test
  inbox locally); in development the link is also shown on screen.
- **Adding a policy**: number + date of birth + the account's last name must match the policyholder,
  with one message for every mismatch, so nobody learns which part was wrong or takes over
  someone else's policy.
- **Data rules**: customers only see their own claims, in a **customer-safe** form (no internal
  notes, review fields, hidden documents or AI output). Only the **assigned adjuster** may act on a claim.
- **Uploads**: PDF, JPG, PNG only, checked by the file's actual first bytes (its "signature"),
  not just the name; max 5 MB.
- **Secrets**: AI tokens live in .NET **user-secrets** / environment variables, never in the code.

## 5. Business rules (deterministic, on the server)

- **Eligibility**: active policy, vehicle on the policy, incident date inside the policy period,
  and the coverage that matches what happened (e.g. hail → Comprehensive, crash → Collision).
- **Severity**: by estimated loss — under $3,000 Low, under $10,000 Medium, otherwise High.
  With no estimate yet: the customer's rough range, or High only for an injury to someone else or
  the theft of a car worth $10,000+.
- **Promised documents**: a police report or estimate the customer will send later gets a due
  date (14 days). The claim is assigned at once; approval waits for it, or for a logged waiver.
  Late or missing promised documents are kept as data for future fraud checks.
- **Smart intake**: details read from the customer's documents are checked by plain rules (car on
  the policy, date inside the policy period, documents agreeing) and each gets a status:
  Verified, Missing, Documents disagree, Please check, or From you.
- **Automatic approval**: a claim passing all six checks (Low severity, Low risk, evidence
  consistent, documents complete, own-car coverage included, every repair line within the
  benchmark) is approved by the rules at once. Anything else goes to an adjuster.
- **Automatic assignment**: after automatic approval has been tried. Work is counted in points
  (Low 1, Medium 2, High 3, half while waiting on the customer, half to pay an automatically
  approved claim); the least busy adjuster under capacity gets it; High severity or High risk only
  to seniors; if everyone is full, the claim waits and is retried. An inactive adjuster's claims move.
- **Cars on a policy**: a VIN is checked (17 characters, no I/O/Q, a check digit, decoded by the
  NHTSA service), may be on only one active policy, and is covered from a start date. A claim
  needs the car covered on the incident date.
- **Evaluation**: each repair line is compared with the **company repair benchmark** for that
  repair type and vehicle class (Standard, Luxury or EV). Suggested amount = the lower of the two.
- **Payable** = `min(max(supported loss − deductible, 0), coverage limit)`, always calculated by
  the server. **Potential total loss** when repair ≥ 75% of the car's value.
- **Settlement**: paying less than approved needs a reason; denied claims can be closed.
- **Activity log**: every important action is recorded with who and when — an audit trail.

## 6. AI — an assistant, never the decision-maker

- **AI features**: a one-paragraph **claim summary** for the adjuster; **repair estimate reading**;
  and for smart intake, reading the customer's **police report**, **estimate** and **damage photos**
  (which part of the car is damaged, the plate if readable).
- **Rules before AI**: documents in a layout ClaimSphere knows are read with plain rules
  (labelled fields and the repair-line table) — no AI call, cost or limit. Only unknown layouts,
  scans and photos go to the AI.
- **Photo camera data**: the date, time and GPS stored in a photo are read by plain code (EXIF),
  and the GPS position becomes a suggested address via Photon. Suggestions only, never facts.
- **How**: the backend calls **Groq** (default) or **Hugging Face** through the standard
  OpenAI-style chat API, so a provider is added or swapped by configuration only. A short
  "busy, try again in N seconds" is waited out once.
- **Checks**: ClaimSphere validates the AI's answer and compares it with the claim (customer,
  VIN, vehicle, claim number, policy). Mismatches are flagged.
- **Human in the loop**: the adjuster confirms or rejects the reading; confirmed lines arrive in
  the evaluation as "needs review". Eligibility, amounts and approval are **never** decided by AI.
- **Cost control**: results are reused for the same file, each document has an analysis limit, and
  customer-triggered reading is capped per customer per day.

## 6b. Fraud detection — explainable signals, never a verdict

**Why compare a claim with other claims?** A fake claim can be perfectly consistent on its own:
story, estimate and photos all agree. The evidence shows only next to other claims: the same photo
on someone else's claim, three customers sharing one shop and one "other driver", a claim far
outside what's normal. So the checks look across all claims, and show other customers only as
claim numbers.

Three layers, all on the **Risk** tab:
1. **Evidence check**: this claim's story against its own documents and weather records
   ("hail reported, but no hail fell there that day"; "photos show the rear, the estimate the front").
2. **Risk signals**: 21 checks, each with a strength (High / Medium / Low), a plain reason and its evidence.
3. **Risk level**: the signals and open evidence findings add up to Low, Medium or High. High
   risk goes to a senior; an investigation blocks approval until it's closed.

The algorithms, in a sentence each:
- **Rules**: reused files, the same VIN on another customer's claim, an incident soon after the
  policy started or a car was added, late reports, many claims in a year, unknown or expensive shops.
- **Perceptual hashing (pHash)**: a photo is shrunk to 32 × 32 grey pixels and turned into its
  frequencies (as in JPEG); the 63 lowest frequencies, compared with their median, form a
  fingerprint of what the picture looks like. A resized, recompressed or cropped copy differs by a
  few bits; a different photo by many. Tested on the sample photos: copies ≈ 6 bits, different photos ≥ 14.
- **PDF tampering**: a PDF saved more than once (each save adds an end marker), edited with online
  editors, or with an amount in a font used nowhere else in the document (a typed-over total).
- **Graph analysis**: claims are joined when they share a car, a repair shop outside the network or
  an "other driver"; following the joins finds rings of three or more customers.
- **Isolation Forest** (unsupervised machine learning): random trees split claims on their numbers
  (amount ÷ car value, days after the policy started, days to report…); unusual claims are isolated
  in few splits. It needs **no examples of fraud**, so it works from day one; it reports which
  numbers are out of line.
- **Learned model** (supervised machine learning, ML.NET logistic regression): each investigation an
  adjuster closes is a labelled example (fraud confirmed or cleared). With 20 or more (5 of each),
  it learns which patterns really meant fraud here, reports its accuracy on claims it hadn't seen,
  and retrains on every close.

**Why explainable signals rather than one opaque score?** An adjuster must be able to say why a
claim was questioned, a customer must never be refused by a black box, and most claims with a
signal are genuine. Nothing here approves or denies; it decides what deserves a person's look.

## 6c. Messages and email

- Every update a customer should know about becomes one message, shown in the in-app **Messages**
  inbox and sent by email, with the same words.
- Emails go into a queue and a background worker sends them over **SMTP** (MailKit), so a slow or
  missing mail server never slows down or breaks what someone was doing.
- Locally the mail server is **Mailpit** (Docker), a test inbox at http://localhost:8025: nothing
  reaches real inboxes. Real delivery is a settings change only.
- A policy notice reaches someone who can't sign in yet by email; once they sign up with that
  address, it's in their inbox too.

## 7. NGINX — reverse proxy

- **What**: NGINX is a web server often placed *in front of* applications. A **reverse proxy**
  receives the browser's requests and forwards each to the right place.
- **How here** (`nginx/nginx.conf`, runs in Docker on port **8080**): requests to `/api/...` go to
  the API (:5019), everything else to the React app (:5173).
- **Why**: the browser sees **one address**, so there are no cross-origin (CORS) problems and the
  login cookie works simply. In production the same layer adds **HTTPS**, compression and caching,
  and can spread load over several API servers.
- In everyday development, Vite's built-in proxy does the same job on :5173, so NGINX is optional locally.

## 8. Other building blocks

- **Address autocomplete**: **Photon** (OpenStreetMap data), called by the backend; state codes
  and ZIP are validated.
- **File storage**: behind an interface (`IFileStorage`); local disk today, cloud storage
  (e.g. Azure Blob/S3) later without changing the rest of the code.
- **Drafts**: the claim wizard saves as you go — "Save and finish later" resumes exactly where you left off.

## 9. Testing and quality

| Level | Tool | What it proves |
|---|---|---|
| Backend tests (424) | **xUnit** with an in-memory database and a fake AI | Business rules, security checks, each fraud algorithm on data with a known answer, edge cases, in seconds |
| End-to-end tests (31) | **Playwright** driving a real Chrome on a separate database | Whole user journeys work in the real app: sign-up and policies, wizard, review, risk and fraud checks, evaluation, settlement, messages, timeouts |
| Continuous integration | **GitHub Actions** | Every push builds the app and runs the backend tests, frontend build and lint automatically |
| Lint | **oxlint** | Catches common mistakes in the frontend code |

**E2E (end-to-end) testing** means testing like a user: open the browser, click, type, and check
what appears — covering frontend, API and database together. It runs on its own database so it
never disturbs demo data.

## 10. Honest limits (good to say if asked)

- Runs locally; no cloud deployment or HTTPS yet (NGINX is ready for it).
- Emails go to a local test inbox (Mailpit); real delivery needs a mail account.
- Fraud checks are signals for a person, not proof. The graph, Isolation Forest and learned model
  need data: three linked customers, 15+ claims, and 20 closed investigations respectively, so on
  the small demo data they rarely fire (their tests use data with a known answer).
- Payable formulas exist for Collision and Comprehensive; Liability, Rental and Towing are recorded but not calculated.
- No login lockout after repeated wrong passwords yet.
- The layout rules only know ClaimSphere's own sample documents; other shops' estimates and other
  police departments' reports are read by the AI.
- The free AI tiers have limits (Groq: about three document readings per minute; Hugging Face: a
  small monthly credit). When the AI is unavailable, customers and adjusters simply fill in the details.
