# ClaimSphere — Presentation Guide (10 minutes, mixed audience)

This guide has four parts: the **running order**, a **speech** you can follow, a **preparation
checklist**, and **likely questions** with short answers. Keep the business story first and the
technology short. The live demo is the main proof that the app works.

---

## 1. Running order (10 minutes)

| Time | Part | On screen |
|---|---|---|
| 0:00–1:00 | The problem and what ClaimSphere does | Landing page |
| 1:00–1:30 | Three roles and the claim life cycle | Landing page / one slide |
| 1:30–2:30 | **Admin** issues a policy; the customer gets it | Taylor: Policies → New policy → Mailpit email |
| 2:30–3:45 | **Customer** reports a claim from documents → **approved automatically** | Jordan: Report a claim → upload 3 documents → approved |
| 3:45–6:15 | **Adjuster** reviews with AI help and approves | Dana: CL11 → AI summary → Verification → Evaluation → Approve |
| 6:15–7:30 | **Smart moment:** fraud check catches a reused photo | Alex: CL01 → upload a photo from another claim → Risk tab |
| 7:30–8:00 | **Customer** sees the result | Marcus: Messages (approved) |
| 8:00–9:00 | How it's built, and how fraud detection works | README architecture diagram |
| 9:00–10:00 | Summary and what's next | — |

**Why this order.** One quick end-to-end story (policy → claim → payment decision) proves the
product works; the automatic approval shows it saves time; the fraud moment shows it is safe.
Everything else goes into the backup list for questions (section 3).

**Demo route.** These seeded claims and files make the demo short and predictable:

- **Taylor** (`taylor@test.com`) → **Policies → + New policy**: a new person (e.g. Akanksh Reddy,
  born 07/12/1998, `akanksh@test.com`), **Use a sample VIN**, plate, value → **Issue policy**
  (PA08 on fresh data). Open http://localhost:8025: "Your ClaimSphere policy PA08 is ready".
- **Jordan** (`jordan@test.com`) → **Submit a New Claim → upload my documents**: the three files in
  `sample-documents/intake/1-jordan-rear-end-complete/` → check the details → confirm. The early
  eligibility checklist shows ✓; the claim is **approved automatically** for about **$1,140**
  (needs the AI; see the fallback in section 3).
- **Dana** (`dana@test.com`) reviews **CL11** (Marcus, Tesla Model Y, rear-ended). Its estimate is already attached.
  **Start review** → AI summary (Overview) → Verification tab: the estimate's **ClaimSphere review** (or **✦ AI review**) → **Confirm** →
  **Mark reviewed** on the photo → **Complete verification** → Evaluation tab: **Add 4 lines to the
  evaluation** → **Accept suggested amounts** → **Finalize evaluation** → Decision tab: **Approve**.
  Expected result: supported **$4,400**, minus the $1,000 deductible = payable **$3,400**.
