# fabric/

Everything ClaimSphere puts into Microsoft Fabric: the batch copy (bronze → silver → gold, model, dashboards) and the
live stream. Portal steps: [docs/FABRIC-SETUP.md](../docs/FABRIC-SETUP.md).

| File | What it does | Run by, where |
|---|---|---|
| `sql/01-fabric-views.sql` | Schema `fabric`: one view per table, only the allowed columns | Database owner; practice copy first, then Azure. Re-runnable |
| `sql/02-fabric-reader.sql` | User `fabric_reader`: reads the `fabric` views, nothing else | Database owner, after 01. Type the password when you run it; don't save it |
| `sql/03-privacy-check.sql` | Every line should say PASS: views readable, tables refused, no personal columns | Signed in **as `fabric_reader`** |
| `sql/04-source-totals.sql` | Rows per view, money totals, claims by status: what Fabric should end up with | `fabric_reader` (or the owner) |
| `notebooks/nb_bronze_load.Notebook` | Copies the views into `lh_bronze`: `check` (sign in, count), `changes` (every 2 hours), `full` (nightly) | Fabric workspace "ClaimSphere Analytics"; imported with `fab import "ClaimSphere Analytics.Workspace/nb_bronze_load.Notebook" -i fabric/notebooks/nb_bronze_load.Notebook --format .py -f` |
| `notebooks/nb_silver.Notebook` | `lh_bronze` → `lh_silver`: latest rows, names, New Jersey dates, merged customers, `dq_issues` | Same workspace, after `nb_bronze_load` |
| `notebooks/nb_gold.Notebook` | `lh_silver` → `lh_gold`: the star schema for Power BI | After `nb_silver` |
| `notebooks/nb_checks.Notebook` | Rows and money agree in bronze, silver and gold; results in `lh_gold.etl_checks` | After `nb_gold` |
| `notebooks/nb_refresh_model.Notebook` | Refreshes (frames) "ClaimSphere Model" so the dashboards move to the checked gold; fails if the refresh fails | After `nb_checks`; the model's own automatic refresh is off |
| `pipelines/pl_every_2_hours.DataPipeline` | `nb_bronze_load` (changes) → `nb_silver` → `nb_gold` → `nb_checks` → `nb_refresh_model`; each step only if the last succeeded | Scheduled every 2 hours at odd hours (01, 03 … 23 h), New Jersey time |
| `pipelines/pl_nightly.DataPipeline` | The same with `nb_bronze_load` (full) | Scheduled daily 02 h, New Jersey time |
| `semantic-model/ClaimSphere Model.SemanticModel` | Direct Lake model on `lh_gold` (TMDL): tables, relationships, `dim_date` as the date table; measures, targets and the Comparison calculation group | `fab import "ClaimSphere Analytics.Workspace/ClaimSphere Model.SemanticModel" -i "fabric/semantic-model/ClaimSphere Model.SemanticModel" -f`, then a refresh |
| `report/build_report.py` | Writes the report "ClaimSphere Dashboards" (`report/ClaimSphere Dashboards.Report`): Business performance, Claims operations, Customers, Loss run with Loss detail and Claim detail, Loss ratio drivers | `python3 fabric/report/build_report.py`, then `fab import "ClaimSphere Analytics.Workspace/ClaimSphere Dashboards.Report" -i "fabric/report/ClaimSphere Dashboards.Report" -f` |

Order: 01 → 02 → 03 → 04. After a migration that changes a table a view reads, run 01 again, then 03.

The notebook signs in through the Fabric connection "ClaimSphere Azure SQL" (owner login, decision 9.14), bound to the
notebook in its Connections pane; `connection_id` is the binding's ID (Copy ID there). Fabric signs in with the owner
login, so `02`/`03` aren't used for now; they switch Fabric to the read-only `fabric_reader` later.

Schedules live in Fabric (Pipeline → Schedule), not in these files.

**In a new workspace, change these IDs** (they point at today's workspace "ClaimSphere Analytics"). Create the items
in this order, because each one needs the IDs of the ones before it:

| File | What to put in |
|---|---|
| `notebooks/nb_bronze_load.Notebook/notebook-content.py` | `SERVER`: your Azure SQL server (`<your-server>.database.windows.net`); `connection_id`: the connection binding's ID (Copy ID in the notebook's Connections pane) |
| `pipelines/*/pipeline-content.json` | The five notebooks' IDs and the workspace ID |
| `semantic-model/ClaimSphere Model.SemanticModel/definition/expressions.tmdl` | Workspace and `lh_gold` IDs (OneLake address) |
| `report/build_report.py` (`MODEL_ID`) | ClaimSphere Model's ID; then run the script, which rewrites the report's `definition.pbir` |
| `semantic-model/ClaimSphere Live Model.SemanticModel/definition/tables/*.tmdl` | The Eventhouse query address in `AzureDataExplorer.Contents(…)` (6 tables) |
| `report/build_live_report.py` | Run it with ClaimSphere Live Model's ID |
| `eventstream/es_live.json` | `workspaceId` and `itemId` (the `eh_live` KQL database) |
| `eventhouse/ClaimSphere_Live.dashboard.json` | `dataSources`: `clusterUri` and the KQL database ID (`databaseArtifactId`, `database`) |
