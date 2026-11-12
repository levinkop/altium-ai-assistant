# BOM enrichment and purchasing data

description: Enrich the bill of materials with real purchasing data: find MPNs from distributors, verify availability, fill missing values/footprints, apply the data back to the schematic, export. Use when the user asks to "prepare for purchasing" or wants real part numbers.

topics: bom, enrich, purchasing, mouser, digikey, distributor, mpn, availability, price

requires: review-bom

## When to use
The user wants a purchasing-ready BOM with real MPNs/availability, or the BOM has missing values/footprints that web research can fill.

## Steps
1. Baseline: `bom_validate` + `bom_extract(grouped=true)`. Group by value+footprint so you research one part per group, not per designator.
2. For each group, identify candidates:
   - Use the existing MPN/Manufacturer parameters if present.
   - Otherwise find real parts: `web_search("<value> <footprint> datasheet")` (e.g. "10k 0603 1% SMD datasheet") and check distributor results. Prefer parts from major distributors with stock.
   - Verify the datasheet matches (value, package, ratings) - `datasheet_fetch` the linked PDF when uncertain.
3. Record per group: candidate MPN(s), manufacturer, package, and availability note. Ask the user to confirm the preferred manufacturer when there are several equivalent options - never silently pick an arbitrary MPN.
4. Apply to the schematic (with approval):
   - Value: `sch_set_comment(designator, value)` for missing values.
   - Footprint: `sch_set_footprint(designator, footprintName, libraryPath, sheet)` after
     confirming the package. A text parameter cannot replace a PCB model link.
   - MPN/Manufacturer: `sch_set_parameter(designator, "MPN", ...)` / `("Manufacturer", ...)` - or apply many rows at once with `bom_import` (JSON array).
5. Export: `bom_export("csv"|"json", path)` - the CSV carries the parameter columns (MPN, Manufacturer). Report the path.
6. Re-run `bom_validate` - zero issues expected; report what remains.

## Rules
- Never invent an MPN. Find it on a distributor/datasheet and say where it came from.
- Availability/pricing changes - report it as "as of today" and tell the user to confirm at order time.
- Enriching the schematic is a design change: batch it and get approval before applying.
