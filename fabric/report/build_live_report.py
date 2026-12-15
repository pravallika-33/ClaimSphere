"""Writes the "ClaimSphere Live" Power BI report (PBIR files) for `fab import`.

Stage 10e. Run from the repo root:  python3 fabric/report/build_live_report.py <semantic model id>
Output: fabric/report/ClaimSphere Live.Report/ (replaced whole each run). One page in the approved Live mockup's look
(design canvas "ClaimSphere Fabric Dashboards", Live.dc.html, 6 Nov 2026): dark "control room" colours, a header with
the stream's health, three filters, three columns that follow a claim's journey (1 Coming in, 2 Being decided,
3 Money out) and the latest events. Every number comes from "ClaimSphere Live Model" (DirectQuery on eh_live).
The page refreshes itself: Format → Page refresh (set in Fabric; the capacity decides how often is allowed).
"""
import json
import shutil
import sys
from pathlib import Path

from build_report import SCHEMA, Page, bare, column, filter_on, literal, measure, props, solid, text_box, titled, value_card

HERE = Path(__file__).parent
OUT = HERE / "ClaimSphere Live.Report"
THEME_FILE = "ClaimSphereLiveTheme.json"

# The mockup's colours.
PAGE_BG, PANEL, BORDER = "#1e1e2f", "#27293d", "#383a55"
TEXT, MUTED = "#f4f4f9", "#a9abc6"
PINK, TEAL, BLUE, ORANGE = "#fd5d93", "#00d6b4", "#1d8cf8", "#ff8d72"

THEME = {
    "name": "ClaimSphere Live",
    "dataColors": [TEAL, ORANGE, BLUE, PINK, "#a9d6ff", MUTED],
    "background": PAGE_BG, "foreground": TEXT, "tableAccent": BLUE, "good": TEAL, "bad": ORANGE, "neutral": MUTED,
    "textClasses": {
        "label": {"fontFace": "Segoe UI, wf_segoe-ui_normal, helvetica, arial, sans-serif", "color": MUTED, "fontSize": 9},
        "title": {"fontFace": "Segoe UI Semibold, wf_segoe-ui_semibold, helvetica, arial, sans-serif", "color": MUTED, "fontSize": 10},
        "header": {"fontFace": "Segoe UI Semibold, wf_segoe-ui_semibold, helvetica, arial, sans-serif", "color": TEXT, "fontSize": 12},
        "callout": {"fontFace": "Segoe UI Semibold, wf_segoe-ui_semibold, helvetica, arial, sans-serif", "color": TEXT, "fontSize": 24},
    },
    "visualStyles": {
        "*": {"*": {
            "background": [{"show": False}],
            "border": [{"show": False}],
            "dropShadow": [{"show": False}],
            "padding": [{"top": 6, "bottom": 6, "left": 8, "right": 8}],
            "title": [{"show": True, "fontColor": {"solid": {"color": MUTED}}, "fontSize": 10, "bold": False,
                       "fontFamily": "Segoe UI Semibold, wf_segoe-ui_semibold, helvetica, arial, sans-serif"}],
            "visualHeader": [{"show": True}],
        }},
        "page": {"*": {"background": [{"color": {"solid": {"color": PAGE_BG}}, "transparency": 0}],
                       "outspace": [{"color": {"solid": {"color": PAGE_BG}}, "transparency": 0}]}},
        "tableEx": {"*": {
            "columnHeaders": [{"fontColor": {"solid": {"color": MUTED}}, "backColor": {"solid": {"color": PANEL}}}],
            "values": [{"fontColorPrimary": {"solid": {"color": TEXT}}, "backColorPrimary": {"solid": {"color": PANEL}},
                        "fontColorSecondary": {"solid": {"color": TEXT}}, "backColorSecondary": {"solid": {"color": "#2c2e45"}}}],
            "grid": [{"gridHorizontalColor": {"solid": {"color": BORDER}}, "outlineColor": {"solid": {"color": BORDER}}}],
        }},
    },
}


def panel(page, name, x, y, w, h, accent=None):
    """A column's dark panel, with the mockup's coloured line along the top."""
    page.add(name, "textbox", x, y, w, h,
             container={"background": props(show=True, color=solid(PANEL), transparency=0.0),
                        "border": props(show=True, color=solid(BORDER), radius=8.0), "title": props(show=False)},
             objects={"general": [{"properties": {"paragraphs": [{"textRuns": [{"value": " "}]}]}}]})
    if accent:
        text_box(page, f"{name}_accent", x + 2, y, w - 4, 4, " ", fill=accent)


def kpi(page, name, x, y, w, label, value, note, color=TEXT):
    """The mockup's stat: a label, the number, and a grey line under it (vs yesterday, or a caption)."""
    value_card(page, f"{name}_value", x, y, w, 88, value, size=24, color=color, title=label)
    value_card(page, f"{name}_note", x + 4, y + 84, w - 8, 24, note, size=9, color=MUTED)


