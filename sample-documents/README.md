# ClaimSphere sample documents and test scenarios

Fictional documents that match the seeded customers, vehicles and claims. Use them for manual
testing and presentations. Every login uses the password `Test@123`.

- `<claim>/attached/` files are already on the claim, as customer uploads waiting for review.
- `<claim>/to-upload/` files are for you to upload during the scenario, either as the adjuster
  (Verification tab → Upload Document) or as the customer (their claim page).

Estimates, supplements and police reports are text PDFs, which the AI estimate analysis can read.
Photos are labelled placeholders. To use real photos instead, replace a `.jpg` and keep its name.

**Sign-up (C1/C2).** Two policyholders have no login yet, for trying **Create an account → Add a
policy → Add a vehicle**. Sign up with the same last name and date of birth, then add the policy:

| Name | Date of birth | Policy | Car on it |
|---|---|---|---|
| Alicia Moreno | Apr 12, 1990 | PA06 | 2021 Honda Accord |
| Noah Patel | Nov 2, 1988 | PA07 | 2022 Ford Escape (VIN 1FMCU9J93NU000456) |

A new car that passes every check, e.g. VIN `2T3RWRFV3PW000321` (2023 Toyota RAV4), is added at
once. Noah's Escape VIN added to Alicia's policy goes to a senior adjuster (Alex or Sam).

**Emails and Messages.** Start the test inbox once with `docker compose up -d mailpit`, then open
http://localhost:8025: every email ClaimSphere sends lands there (nothing reaches real inboxes).
Customers also see the same updates under **Messages** (bell in the header). Policy-ready and
password-reset emails are email only.

**Your own people.** Sign in as Taylor (admin) → **Policies → + New policy** to issue a policy for
any name, date of birth and email (it gets the next number: PA08 on a fresh database). Then create an account with the
same last name and date of birth and add that number. Use a VIN not on another policy, e.g.
`2T3RWRFV2PW000777` (2023 Toyota RAV4) or `2T3RWRFV3PW000321`.

## Fresh data, as often as you like

Use a separate database, so your everyday `ClaimSphere` database is never touched. Stop any
backend running on port 5019 first.

```
scripts/demo-db.sh reset          # recreate ClaimSphere_Demo and clear its files
scripts/demo-db.sh start          # run the backend on it (seeds claims and documents on start)
cd frontend && npm run dev        # in another terminal
```

End-to-end tests use `ClaimSphere_Verify`: `scripts/demo-db.sh reset ClaimSphere_Verify`, then
`start ClaimSphere_Verify`, then `cd e2e && npx playwright test`.

## Documents for a claim you create yourself

A claim you file during testing or a presentation gets its number (for example CL15) only when
you submit it, so it has no sample documents. Make matching ones after submitting:

```
scripts/make-documents.sh CL15                 # reads the claim from ClaimSphere_Demo
scripts/make-documents.sh CL15 --total 3200    # choose the estimate total (default: the customer's estimated loss)
```

It reads the claim's customer, policy, vehicle and incident, and writes `repair-estimate.pdf`,
`damage-photo.jpg` and, for collisions, theft and vandalism with a police report, `police-report.pdf`
to `sample-documents/live/<claim>/` (not committed; the folder is replaced each time you run it, so no cleanup is needed after a reset). Then upload them as the customer (claim
page) or as the assigned adjuster (Verification tab → Upload Document), with the type it prints.

Presenting it: ClaimSphere never creates documents. In real life the repair shop writes the
estimate and the customer uploads it; the script plays that fictional shop. For example: "I've
just filed a claim. A body shop would now send me an estimate, so I'll generate one for this claim
and upload it." Everything after the upload (file checks, AI reading, verification, evaluation)
is the app's real behaviour.

## Smart intake: documents for a claim that doesn't exist yet

`intake/` holds document sets with **no claim number**, as a customer would have them before
reporting a claim. Estimates now carry **date of loss, type of loss and point of impact**, and
police reports carry **crash type, other insurer, injuries, other property damaged and towed**, so
the claim form can be filled from them.

