# Fabric notebook source

# METADATA ********************

# META {
# META   "kernel_info": {
# META     "name": "synapse_pyspark"
# META   },
# META   "dependencies": {}
# META }

# MARKDOWN ********************

# # nb_refresh_model: the dashboards move to the new gold
#
# Stage 9e (docs/STAGE9-FABRIC-PLAN.md). Runs last in both pipelines, only after `nb_checks` passed. Refreshes
# (frames) the Direct Lake model "ClaimSphere Model", so it points at the gold tables just checked. The model's own
# automatic refresh is off, so a failed run leaves the dashboards on the last checked data. Waits for the refresh and
# fails if it fails (the pipeline run shows red).

# CELL ********************

import json
import time

import sempy.fabric as fabric

MODEL = "ClaimSphere Model"
WAIT_SECONDS, POLL_SECONDS = 600, 10

workspace = notebookutils.runtime.context["currentWorkspaceId"]
request_id = fabric.refresh_dataset(MODEL, workspace=workspace, refresh_type="full")

waited = 0
while True:
    details = fabric.get_refresh_execution_details(MODEL, request_id, workspace=workspace)
    if details.status not in ("Unknown", "NotStarted", "InProgress"):
        break
    if waited >= WAIT_SECONDS:
        raise TimeoutError(f"nb_refresh_model: '{MODEL}' still refreshing after {WAIT_SECONDS} s (request {request_id})")
    time.sleep(POLL_SECONDS)
    waited += POLL_SECONDS

summary = {"model": MODEL, "request": request_id, "status": details.status,
           "start": str(details.start_time), "end": str(details.end_time)}
print(summary)
if details.status != "Completed":
    raise RuntimeError(f"nb_refresh_model: refresh of '{MODEL}' ended {details.status}: {details.messages}")
notebookutils.notebook.exit(json.dumps(summary))

# METADATA ********************

# META {
# META   "language": "python",
# META   "language_group": "synapse_pyspark"
# META }
