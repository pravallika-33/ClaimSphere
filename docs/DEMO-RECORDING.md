# Recording the Fabric demo

Fabric trial capacities expire, and after that the dashboards can only be shown from recordings, so record them while
the trial is active. The app itself (Mac + Azure SQL) stays, so recording it is optional.

## 1. How to record on the Mac (built in, nothing to install)

**Before you start**
- Turn on **Do Not Disturb** (Control Center), so no notifications pop up.
- Close tabs and windows you don't want on camera.
- Browser full size, zoom reset with **⌘ Cmd + 0**.
- **Don't open the account menu** (top right in Fabric): it shows your company email.
- Open only the **ClaimSphere Analytics** workspace: the left bar also lists company workspaces (e.g. `pnc-dev-…`),
  so keep that bar collapsed or out of the recorded area.

**Video**
1. Press **⌘ Cmd + ⇧ Shift + 5**. A toolbar appears at the bottom.
2. Pick **Record Selected Portion** and drag a box around the browser (cleaner), or **Record Entire Screen**.
3. **Options** → **Save to**: Desktop or Movies. **Microphone**: *MacBook Microphone* to talk, *None* for silent.
4. Click **Record**, and go through the steps calmly.
5. Stop: the **⏹ button** in the top menu bar, or **⌘ Cmd + Ctrl + Esc**.
6. The video is saved as `.mov`. To make it smaller: open it in **QuickTime Player** → **File → Export As → 1080p**.

**Screenshots**

| What | Keys |
|---|---|
| Part of the screen | **⌘ Cmd + ⇧ Shift + 4**, then drag |
| One window | **⌘ Cmd + ⇧ Shift + 4**, then **Space**, then click the window |

Screenshots go to the Desktop as `.png`.

**Tips:** several short videos (1–4 minutes each) instead of one long one, so a mistake means redoing only one. Make a
10-second practice recording first to check the area and the sound.

## 2. What to record

Open https://app.fabric.microsoft.com (sign in yourself) → workspace **ClaimSphere Analytics**.

| # | Video | What to show | Length |
|---|---|---|---|
| 1 | **ClaimSphere Dashboards** (Power BI report) | Pages in order: Business performance → Claims operations → Customers → Loss run → Loss detail → Claim detail → Loss ratio drivers. On 1–2 pages change a filter (year or product) to show it's interactive. | 3–4 min |
| 2 | **Live stream**: Real-Time Dashboard *ClaimSphere_Live* | The tiles changing as new claims arrive (they refresh every 30 seconds) | 1–2 min |
| 3 | **Power BI Live page**: report *ClaimSphere Live* | The dark "control room" page; click **Refresh** once to show the new numbers | 1 min |
| 4 | *(optional)* **How the data gets there** | The workspace list: lakehouses `lh_bronze` / `lh_silver` / `lh_gold`, the notebooks, the pipelines `pl_every_2_hours` and `pl_nightly` with their schedule | 1 min |

**Screenshots:** one of each dashboard page, the live dashboard and the Live page (they'll also go in the README).

**Order:** video 1 first (nothing needs to run). Then videos 2 and 3 together, in one live session (section 3).

## 3. Making the live part move (videos 2 and 3)

Nothing streams on its own: live data appears only while claims are being created. The **live generator** files new
claims and moves them along (review → approved → paid), about 10 a minute.

In the VS Code terminal, from the `ClaimSphere` folder:

1. **Start the backend** (it sends the events to Fabric every 5 seconds) and leave it running:
   ```bash
   cd backend/ClaimSphere.Api && dotnet run
   ```
2. **In a second terminal**, point the generator at the database without showing the connection string, then start
   it for 15 minutes:
   ```bash
   export DATAGEN_CONNECTION="$(dotnet user-secrets list --project backend/ClaimSphere.Api | sed -n 's/^ConnectionStrings:DefaultConnection = //p')"
   dotnet run --project tools/ClaimSphere.DataGen -- live --per-minute 10 --minutes 15 --azure
   ```
3. Wait **1–2 minutes** for the first claims to reach Fabric.
4. Open **ClaimSphere_Live**, start recording (video 2).
5. Open **ClaimSphere Live**, click **Refresh** (or wait 5 minutes), record (video 3).
6. When done: **Ctrl + C** in both terminals.

**If the live dashboard doesn't move:** open Eventstream **es_live**. If the destination box shows ⚠️ / a red dot,
click **Activate all** → **Last stopped time** (see [FABRIC-SETUP.md](FABRIC-SETUP.md) §6).

The claims made during recording stay in the database as a live session (like run 2), so the dashboards keep them.

## 4. Afterwards

- Keep the videos and screenshots somewhere safe outside the repo (they're large), e.g. OneDrive or Google Drive.
- Pick 6–8 screenshots for the README (they go in `docs/images/` during the final documents step).