| Folder | Log in as | Documents | What intake should do |
|---|---|---|---|
| `1-jordan-rear-end-complete` | jordan@ | Police report, estimate ($1,640), photo | Fill every field; nothing to answer |
| `2-elena-hail-no-report` | elena@ | Estimate ($3,670), photo | Fill policy, vehicle, type, date, amount; ask time, location, anyone else involved, anyone hurt, towed |
| `3-marcus-sideswipe-report-later` | marcus@ | Estimate ($3,220), photo; `later/` police report | Submit with the police report Pending; when `later/` is uploaded, compare it with the answers (it shows a second vehicle) |
| `4-daniel-conflicting-documents` | daniel@ | Police report, estimate ($5,750), photo | Flag two conflicts: date (29 Sep vs 4 Oct) and point of impact (rear vs front) |
| `6-elena-dates-dont-fit` | elena@ | GLE estimate dated 3 Oct for a 6 Oct sideswipe, photo from 29 Sep in Newark, photo from 6 Oct in Woodbridge | Submit (use the second photo's place). As dana@ or whoever gets it, the **Evidence check** shows two findings: the estimate is dated before the accident, and one photo was taken earlier, somewhere else |
| `7-jordan-hail-claim-collision-estimate` | dana@ | Front-left collision estimate and photo | Upload to **CL07** (reported as hail) from Verification. The **Evidence check** says the estimate points to a collision. Try **Mark explained** (outcomes), then **Correct the incident type** to Collision: the coverage moves and the finding closes as "Claim corrected" |
| `8-daniel-hail-made-to-look-like-collision` | daniel@, then his adjuster | "Collision" estimate from a shop seen nowhere else, two hail photos | As daniel@, **Fill in the form myself**: collision, hit and run, 7 Oct, Lincoln Hwy, Edison, NJ 08820; attach the three files. As the adjuster: the photos point to hail (needs the AI photo reading), with **Money at stake**: PA05 has no Comprehensive, so hail pays nothing and only Daniel's own documents support a collision. The weather column shows the real recorded weather for that day |

`5-priya-photos-only/later/altima-front-estimate.pdf` is the evidence-check variant of the rear estimate: upload it to **CL16** instead, and the Evidence check says the estimate repairs the front while the claim and photos say rear.

Older seeded claims' documents were never read: the Evidence check offers **Read them now** (ClaimSphere's rules, no AI).

## Home claims (LOB Phase 4b)

`home/1-jordan-kitchen-fire/` is Jordan's kitchen fire at 48 Maple Avenue (PH01, seeded claim **CL17**).
The two photos are on the claim; `later/` holds the fire department report (Edison Township Fire
Department, report EFD-2026-1184, the document Jordan promised to send) and the contractor's estimate
(Raritan Home Restoration, $17,500, belongings not included). After the first payment (LOB Phase 4c) Jordan
sends `later/raritan-final-invoice.pdf` (work completed, $17,500) and `later/replacement-receipts.pdf`
(belongings, $1,000) as proof of repair. Regenerate them with
`node sample-documents/home-documents.mjs`.

To report a new home claim, sign in as jordan@ → **Submit a New Claim → Fill in the form myself** →
choose **⌂ 48 Maple Avenue** ("Upload my documents" is for car claims).

## Scenarios

Amounts are what ClaimSphere should calculate; the benchmarks depend on the vehicle class.