def axes(accent, legend=False):
    objects = {"dataPoint": [{"properties": {"fill": solid(accent)}}],
               "labels": props(show=False),
               "legend": props(show=legend, position="Top", labelColor=solid(MUTED)),
               "categoryAxis": props(showAxisTitle=False, labelColor=solid(MUTED)),
               "valueAxis": props(showAxisTitle=False, labelColor=solid(MUTED), gridlineColor=solid(BORDER))}
    return objects


def slicer(page, name, x, y, w, field, title):
    page.add(name, "slicer", x, y, w, 54, query={"Values": [field]},
             objects={"data": props(mode="Dropdown"), "selection": props(singleSelect=False, selectAllCheckboxEnabled=True),
                      "header": props(show=True, text=title, fontColor=solid(MUTED), textSize=9.0),
                      "items": props(fontColor=solid(TEXT), background=solid(PANEL), textSize=10.0)},
             container={"title": props(show=False), "padding": props(top=2.0, bottom=2.0, left=8.0, right=8.0)})


def live_page():
    page = Page("live", "Live")
    E, C, O, P, S = "Events", "Claims", "OpenByHour", "PaidRunning", "Stream"

    # Header: mark, title and date; the stream's health on the right.
    text_box(page, "hdr_mark", 20, 16, 52, 52, "\nCS", size=14, bold=True, color="#FFFFFF", fill=PINK, align="center")
    text_box(page, "hdr_title", 86, 12, 400, 34, "Live", size=18, bold=True, color=TEXT)
    value_card(page, "hdr_date", 86, 42, 520, 26, measure(S, "Date line"), size=9, color=MUTED)
    value_card(page, "hdr_stream", 980, 16, 600, 28, measure(S, "Stream text"), size=11, color=measure(S, "Stream color"))
    value_card(page, "hdr_updated", 980, 44, 600, 22, measure(S, "Updated text"), size=9, color=MUTED)

    # Filters: they work on every visual through the Segments table.
    slicer(page, "f_family", 20, 80, 200, column("Segments", "family"), "Family")
    slicer(page, "f_product", 230, 80, 300, column("Segments", "product"), "Product")
    slicer(page, "f_state", 540, 80, 160, column("Segments", "state"), "State")
    text_box(page, "legend", 720, 90, 860, 40,
             "A claim's journey, left to right · numbers only, no names · \"today\" is New Jersey time · "
             "the page refreshes itself", size=9, color=MUTED)

    y, h, w = 146, 520, 513
    columns = [(20, PINK, "1   Coming in"), (543, TEAL, "2   Being decided"), (1066, BLUE, "3   Money out")]
    for i, (x, accent, heading) in enumerate(columns, start=1):
        panel(page, f"col{i}", x, y, w, h, accent)
        text_box(page, f"col{i}_title", x + 14, y + 10, w - 28, 30, heading, size=13, bold=True, color=TEXT)

    # 1 Coming in
    x = 20
    kpi(page, "k_reported", x + 14, y + 46, 236, "Reported today", measure(E, "Reported today"), measure(E, "Reported vs yesterday"))
    kpi(page, "k_lasthour", x + 262, y + 46, 236, "In the last hour", measure(E, "Reported last hour"), measure(E, "Reported last hour note"))
    page.add("claims_per_hour", "clusteredColumnChart", x + 14, y + 170, w - 28, 166,
             query={"Category": [column(E, "hourLabel")], "Y": [measure(E, "Claims reported")]},
             sort=(column(E, "hourLabel"), "Ascending"), container=titled("Claims reported per hour"), objects=axes(PINK))
    page.add("claims_by_product", "clusteredBarChart", x + 14, y + 344, w - 28, 166,
             query={"Category": [column("Segments", "product")], "Y": [measure(E, "Claims reported")]},
             sort=(measure(E, "Claims reported"), "Descending"), container=titled("Claims by product · today"), objects=axes(PINK))

    # 2 Being decided
    x = 543
    kpi(page, "k_decided", x + 14, y + 46, 236, "Decided today", measure(E, "Decided today"), measure(E, "Decided vs yesterday"))
    kpi(page, "k_open", x + 262, y + 46, 236, "Open claims now", measure(C, "Open now"), measure(E, "Open today note"))
    page.add("open_through_day", "areaChart", x + 14, y + 170, w - 28, 166,
             query={"Category": [column(O, "hourNJ")], "Y": [measure(O, "Open at hour")]},
             container=titled("Open claims through the day"), objects=axes(TEAL))
    page.add("decisions_today", "donutChart", x + 14, y + 344, w - 28, 166,
             query={"Category": [column(E, "status")], "Y": [measure(E, "Decisions")]},
             container=titled("Decisions today", subtitle=measure(E, "Approved share note")),
             objects={"legend": props(show=True, position="Right", labelColor=solid(TEXT)),
                      "labels": props(show=True, color=solid(TEXT), labelStyle="Data value, percent of total")})

    # 3 Money out
    x = 1066
    third = 158
    kpi(page, "k_paid", x + 14, y + 46, third, "Paid today", measure(E, "Paid today"), measure(E, "Paid vs yesterday"))
    kpi(page, "k_closed", x + 14 + third + 6, y + 46, third, "Closed today", measure(E, "Closed today"), measure(E, "Closed vs yesterday"))
    kpi(page, "k_paidhour", x + 14 + 2 * (third + 6), y + 46, third, "Paid in the last hour", measure(E, "Paid last hour"),
        measure(E, "Payments last hour note"))
    page.add("paid_running", "areaChart", x + 14, y + 170, w - 28, 166,
             query={"Category": [column(P, "slotNJ")], "Y": [measure(P, "Paid to date")]},
             container=titled("Paid today · running total"), objects=axes(BLUE))
    combo = axes(BLUE, legend=True)
    combo["dataPoint"] = [{"properties": {"fill": solid(BLUE)}, "selector": {"metadata": "Events.Paid per 5 minutes"}},
                          {"properties": {"fill": solid(ORANGE)}, "selector": {"metadata": "Events.Usual pace line"}}]
    page.add("payments_last_hour", "lineClusteredColumnComboChart", x + 14, y + 344, w - 28, 166,
             query={"Category": [column(E, "slot5NJ")], "Y": [measure(E, "Paid per 5 minutes")],
                    "Y2": [measure(E, "Usual pace line")]},
             container=titled("Payments in the last hour · per 5 minutes, against the usual pace"), objects=combo)

    # Latest events: today's, newest first.
    page.add("latest_events", "tableEx", 20, 676, 1560, 208,
             query={"Values": [(column(E, "timeLabel"), "Time"), (column(E, "eventLabel"), "Event"),
                               (column(E, "number"), "Number"), (column(E, "product"), "Product"),
                               (column(E, "state"), "State"), (column(E, "status"), "Status"), (column(E, "amount"), "Amount")]},
             sort=(column(E, "timeLabel"), "Descending"),
             container=titled("Latest events · today, newest first · numbers only, no names"),
             filters=[filter_on("today_only", E, "isToday", [True])])
    return page


