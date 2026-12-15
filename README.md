# ClaimSphere

**An insurance claims platform for 13 products: customers report and track claims online, adjusters
review them with AI assistance and explainable fraud checks, and the company sees its results in
loss runs and Microsoft Fabric dashboards.**

ClaimSphere follows a claim from the customer's first report to payment and closing. **Personal Auto**
and **Homeowners** work end to end; the other 11 products (Commercial Auto, Dwelling Fire, Renters,
Condo, General Liability, Professional Liability, Cyber, EPLI, D&O, Medical Malpractice, Workers'
Comp) have policies, coverages, premiums and read-only claims with full money histories.

AI reads documents and summarises claims to save adjusters time, and fraud checks point out what
deserves a closer look, but every eligibility check, amount and decision is made by deterministic
business rules and a person.

Two languages, each where it fits: the **C# (.NET) API** owns the business (login, claims, money, loss
runs, decisions), and a **Python (FastAPI) Document Reader** reads repair estimates. The C# API checks
everything the reader returns and falls back to its own reader if Python is unavailable.

## Screenshots

All data shown is fictional demo data.

**Customer – report a claim from documents.** The customer uploads a repair estimate, a photo and a
police report; ClaimSphere fills in the claim and shows which details the documents agree on.

![Smart intake: details filled from the customer's documents](docs/screenshots/customer-smart-intake.png)

**Adjuster – Risk tab.** A risk level with its reasons, an evidence check of the story against the
documents, and risk signals across all claims. These point out what to look at; they never decide.

![Adjuster Risk tab: risk level, evidence check and risk signals](docs/screenshots/adjuster-risk-tab.png)

**Admin – loss run.** A policy's claims history valued as of a chosen date, with the loss and defence
ratio for each term.

![Admin loss run for a General Liability policy](docs/screenshots/admin-loss-run.png)

**Power BI – business performance.** Premium, claim cost and loss ratio for the year against the same
period last year, with the products and states driving the change. Built on Microsoft Fabric.

![Power BI business performance page](docs/screenshots/powerbi-business-performance.png)

**Real-Time Dashboard – claims as they happen.** Claim events stream from the app through a Fabric
Eventstream into an Eventhouse; the board shows new claims, decisions and payments within seconds.

![Fabric Real-Time Dashboard with live claim events](docs/screenshots/fabric-live-dashboard.png)

## Features

**Customer**
- **Create an account** without a policy, then **add a policy** with its number and date of birth
  (the name and date of birth must match the policyholder); add more policies any time
- **Add or remove cars**: the VIN fills in the car; ClaimSphere checks the request and adds it at
  once, or a senior adjuster decides
- Report a car claim **from documents** (repair estimate, police report, photos): the claim fills
  itself in, and you answer only what's missing or conflicting
- Or report it with a guided form, with instant checks for policy period, status, car cover and
  address; save and finish later
- Report **fire or smoke damage to a home**: what was damaged, where you're staying, the fire
  department report (or send it later)
- Small, clean, low-risk car claims are **approved automatically**
- **Messages** inbox (bell with unread count) and **emails** for every update
- See the decision, payout and payment reference; for homes, "approved now" and "after the repair
  (up to)"; never internal notes, reserves, risk or AI output

**Adjuster**
- Claims assigned automatically by product family (Auto, Property, Liability, Workers' Comp): the
  least busy adjuster by weighted workload; High severity or High risk to seniors
- Review in five tabs: **Overview** (AI summary) → **Risk** → **Verification** → **Evaluation** → **Decision**
- **Risk tab**: a risk level with its reasons, investigations that block approval, the
  **evidence check** (the story against the documents and weather records) and **21 risk signals**
  from rules and machine learning, each with its evidence
- **Car evaluation**: repair lines compared with company benchmarks; payable calculated on the server
- **Home evaluation**: each item's replacement cost, age and wear (at most 80%), one deductible per
  claim, pay now and hold back the rest until the repair invoice (180 days), two payments
- Request information, approve (full/partial) or deny, record settlement, close

**Fraud detection** (signals with plain reasons; never a decision on its own)
- Rules: reused files, same VIN on another customer's claim, timing, history, unknown or
  expensive shops, edited PDFs, documents that contradict the story
- **Perceptual hashing (pHash)**, **PDF tampering**, **graph analysis** (customers linked by car,
  shop or driver), **Isolation Forest** and a **learned model** (ML.NET logistic regression)

**Admin**
- **Policies**: every policy, in pages, with server-side search, status and product filters and
  sortable columns; issue Personal Auto and Homeowners policies with a premium
- **Policy page**: each term (New or Renewal) with its premium and coverages; claims with paid,
  still set aside and total cost; read-only **claim page** with every dated money row and status change
- **Loss runs**: a policy's or customer's claims history **as of any date**, with earned premium and
  loss ratio per term; **Download CSV** and **Print**
- Dashboard (counts from the server), Employees with the product families each adjuster handles

**Analytics (Microsoft Fabric)**
- 20 privacy-safe `fabric` views (no emails, birth dates, streets or VINs) copied into bronze →
  silver → gold Lakehouses every 2 hours and nightly, with row and money checks at each layer
- Power BI report on a Direct Lake model: **Business performance**, **Claims operations**,
  **Customers**, **Loss run** (with loss and claim detail) and **Loss ratio drivers**; Fabric's loss
  run matches the app's to the cent
- **Live stream**: every new claim, reserve change, payment and status change is written to an outbox
  in the same save and sent to a Fabric Eventstream → Eventhouse, shown on a **Real-Time Dashboard**
  and a Power BI **Live** page within seconds

**Data**
- Every money event is a dated row (reserve, payment, recovery, per pot) and every status change is
  recorded, so any number can be worked out as of any date
- A **data generator** creates 5 years of realistic history (5,000 customers, ~6,900 policies,
  ~2,500 claims) and can remove it again exactly

**Security**
- Cookie login with three roles, idle sign-out after 60 minutes, CSRF protection
- 5 wrong passwords lock an account for 15 minutes; rate limits on sign-in, sign-up, password reset
  and uploads
- HTTPS-only cookie, HSTS and security headers outside Development; one error handler (no details
  leak); `/health` endpoint
- Activity log of every important action

## Tech stack

| Layer | Technology |
|---|---|
| Frontend | React 19, React Router, Vite |
| Backend | ASP.NET Core Web API (.NET 10), C# |
| Data | Entity Framework Core; **Azure SQL** (demo database), SQL Server 2022 in Docker (tests, local) |
| Auth | ASP.NET Core Identity, HttpOnly cookie sessions |
| AI | Groq (default) and Hugging Face via the OpenAI-compatible API |
| Document Reader | **Python 3.13, FastAPI, pypdf** (`services/document-reader`): reads repair estimates; the C# reader is the fallback |
| Machine learning | ML.NET (logistic regression), own Isolation Forest, SkiaSharp (photo fingerprints) |
| Analytics | Microsoft Fabric: Lakehouses, PySpark notebooks, pipelines, Direct Lake model, Power BI; Eventstream + Eventhouse (live) |
| Email | MailKit over SMTP; Mailpit test inbox in Docker |
| Outside data | NHTSA VIN decoder, Photon addresses, Open-Meteo weather |
| Proxy | NGINX (optional single address) |
| Tests | xUnit (backend), pytest + ruff (Document Reader), Playwright (end-to-end), GitHub Actions (CI) |

## Architecture

```mermaid
flowchart LR
    B[Browser<br/>React app] --> P{Vite :5173<br/>or NGINX :8080}
    P -->|/api| A[ASP.NET Core API :5019]
    A --> R[Services<br/>business rules, fraud checks,<br/>loss runs]
    R --> D[(Azure SQL<br/>or local SQL Server :1434)]
    R --> F[Document storage]
    R -->|repair estimates<br/>shared key| DR[Python Document Reader :5050<br/>FastAPI: layout rules + AI prompt]
    DR --> AI[AI provider]
    R -->|summaries, police reports, photos,<br/>and the fallback reader| AI
    R --> M[Mailpit :1025<br/>test inbox :8025]
    D -->|fabric views,<br/>every 2 h + nightly| L[Fabric Lakehouses<br/>bronze → silver → gold]
    L --> PB[Power BI dashboards]
    A -.->|outbox events| ES[Fabric Eventstream] -.-> EH[Eventhouse<br/>Live dashboard]
```

## Getting started

### Prerequisites
- Docker Desktop
- .NET 10 SDK
- Node.js and npm
- Once, from the repo root: `dotnet tool restore` (installs `dotnet ef`)

### Run it locally (three terminals)

```bash
# 1. Database and test inbox
docker compose up -d sqlserver mailpit

# 2. Backend: a separate demo database with seeded data
scripts/demo-db.sh reset      # first time, or to start fresh (also empties the test inbox)
scripts/demo-db.sh start      # http://localhost:5019 (Swagger: /swagger)

# 3. Frontend
cd frontend
npm install                   # first time
npm run dev                   # http://localhost:5173
```

- Emails ClaimSphere sends appear in the test inbox at http://localhost:8025. Nothing reaches
  real inboxes; real delivery only needs the `Email:*` settings of a mail server.
- A reset deletes everything created in the app and rebuilds the seeded demo data.
- SQL tools: server `localhost,1434`, user `sa`, password `ClaimSphere_Dev123`, database
  `ClaimSphere_Demo` (port 1434, not the default 1433).
- Optional single address through NGINX: `docker compose up -d nginx`, then open http://localhost:8080.

### Run it on Azure SQL

The demo database lives in Azure SQL. With its connection string in user-secrets
(`ConnectionStrings:DefaultConnection`), a plain run uses it:

```bash
cd backend/ClaimSphere.Api
dotnet run --launch-profile http
```

Schema changes reach Azure only through a backup → practice copy → apply → compare routine, never by
`dotnet ef database update` against Azure.

### AI setup (optional)

Without a token, everything works except the AI buttons, which explain that no AI is set up;
sample documents are still read by the built-in layout rules. Groq is the default provider and
Hugging Face the backup. Tokens are never stored in the repository:

```bash
cd backend/ClaimSphere.Api
dotnet user-secrets set "Ai:Providers:Groq:Token" "<your Groq key>"
dotnet user-secrets set "Ai:Providers:HuggingFace:Token" "<your token>"
```

### Python Document Reader (optional)

By default the API reads repair estimates itself. To let the Python service read them instead (the
same readings for every sample document, checked by `tools/ClaimSphere.ReaderCheck`):

```bash
export READER_SHARED_KEY="$(openssl rand -hex 32)"   # the same key goes to the API below
export READER_AI_GROQ_TOKEN="<your Groq key>"        # optional: only for estimates the layout rules can't read
docker compose up -d document-reader                 # or run it with uvicorn: services/document-reader/README.md

cd backend/ClaimSphere.Api
dotnet user-secrets set "DocumentReader:Engine" "Python"
dotnet user-secrets set "DocumentReader:SharedKey" "$READER_SHARED_KEY"
```

On start the API logs which reader it uses. If the Python service is down, the C# reader takes over.

### Live stream (optional)

Off by default. To send claim events to a Fabric Eventstream, set `Streaming:ConnectionString`
(the Eventstream's custom endpoint) and `Streaming:Enabled` = `true` in user-secrets, then restart
the backend. Step by step: [docs/FABRIC-SETUP.md](docs/FABRIC-SETUP.md).

## Demo accounts

All passwords: `Test@123`

| Role | Accounts |
|---|---|
| Customer | jordan@test.com (car PA01 + home PH01), priya@test.com, marcus@test.com, elena@test.com, daniel@test.com |
| Adjuster | alex@test.com (senior, Auto), sam@test.com (senior, Property), dana@test.com (junior, both) |
| Admin | taylor@test.com |

Alicia Moreno (PA06, born Apr 12, 1990) and Noah Patel (PA07, born Nov 2, 1988) have policies but
no account: sign up with their last name and date of birth, then add the policy. Or, as Taylor,
issue a policy for anyone and use **Use a sample VIN** for the car.

The generated history adds 13 adjusters for all four product families and 5 customers (car, home,
both, General Liability, Workers' Comp) with logins.

[DEMO-DATA.md](DEMO-DATA.md) lists every demo claim, policy, adjuster and generated login, plus ready
VINs. Ready-made scenarios with sample documents are in
[sample-documents/README.md](sample-documents/README.md).

## Data generator

```bash
export DATAGEN_CONNECTION="<connection string>"   # never commit it
dotnet run --project tools/ClaimSphere.DataGen -- runs                                 # list runs
dotnet run --project tools/ClaimSphere.DataGen -- generate --customers 5000 --seed 42  # write a run
dotnet run --project tools/ClaimSphere.DataGen -- remove --run 1                       # remove one run
dotnet run --project tools/ClaimSphere.DataGen -- live --per-minute 10 --minutes 10    # new claims, payments and status changes as they happen
```

The same seed gives the same data. Every generated row is tagged with its run, so `remove` takes
out exactly that run and nothing else. `live` writes events to the outbox, which the app sends to
Fabric when the live stream is on; Ctrl+C stops it.

## Tests

```bash
dotnet test backend/ClaimSphere.Api.Tests      # 618 backend tests (in-memory DB, fake AI)
cd services/document-reader && .venv/bin/pytest # 79 Document Reader tests (fake AI)
scripts/e2e.sh --workers=2                     # 45 end-to-end browser tests
```

`scripts/e2e.sh` resets a separate `ClaimSphere_Verify` database and runs its own backend and
frontend (ports 5029 and 5183), so it never touches the demo data. See [e2e/README.md](e2e/README.md).
GitHub Actions builds and tests the backend, frontend and Document Reader on every push
([.github/workflows/ci.yml](.github/workflows/ci.yml)). `tools/ClaimSphere.ReaderCheck` compares the Python and C#
readers on every sample PDF ([services/document-reader/README.md](services/document-reader/README.md)).

## Project structure

```
backend/ClaimSphere.Api/        API: Controllers, Services (claim rules per family, money record, loss runs,
                                Fraud, Intake, Ai, Messages, Security, Streaming), Models, Data, Migrations
backend/ClaimSphere.Api.Tests/  xUnit tests
frontend/src/                   React app: pages (customer, adjuster, admin), layout, components, api
services/document-reader/       Python Document Reader: FastAPI app, pytest tests, Dockerfile
e2e/                            Playwright tests
tools/ClaimSphere.DataGen/      Historical data generator
tools/ClaimSphere.ReaderCheck/  Compares the Python and C# estimate readers
fabric/                         Fabric views, notebooks, pipelines, semantic model, report, live stream
sample-documents/               Fictional documents for demos and their generators
scripts/                        demo-db.sh, e2e.sh, make-documents.sh, SQL scripts
nginx/                          Reverse-proxy configuration
docs/                           Documentation
```

## Documentation

| Document | What's in it |
|---|---|
| [DEMO-DATA.md](DEMO-DATA.md) | Demo claims, policies, adjusters, logins and VINs |
| [sample-documents/README.md](sample-documents/README.md) | Ready-made claim scenarios with their documents |
| [fabric/README.md](fabric/README.md) | Every Fabric file and how it's run |
| [docs/FABRIC-SETUP.md](docs/FABRIC-SETUP.md) | Building the Fabric side step by step in the portal |
| [docs/DEMO-RECORDING.md](docs/DEMO-RECORDING.md) | Script for recording the Fabric demo |
| [services/document-reader/README.md](services/document-reader/README.md) | The Python Document Reader: addresses, settings, running and checking it |
| [e2e/README.md](e2e/README.md) | Running the end-to-end browser tests |
| [docs/FOLDER_STRUCTURE.md](docs/FOLDER_STRUCTURE.md), [docs/CODE_FLOW.md](docs/CODE_FLOW.md), [docs/CONCEPTS.md](docs/CONCEPTS.md), [docs/PRESENTATION.md](docs/PRESENTATION.md) | Folders, main flows, concepts and the demo script, written before the multi-product work |

## Status and roadmap

**Complete (v1.0):** Personal Auto and Homeowners claims end to end (reporting by form or from
documents, evidence check, risk signals and five fraud algorithms, automatic approval, evaluation,
decision, payments, closing); all 13 products with terms, coverages and premiums; one record per
person; loss runs as of any date; 5 years of generated history; paging on the admin Policies list;
Fabric copy, checks, model and dashboards, with the loss run matched to the app to the cent; the live
stream into Fabric (Eventstream, Eventhouse, Real-Time Dashboard, Live page); production security; CI.

**Since v1.0:** a Python (FastAPI) Document Reader for repair estimates, switched on by a setting, with
the C# reader as the fallback; both read all sample documents the same.

**Future work:** the Python reader for police reports and photos; online premium payments; cloud
storage for documents, real email, Key Vault and monitoring; deployment to Azure with HTTPS.

---

All people, vehicles, businesses and documents in the seed and generated data are fictional.