- **Smart moment — Alex** (`alex@test.com`), **CL01** (Jordan's Camry). Verification tab →
  **Upload** → Damage Photo → `sample-documents/CL14/attached/ioniq5-hail.jpg` (a photo already
  on Daniel's claim) → **Risk** tab: **High: "A photo was already used on another claim"**, related
  **CL14 · another customer**, with a next step and **Request information**. The risk level at
  the top goes up, with its reasons.
  *Stronger variant (prepare the file beforehand):* a resized or cropped copy of
  `sample-documents/CL11/attached/model-y-rear.jpg` uploaded to **CL09** as Dana → **"A photo
  looks like a resized or cropped copy of a photo on CL11"**, tagged *Photo match*, with both
  fingerprints under **Show the evidence**.
- **Marcus** (`marcus@test.com`) → bell → **Messages**: "CL11 approved: $3,400", also in Mailpit.

All passwords are `Test@123`.

---

## 2. Speech (high level, in plain words)

> Lines in *italics* are what you do on screen while you speak.

**Opening (1 min)**
"Good [morning/afternoon]. When someone has a car accident, filing an insurance claim is often
slow and confusing, and insurers lose money to fraud they can't see. Adjusters spend hours reading
repair estimates and checking amounts by hand.

ClaimSphere is a claims platform for both sides. Customers file and track claims online. Simple
claims are approved in seconds, adjusters get AI help and fraud checks for the rest, and every
decision and every dollar stays under clear, consistent rules."

**Roles (30 s)**
"There are three roles: the **customer**; the **adjuster** who reviews claims; and the **admin**,
who issues policies and manages the team. A claim moves from New, to Under review, to Approved or
Denied, then to payment and Closed."

**Admin issues a policy (1 min)**
*Log in as Taylor. Policies → New policy, fill in, Use a sample VIN, Issue policy.*
"In real life the customer buys a policy from the insurer. Here the admin stands in for the
insurer's office. The VIN fills in the car by itself and is checked like a real one: a car can't
be on two active policies."
*Open Mailpit.*
"The customer gets the policy number by email. Once they sign up with that address, it's in their
ClaimSphere inbox too, and they add it with their date of birth."

**Customer: a claim approved automatically (1 min 15 s)**
*Log in as Jordan. Submit a New Claim → upload documents.*
"Jordan just uploads his repair estimate, police report and photo. ClaimSphere reads them and fills
in the claim. He only answers what's missing, and he sees right away that the date and the car
are covered."
*Confirm.*
"This one is small, the documents agree, there are no risk signals and every repair line is within
the company's prices, so the rules approve it **straight away**. An adjuster still arranges the
payment, but nobody has to review it."

**Adjuster demo (2 min 30 s)**
*Log in as Dana (second browser window). Open CL11, Start review.*
"Bigger or unusual claims go to an adjuster, the least busy one, and seniors get the high-risk
ones. The review goes Overview, Risk, Verification, Evaluation, Decision. AI writes a short summary
first."
*Verification tab: open the estimate's review (ClaimSphere review, or ✦ AI review).*
"AI reads the body shop's estimate: the shop, the VIN, every repair line. ClaimSphere compares it
with the claim. AI only reads; a person confirms."
*Confirm; Mark reviewed on the photo; Complete verification; Evaluation: Add 4 lines, Accept suggested amounts.*
"The money is calculated by rules: each repair against the company's benchmark price for that kind
of car, then the deductible and the coverage limit."
*Finalize evaluation, show $3,400; Decision tab: Approve.*
"$4,400 supported, minus the $1,000 deductible: $3,400. The adjuster can't type a different amount."

**Smart moment: fraud detection (1 min 15 s)**
*Switch to the third browser, signed in as Alex, CL01 open. Upload the hail photo, open the Risk tab.*
"Now something insurers really care about. This photo is already on another customer's claim.
ClaimSphere compares every claim with all the others, because most fraud is invisible inside one
claim. It shows a High signal with the reason, the related claim, and a next step."
*Point at the risk level and the list of checks.*
"There are 21 checks. Besides rules, it uses machine learning: photo fingerprints that catch a
copy even when it's resized or cropped, edited PDFs, rings of customers linked through the same
shop or other driver, an anomaly model that spots unusual claims, and a model that learns from the
investigations adjusters close. None of it denies a claim. It tells a person where to look."

**Customer sees the result (30 s)**
*Log in as Marcus, open Messages.*
"And the customer sees the result in his inbox and by email: approved, $3,400. Never the internal
notes, the risk or the AI's working."

**How it's built (1 min)**
*Show the architecture diagram.*
"The screens are a **React** app. Behind it is an **ASP.NET Core** API in C#, where all the rules,
security and fraud checks live, with **SQL Server** in **Docker**. Machine learning runs inside the
API with **ML.NET**. Login uses secure cookie sessions with three roles. AI runs through Groq but
only assists. And it's tested: 424 automated backend tests, 31 end-to-end browser tests, and
automatic checks on every change through GitHub Actions."

**Close (1 min)**
"So ClaimSphere approves simple claims in seconds, saves adjusters time with AI reading, catches
suspicious claims with explainable checks, and keeps every decision consistent and auditable. Next
steps would be cloud deployment with HTTPS and real email delivery. Thank you. I'm happy to take
questions."

---

## 3. Preparation checklist

**The day before**
- [ ] `docker compose up -d sqlserver mailpit`, then `scripts/demo-db.sh reset` and `scripts/demo-db.sh start`.
      Fresh data; the reset also empties Mailpit; the start-up log lists the AI providers (Groq).
- [ ] Rehearse the full route twice with a timer, then **reset again** so the numbers match this guide.
- [ ] Record a **backup screen recording** of the whole demo in case of Wi-Fi or AI problems.
- [ ] Optional: prepare the resized/cropped copy of `model-y-rear.jpg` for the stronger fraud variant.

**One hour before**
- [ ] Start Docker, the backend (`scripts/demo-db.sh start`) and the frontend (`cd frontend && npm run dev`).
- [ ] Use **browser windows that don't share cookies**: Chrome for Taylor and customers, a
      private/incognito window for Dana, and **Safari** (or a second Chrome profile) for Alex with
      CL01 open on the Verification tab. Logging in as someone else in the same window signs out
      the first person. Sign in no more than 30 minutes before (idle sign-out after 60).
- [ ] Have Mailpit (http://localhost:8025) open in a tab.
- [ ] Zoom the browser to 110–125% so the room can read it; close other tabs and notifications.
- [ ] **Don't reset during the demo**: a reset deletes everything created in the app.

**If something goes wrong**
- Automatic approval doesn't happen (AI slow or offline): say "the AI only reads documents; when it
  can't, the claim simply goes to an adjuster", show the claim assigned, and move on.
- AI slow on CL11: add the 4 lines by hand: Rear bumper cover (Body / Exterior, $1,700); Tail
  lamp assembly (Lighting, $1,150); Rear camera calibration (Calibration / Electronics, $650);
  Refinish rear bumper (Paint / Refinish, $900). Then continue.
- Backend not reachable: check the backend terminal; restart with `scripts/demo-db.sh start`.
- Anything else: switch to the backup recording and keep talking.

**Backup scenarios for questions** (open one only if someone asks; all seeded, password `Test@123`)

| If asked about… | Log in as | Open | What it shows |
|---|---|---|---|
| The story not matching the documents | dana@ | **CL07** → Start review → Verification: upload `sample-documents/intake/7-jordan-hail-claim-collision-estimate/camry-front-estimate.pdf` → **Risk** tab | Evidence check: "the estimate points to a collision" on a hail claim; correct the incident type |
| A wrong vehicle on the estimate | sam@ | **CL12** → Verification → the estimate's ClaimSphere review | VIN and car **differ from the claim**, High risk → Flag → **Request a corrected estimate** (the flag alone stays internal). Full steps: DEMO-DATA.md, scenario 2 |
| A shop charging too much | dana@ | **CL09** → Evaluation (after the document reviews and verification) | Calibration "Over by $600", supported at the $4,000 EV benchmark; payable $9,400 |
| A car that's nearly written off | alex@ | **CL13** → Evaluation | Repair is 97% of the car's value → **Potential Total Loss**, finalize blocked |
| Investigations | alex@ | **CL13** → Refer for investigation | Approval blocked until closed as Cleared or Fraud confirmed |
| Adding a car | a customer | My policies → + Add a vehicle → **Use a sample VIN** | Added at once with every check ticked; a VIN on another policy goes to a senior |
| Payment and closing | dana@ | **CL05** (approved, $850) | Start settlement → record → close |
| Workload and fraud status | taylor@ | Dashboard | Points per adjuster; Fraud detection panel; Employees → set inactive moves claims |
| Security / sign-out | any | Leave the app idle | "Still there?" at 58 minutes, sign-out at 60 (explain rather than wait) |

The full list of scenarios with expected amounts is in `sample-documents/README.md`; the demo data
is in `DEMO-DATA.md`.

---

## 4. Likely questions

| Question | Short answer |
|---|---|
| Does the AI approve claims? | No. AI only reads documents and summarises. Rules calculate the amount; automatic approval is six rule checks; a person decides everything else. |
| What does the machine learning do, then? | It finds what deserves a look: reused photos (perceptual hashing), unusual claims (Isolation Forest) and patterns that matched past fraud (logistic regression learned from adjusters' investigations). Each result is a signal with a reason, never a decision. |
| How can it learn fraud without fraud data? | Most checks need none: rules, photo fingerprints, PDF checks, the graph and the anomaly model work from day one. The learned model waits until adjusters have closed 20 investigations and reports its accuracy. |
| Why compare with other people's claims? | Most fraud is invisible inside one claim: the same photo or the same "other driver" only shows up next to other claims. Adjusters see other customers only as claim numbers. |
| Could a genuine customer be refused by the fraud checks? | No. Signals only raise the risk level and route the claim to a person; most claims with a signal are genuine. |
| How is login secured? | ASP.NET Identity with hashed passwords, an HttpOnly cookie, SameSite + a custom header against forged requests, role checks on every endpoint, idle sign-out; a policy can only be added with its number, the holder's date of birth and last name. |
| How do you know it works? | 424 backend tests (including each fraud algorithm on data with a known answer), 31 end-to-end browser tests on a separate database, and CI on every push. |
| How are claims assigned? | After automatic approval is tried: the least busy adjuster by weighted workload; High severity or High risk to seniors; an inactive adjuster's claims move to colleagues. |
| Do emails really get sent? | Yes, over SMTP, to a local test inbox (Mailpit) so nothing reaches real people. Real delivery is only a settings change. |
| What's not done yet? | Cloud deployment/HTTPS, real email delivery, formulas for liability/rental/towing, login lockout, appeals. |
| Why these technologies? | React for interactive screens, ASP.NET Core for a fast, secure, typed API, SQL Server for reliable relational data, ML.NET to keep machine learning inside the same app, and Docker so it runs the same everywhere. |

---

## 5. Tips for presenting well

- **Tell a story, not a feature list.** Follow one policy and one claim from start to finish.
- **Say what you'll show, show it, then say what it proved.** One sentence each.
- **Don't read code on screen.** Mention it only if asked, and use the diagrams in [CODE_FLOW.md](CODE_FLOW.md).
- **Talk while things load.** Keep a sentence ready for document reading and the AI analysis.
- **Stop at 10 minutes.** If you're running late, skip the customer-result step and only mention it.