def write(path, data):
    file = OUT / path
    file.parent.mkdir(parents=True, exist_ok=True)
    file.write_text(json.dumps(data, indent=2, ensure_ascii=False) + "\n")


def build(model_id):
    if OUT.exists():
        shutil.rmtree(OUT)
    (HERE / "theme-live.json").write_text(json.dumps(THEME, indent=2) + "\n")
    write(".platform", {
        "$schema": "https://developer.microsoft.com/json-schemas/fabric/gitIntegration/platformProperties/2.0.0/schema.json",
        "metadata": {"type": "Report", "displayName": "ClaimSphere Live", "description": "Stage 10e: the Live page"},
        "config": {"version": "2.0", "logicalId": "00000000-0000-0000-0000-000000000000"}})
    write("definition.pbir", {
        "$schema": "https://developer.microsoft.com/json-schemas/fabric/item/report/definitionProperties/2.0.0/schema.json",
        "version": "4.0", "datasetReference": {"byConnection": {"connectionString": f"semanticmodelid={model_id}"}}})
    write(f"StaticResources/RegisteredResources/{THEME_FILE}", THEME)
    imported = {"visual": "2.5.0", "report": "3.1.0", "page": "2.3.0"}
    write("definition/version.json", {"$schema": f"{SCHEMA}/versionMetadata/1.0.0/schema.json", "version": "2.0.0"})
    write("definition/report.json", {
        "$schema": f"{SCHEMA}/report/3.1.0/schema.json",
        "themeCollection": {"baseTheme": {"name": "CY25SU12", "type": "SharedResources", "reportVersionAtImport": imported},
                            "customTheme": {"name": THEME_FILE, "type": "RegisteredResources", "reportVersionAtImport": imported}},
        "resourcePackages": [
            {"name": "SharedResources", "type": "SharedResources",
             "items": [{"name": "CY25SU12", "path": "BaseThemes/CY25SU12.json", "type": "BaseTheme"}]},
            {"name": "RegisteredResources", "type": "RegisteredResources",
             "items": [{"name": THEME_FILE, "path": THEME_FILE, "type": "CustomTheme"}]}],
        "settings": {"useStylableVisualContainerHeader": True, "defaultFilterActionIsDataFilter": True,
                     "defaultDrillFilterOtherVisuals": True, "allowChangeFilterTypes": True, "useEnhancedTooltips": True}})
    page = live_page()
    write("definition/pages/pages.json", {"$schema": f"{SCHEMA}/pagesMetadata/1.0.0/schema.json",
                                          "pageOrder": [page.name], "activePageName": page.name})
    write(f"definition/pages/{page.name}/page.json",
          {"$schema": f"{SCHEMA}/page/2.0.0/schema.json", "name": page.name, "displayName": page.title,
           "displayOption": "FitToPage", "height": page.height, "width": page.width})
    for visual in page.visuals:
        write(f"definition/pages/{page.name}/visuals/{visual['name']}/visual.json", visual)
    print(f"{OUT.name}: 1 page, {len(page.visuals)} visuals, model {model_id}")


if __name__ == "__main__":
    if len(sys.argv) != 2:
        sys.exit("Give the id of \"ClaimSphere Live Model\" in the workspace (after importing it): "
                 "python3 fabric/report/build_live_report.py <model id>")
    build(sys.argv[1])
