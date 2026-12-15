# Fabric setup — portal steps

How to build ClaimSphere's Microsoft Fabric side from the files in `fabric/`, in a new or existing workspace. What each
file does: [fabric/README.md](../fabric/README.md).

> **Sign-in.** Sign in with the account that owns the workspace: in a browser at https://app.fabric.microsoft.com, and
> for the command line with a device code (you open the link and type the code yourself), then hand that sign-in to
> `fab`:
> ```bash
> az login --use-device-code --tenant <your-tenant> --allow-no-subscriptions
> fab auth login --azure-cli
> ```
> A plain `fab auth login` opens the browser, which may silently reuse another account's session if you have more than
> one Microsoft account.

## Today's setup (for reference)

| Item | Name |
|---|---|
| Capacity | A Fabric trial capacity (a paid F capacity works the same way) |
| Workspace | ClaimSphere Analytics (`2c1eb165-765a-4ce4-a86b-03e41e9aa014`) |
| Lakehouses | `lh_bronze`, `lh_silver`, `lh_gold` (no schemas) |
| Connection | ClaimSphere Azure SQL → `<your-server>.database.windows.net` / `ClaimSphere-Fabrics` |
| Notebooks | `nb_bronze_load`, `nb_silver`, `nb_gold`, `nb_checks`, `nb_refresh_model` |
| Pipelines | `pl_every_2_hours` (odd hours from 1:00 AM), `pl_nightly` (daily 2:00 AM), both Eastern |
| Model and report | ClaimSphere Model (Direct Lake on `lh_gold`), ClaimSphere Dashboards |
| Live | Eventhouse `eh_live` with table `claim_events`, Eventstream `es_live` (destination `live_events`), Real-Time Dashboard `ClaimSphere_Live`, ClaimSphere Live Model + ClaimSphere Live report |

## 0. Before you start (Azure SQL side, once)

Run in order against the database, as its owner (practice copy first, then Azure; see `fabric/README.md`):

1. `fabric/sql/01-fabric-views.sql`: the `fabric` schema, 20 views with only the allowed columns.
2. `fabric/sql/04-source-totals.sql`: note the row counts and money totals. Fabric must end up with the same numbers.

(`02` and `03` create and check the read-only `fabric_reader` user. Not used today: Fabric signs in with the owner
login.)

Azure SQL's firewall must let Fabric in (Azure SQL → Networking → "Allow Azure services and resources to access this
server").

## 1. Workspace and Lakehouses (9c)

1. **Workspaces → New workspace** → "ClaimSphere Analytics" → Advanced → license mode **Trial** (or the capacity you
   use) → Apply.
2. In the workspace: **New item → Lakehouse** three times: `lh_bronze`, `lh_silver`, `lh_gold`. Leave "Lakehouse
   schemas" off.

## 2. Connection to Azure SQL (9c)

1. **Settings (gear) → Manage connections and gateways → New → Cloud.**
2. Name **ClaimSphere Azure SQL**, type **SQL Server**, server `<your-server>.database.windows.net`, database
   `ClaimSphere-Fabrics`, authentication **Basic** with the owner login. Type the password yourself; never paste it
   into a chat or a file.
3. Tick **"Allow Code-First Artifacts like Notebooks to access this connection"**. This can only be set when the
   connection is created.

## 3. Notebooks (9c–9d)

1. Import each notebook from `fabric/notebooks/` (workspace → **Import → Notebook → From this computer**, the
   `notebook-content.py` file), keeping the names: `nb_bronze_load`, `nb_silver`, `nb_gold`, `nb_checks`,
   `nb_refresh_model`. Or with the Fabric CLI (the files are `.py`, so `--format .py` is needed):
   ```bash
   fab import "ClaimSphere Analytics.Workspace/nb_silver.Notebook" -i fabric/notebooks/nb_silver.Notebook --format .py -f
   ```
   The notebooks find their Lakehouses by name in their own workspace, so attaching them is optional.
2. Attach each to its Lakehouse when it opens: `nb_bronze_load` → `lh_bronze`; `nb_silver` → `lh_silver`;
   `nb_gold`, `nb_checks` and `nb_refresh_model` → `lh_gold`.
