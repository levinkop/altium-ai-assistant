# BOM review and cleanup

description: Validate the bill of materials, group parts, fix missing data and export.

## When to use
The user asks to check/review/export the BOM, prepare purchasing data.

## Steps
1. `bom_validate` — collects components from all sheets and lists issues
   (missing footprint, missing comment/value, duplicate designators).
2. `bom_extract(grouped=true)` — grouped BOM with quantities and designator lists.
3. For review/export report findings without design edits. If repair is requested,
   fix issues one by one within that scope:
   - missing value: `sch_set_comment(designator, value)` (ask the user when the value is not derivable);
   - missing footprint: `sch_set_footprint(designator, footprintName, libraryPath, sheet)`
     after confirming the package; verify the current PCBLIB model in `sch_get_component`;
   - duplicate designators: rename via `sch_set_designator(old, new)` — confirm with the user first.
4. Enrich from a component database when available:
   `cmp_db_query(dblib, table, "Value LIKE '10k%'")` to find MPNs, then
   `sch_set_parameter(designator, "MPN", ...)`.
5. Export: `bom_export("csv", path)` (or json). Report the file path.
6. Re-run `bom_validate` — expect zero issues; report what remains.

## Rules
- Never guess values, footprints or MPNs — verify or ask.
- Keep the user's designator naming scheme when renaming.
