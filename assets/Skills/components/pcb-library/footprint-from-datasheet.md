# Create a footprint from a datasheet (custom packages)

description: Build a footprint for a non-standard or custom package from the datasheet package drawing: thermal pads, castellated, connectors, LEDs, odd pads. Verify every coordinate against the datasheet. Use when pcb_lib_generate_footprint cannot produce the package.

topics: footprint, pad, package, thermal-pad, castellated, connector, landing, courtyard, silkscreen

## When to use
The user needs a footprint for a package not in the IPC-7351 catalog (pcb_lib_generate_footprint supports 0402-2512, CHIP, SOIC/TSSOP/QFP/QFN/SOT23/BGA/DIP/HEADER). Also when the part has an unusual pad (thermal pad, oval/castellated edge, staggered pins).

## Steps
For package drawings, dimension callouts or pin numbering shown graphically, load
pdf-visual-analysis and inspect the original PDF before deriving geometry.

1. Get the package drawing: `datasheet_fetch` the PDF (find it with `web_search("<MPN> package drawing")` if not given). Open the mechanical/package page.
2. Extract the exact numbers from the datasheet table: pitch, body width/length, pad width/length (or "recommended land pattern" figure), pin 1 location, lead span, thermal pad size.
3. Choose the target library: `get_open_library_info` (open PcbLib) or `create_pcb_library` / ask the user for the .PcbLib path.
4. Compute pad positions from the land-pattern grid:
   - dual row: rows at +/-(land-row span/2) from center; columns at k * pitch.
     Identify whether the drawing is a top or bottom view before assigning pin 1 and
     numbering; never assume a corner or reuse lead span as land-row span.
   - thermal pad: use the manufacturer's recommended copper and paste pattern;
     exposed-pad body dimensions alone do not specify the copper land or paste apertures.
5. Create the pads: `pcb_lib_add_pads(libraryPath, footprintName, pads)` with pads JSON
   `[{"name":"1","x":..,"y":..,"size_x":..,"size_y":..,"hole":0,"shape":"rect|round","layer":"top|multilayer"}]`.
   - SMD pads: layer "top" (or "bottom" for bottom-side parts), hole 0.
   - Through-hole: layer "multilayer", hole = drill size.
   - For an odd shape (oval), pick rect or round and note the limitation; flag for manual check.
6. `pcb_lib_add_pads` adds automatic graphics by default. Inspect them and use
   `pcb_lib_add_graphics` / `pcb_lib_add_silk_courtyard` for corrections; automatic
   rectangles do not prove silkscreen clearance or courtyard compliance.
7. Verify:
   - `pcb_lib_list_footprints(libraryPath)` - the footprint exists with the right pad count.
   - Cross-check pad 1 and thermal pad against the datasheet figure. Re-read with the library editor if available.
8. Name it per IPC-7351 where possible (e.g. SOIC127P...) or a clear custom name (e.g. "CONN_USB_B_RA").

## Rules
- The datasheet's "recommended land pattern" is the source of truth; never invent pad sizes.
- If the datasheet does not give a land pattern, use IPC-7351 or manufacturer application note; state the source.
- Pad numbering MUST match the datasheet (pin 1, thermal pad number, DNC pins left unconnected).
- Verify with `pcb_lib_list_footprints` and, when possible, a screenshot of the library editor; a footprint with a wrong thermal pad or pin order is a real production bug.