3. **Bind the connection to `nb_bronze_load`:** open it → **Connections** pane → Global permissions → the "ClaimSphere
   Azure SQL" row → … → **Connect**. Then **Current Notebook → … → Copy ID** and put that ID in the notebook's
   `connection_id`. It's the **binding's** ID, not the connection's own, and it changes if you disconnect and connect
   again.
4. Run `nb_bronze_load` with mode `check`: it signs in and counts each view, copying nothing.
5. Run it with mode `full` (the first copy), then `nb_silver`, `nb_gold`, `nb_checks`. `nb_checks` should report every
   check passed. Bronze's counts and totals should equal step 0.2. Failures are written to `lh_bronze` Files/etl_errors.

## 4. Pipelines and schedules (9d)

1. Import `fabric/pipelines/pl_every_2_hours.DataPipeline` and `pl_nightly.DataPipeline`. In a **new** workspace, first
   replace the notebook IDs in each `pipeline-content.json` with the new notebooks' IDs (open the notebook; the ID is in
   the web address).
2. Schedules are set in Fabric, not in the files: Pipeline → **Schedule → Add schedule**, type **Fixed**, time zone
   **Eastern**, end date left at its default:
   - `pl_every_2_hours`: Repeat **Hourly**, every **2** hours, starting **1:00 AM** (so it runs at odd hours and never
     at the same time as the nightly run)
   - `pl_nightly`: Repeat **Daily**, **2:00 AM** (check it isn't left on Hourly)
3. Run `pl_every_2_hours` once by hand; every step should succeed.

## 5. Semantic model and report (9e)

1. In `fabric/semantic-model/ClaimSphere Model.SemanticModel/…/expressions.tmdl`, put the new workspace's and
   `lh_gold`'s IDs (OneLake address) when using a new workspace.
2. Import the model folder (Power BI Desktop with "Power BI Project" files, or the Fabric CLI if you choose to sign it
   in yourself), then **Refresh** it once. Its own automatic refresh stays **off**: `nb_refresh_model` refreshes it
   after the checks pass.
3. Build the report files with `python3 fabric/report/build_report.py`, then import
   `fabric/report/ClaimSphere Dashboards.Report` the same way. Its four pages are Business performance, Claims
   operations, Customers and Loss run.

## 6. Live stream (stage 10)

1. **Eventhouse:** New item → **Eventhouse** → `eh_live` (its KQL database `eh_live` is created with it). Open the
   database → **Query** → paste and run `fabric/eventhouse/claim_events.kql`. Create the table **before** the first
   event, or the Eventstream guesses the column types. `amount` is **`real`**: an Eventstream "processed ingestion"
   destination can't write a KQL `decimal`, and every event with an amount would be dropped.
2. **Eventstream:** New item → **Eventstream** → `es_live` → Add source → **Custom endpoint** named `claimsphere-app`
   → Add destination → **Eventhouse**, "Event processing before ingestion", name `live_events`, workspace ClaimSphere
   Analytics, database `eh_live`, table `claim_events`, input format JSON → **Publish**. Or import
   `fabric/eventstream/es_live.json` with `fab import` (as `eventstream.json` in an `es_live.Eventstream` folder with a
   `.platform`); first change its `workspaceId` and `itemId` (the KQL database) to the new ones. The file lists the
   destination's column types (`inputSchemas`): keep `amount` (Float) and `moneyType` in it. The editor builds that list
   from its data preview, so if the preview only shows status changes it leaves them out.
3. **Connection string for the app:** select the `claimsphere-app` source → **Keys** → protocol **Event Hub** → copy
   the connection string. Store it yourself, without pasting it into any chat:
   ```bash
   cd backend/ClaimSphere.Api
   dotnet user-secrets set "Streaming:ConnectionString" "<connection string>"
   dotnet user-secrets set "Streaming:Enabled" "true"
   ```
   Restart the backend. Events now go out every 5 seconds (`Streaming:SendEverySeconds`).
4. **Real-Time Dashboard:** in the `eh_live` database's query window, run the three SETUP commands at the top of
   `fabric/eventhouse/live-dashboard.kql`. Then New item → **Real-Time Dashboard** → "ClaimSphere_Live" →
   **Manage → Replace with file** → `fabric/eventhouse/ClaimSphere_Live.dashboard.json` (the 3 filters and 15 tiles,
   laid out as the approved Live mockup) → save. In a **new** workspace, first change the file's `dataSources`
   (`clusterUri`, `databaseArtifactId`, `database`) to the new `eh_live`, or add the data source by hand and download
   the file once to copy them from. Auto refresh: Manage → Refresh settings (30 seconds is the minimum).
5. **Check:** file a claim in the app; it appears on the dashboard within a minute.

With `fab import`, the dashboard file goes in as `RealTimeDashboard.json` in a `ClaimSphere_Live.KQLDashboard` folder.
For demos, `datagen live --per-minute 10 --minutes 10 --azure` keeps the board moving; each session is a generator run
that `datagen remove --run <n>` takes out again.

**If events don't reach the table:** open `es_live` → the destination box → **Runtime logs** and **Data insights**.
`OutputDataConversionError.TypeConversionError` means a column type doesn't fit (see step 1 for `amount`). **If the
destination box shows ⚠️ and a red dot**, it has been switched off: click **Activate all** → **Last stopped time**. To
deliver events again from an earlier moment (the Eventstream keeps them about a day): destination → Deactivate →
Activate → **Custom time**. The live functions keep one copy of each event, so a repeat does no harm.

To stop the stream: set `Streaming:Enabled` to `false` and restart the backend. Unsent events stay in `OutboxEvents`
and go out when it's switched on again.

## 7. Power BI Live page (stage 10e)

The same live data as the Real-Time Dashboard, in the Live mockup's dark "control room" look, as a Power BI report.

1. **Functions:** in the `eh_live` query window, run each `.create-or-alter function` in
   `fabric/eventhouse/live-powerbi.kql` (after the three in `live-dashboard.kql`). They do the New Jersey time and
   "latest status" work, so Power BI only counts.
2. **Model and report** (the Mac has no Power BI Desktop, so they're uploaded with the Fabric CLI; sign it in yourself
   with `fab auth login`):
   ```bash
   fab import "ClaimSphere Analytics.Workspace/ClaimSphere Live Model.SemanticModel" -i "fabric/semantic-model/ClaimSphere Live Model.SemanticModel" -f
   fab get "ClaimSphere Analytics.Workspace/ClaimSphere Live Model.SemanticModel" -q id
   python3 fabric/report/build_live_report.py <that id>
   fab import "ClaimSphere Analytics.Workspace/ClaimSphere Live.Report" -i "fabric/report/ClaimSphere Live.Report" -f
   ```
   In a new workspace, change the cluster address in the model's tables (`AzureDataExplorer.Contents(…)`) first.
3. **Data sign-in:** workspace → ⋯ next to **ClaimSphere Live Model** → Settings → **Data source credentials** →
   Edit credentials → OAuth2, Organizational → Sign in.
4. **Refresh:** the capacity decides how often a page may refresh. The page is set to Auto page refresh · 5 minutes
   (the default minimum on a capacity you don't administer), and the **Refresh** button updates it at once. The
   Real-Time Dashboard
   (30 seconds) stays the "watch it live" view. On a capacity you administer: ⚙️ → Admin portal → Capacity settings →
   the capacity → Power BI workloads → Automatic page refresh → minimum 5 seconds (check "Workspaces assigned to this
   capacity" first). Change detection can't be set up in the web editor (Desktop only).

## After the trial

Every Fabric item is rebuilt from the files in `fabric/` with the steps above, so a new trial or a paid capacity
starts from this page. Record the dashboards before a trial ends ([DEMO-RECORDING.md](DEMO-RECORDING.md)). In a new
workspace, the IDs to change are listed in [fabric/README.md](../fabric/README.md). When the trial has
ended, switch the app's stream off (`Streaming:Enabled` → `false` in user-secrets, then restart the
backend), so it stops trying to send to an Eventstream that's gone. Microsoft keeps the workspace's data for 7 days
after the trial; after that it's deleted.