| Claim | Log in as | Starts as | What to do | Expected result |
|---|---|---|---|---|
| **CL09** Daniel, 2024 Ioniq 5 (EV), collision | dana@ | Under review, 4 documents waiting | Review the 4 documents → Complete verification → add the 4 estimate lines → Finalize → Full approval | Calibration "over by $600", capped at $4,000. Supported $10,400, payable **$9,400**, Full |
| **CL10** Elena, 2025 Mercedes GLE (Luxury), vandalism | dana@ | Under review, 3 documents waiting | Review → verify → add lines; mark "Oil change" (category Other) **Unsupported** with a reason | Refinish capped at $3,000. Supported $5,550, payable **$4,550**, **Partial** |
| **CL11** Marcus, 2024 Model Y (EV), rear-ended | dana@ | New, 2 documents waiting | **Start Review** → review → verify → 4 lines → finalize → approve | All within benchmark. Supported $4,400, payable **$3,400**, Full |
| **CL02** Elena, 2023 Civic, windshield | dana@ | New, no documents | Start Review → **upload** `civic-windshield-estimate.pdf` and the photo → verify → 2 lines | Supported $1,480, payable **$480**, Full |
| **CL07** Jordan, 2024 Camry, hail | dana@ | New, no documents | Start Review → upload the hail estimate and photo → verify → 3 lines | Supported $4,700, payable **$4,200** ($500 deductible) |
| **CL03** Priya, 2025 BMW X5 (Luxury), collision | sam@ | Under review, no documents | Upload the estimate, police report and photos → verify → 5 lines → finalize | $18,200 → $17,500 → **$16,500**, Full |
| CL03, continued: supplement | sam@ | Finalized (before approving) | Upload `bmw-x5-supplement-1.pdf` → warning → **Mark out of date** → **Start revision** → add the bracket ($600, Body) and fender refinish ($900, Paint) → finalize | Version 2: supported $19,000, payable **$18,000**. Version 1 kept |
| **CL12** Priya, 2023 Altima, parking lot | sam@ | Under review, 3 documents waiting | The estimate lists a **BMW X5 VIN**: mark it **Needs attention** → Request information (Repair Estimate) → as **priya@**, upload `altima-repair-estimate-corrected.pdf` → as sam@, Resume Review → change the old estimate's type to **Other** and mark it Reviewed → verify → 3 lines | Supported $3,130, payable **$2,130** |
| **CL13** Elena, 2023 Civic ($25,000), highway crash | alex@ | Under review, 4 documents waiting | Review → verify → 6 lines; support "Frame" and "Airbag" (category Other) at the estimate with an override reason | Supported $24,200 = 97% of the value: **Potential Total Loss**, Finalize blocked → request information or deny |
| **CL14** Daniel, 2024 Ioniq 5, hail | alex@ | Under review, 1 photo waiting | Review → verify → Evaluation shows no repair evaluation → **Deny** | PA05 has no Comprehensive, so there is nothing payable. Denial |
| **CL01** Jordan, 2024 Camry, rear-ended | alex@ (and jordan@) | Under review, 1 photo, open request for an estimate | As **jordan@**, answer the request by uploading `camry-repair-estimate.pdf` → as alex@, review both → verify → 4 lines | Request closes automatically. Supported $4,170, payable **$3,670** |
| **CL04** Priya, 2023 Altima, hit-and-run | alex@ (and priya@) | More info required (police report + photos requested) | As **priya@**, upload the police report and the door photo → as alex@, **Resume Review** → review → upload the estimate → verify → 4 lines | Supported $3,720, payable **$2,720** |
| **CL08** Priya, 2023 Altima, scuff | alex@ | New, no documents | Start Review → upload the estimate → verify → 2 lines → Decision | Supported $800 is below the $1,000 deductible: payable $0, approval unavailable → deny with an explanation |
| **CL05** Marcus, 2024 Model Y, vandalism | dana@ (and marcus@) | Approved, $850 (a $1,850 loss less the $1,000 deductible) | Decision tab → **Start settlement** → amount $800, method Check, reference CHK-77 → the internal note becomes required (less than approved) → **Record settlement** → **Close claim** → as marcus@, open the claim | Amounts above $850 are refused. Marcus sees "Settled: $800 on (date) · Reference CHK-77", never the internal note |
| **CL06** Marcus, 2024 Model Y, storm rollover | sam@ (and marcus@) | Denied | Decision tab → **Close claim** → as marcus@, open the claim | Closed; Marcus sees **Denied · Closed** with the original denial reason |
| **CL15** Marcus, 2024 Model Y, sideswiped (reported from documents) | marcus@ and dana@ | Under review; estimate and photo attached; **police report promised, due 5 days after the last reset** | As marcus@: dashboard reminder and "Still to come · due (date)" on the claim page. As dana@: "Police report due (date)" on the Claims list; Decision shows approval blocked; Verification → **Waive** with a reason (or as marcus@, upload `intake/3-marcus-sideswipe-report-later/later/model-y-police-report.pdf`) | Waived: Marcus sees "No longer needed", never the reason. Uploaded: "Received", and approval is no longer blocked |
| **CL17** Jordan, PH01 home, kitchen fire | sam@ (and jordan@) | New; 2 photos attached; **fire department report promised, due 14 days after the last reset** | As jordan@, upload `home/1-jordan-kitchen-fire/later/edison-fire-department-report.pdf` from the claim page → as sam@, Start Review → Verification: upload `maple-ave-contractor-estimate.pdf` ($17,500) as Contractor's Estimate, review the photos and the report yourself → Complete verification → Evaluation: add the estimate's 6 items (Dwelling; ages: cabinets and countertop 12 years, range hood 6, drywall 28, paint 4, cleaning has no wear), the belongings (Personal Property: microwave and toaster $450, 3 yrs; food $300; curtains $250, 5 yrs) and the hotel $2,940 + meals $400 (Loss of Use) → Finalize → Full approval → Start settlement → record the first payment → as jordan@, upload `later/raritan-final-invoice.pdf` → as sam@, Decision: invoice $17,500, receipts $1,000 → second payment → Close | Pay now **$12,657**, after the repair up to **$8,183** (Dwelling $7,848 + belongings $335); second payment $8,183; Jordan sees both payments |
| **CL04**, alternative: withdraw | alex@ (and priya@) | More info required | Instead of Priya uploading: Verification → **Withdraw** each open request with a reason | After the last one the claim is back to **Under review**; Priya sees "Request withdrawn: no longer needed" and has no action required. The reason stays internal |
