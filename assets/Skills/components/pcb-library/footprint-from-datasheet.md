# Create a footprint from a datasheet

description: Create and verify a named footprint in a PcbLib from a datasheet, using the standard package generator or custom pads. Keep verification on the created footprint rather than Altium's default PCBComponent_1 placeholder.

topics: footprint, pad, package, thermal-pad, castellated, connector, landing, courtyard, silkscreen

## When to use
The user needs a footprint from a package drawing, either generated with
`pcb_lib_generate_footprint` or built with `pcb_lib_add_pads` for unusual geometry.

## Target identity and editor focus
- Record the absolute library path returned by `create_pcb_library` and the exact
  intended footprint name. Keep this pair as the target for creation, graphics,
  model links and verification; a focused library is not a selected footprint.
- A new PcbLib may contain an empty `PCBComponent_1`. It is an Altium placeholder,
  not the requested part. Do not select the first list entry or substitute the
  current editor component for the explicit target. Leave unrelated entries intact.
- After creation, call `pcb_lib_list_footprints` with the same library path and
  find the entry whose `Name` exactly matches the created footprint name.
  For example, verify `STM32F103C8T6_LQFP48`, not `PCBComponent_1`, in that library.
- Before inspecting a screenshot, confirm that the library editor is displaying
  that exact footprint. If it displays the placeholder, switch to the named footprint
  using a supported editor operation and confirm its name. Opening the PcbLib alone
  does not prove selection. If selection cannot be confirmed, report visual
  verification as pending; do not diagnose or edit the blank placeholder instead.
- If creation reports 48 pads but the matching list entry reports zero, treat this
  as conflicting readback, not proof of an empty footprint or successful verification.
  Inspect the named footprint in the editor. Do not regenerate, add duplicate pads,
  delete the target, or repair the placeholder to work around the discrepancy.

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
   For supported standard packages, use `pcb_lib_generate_footprint` instead, with
   the same explicit library path and footprint name and datasheet-backed parameters.
6. `pcb_lib_add_pads` adds automatic graphics by default. Inspect them and use
   `pcb_lib_add_graphics` / `pcb_lib_add_silk_courtyard` for corrections; automatic
   rectangles do not prove silkscreen clearance or courtyard compliance.
7. Verify:
   - `pcb_lib_list_footprints(libraryPath)` - the entry matching the exact target name
     exists with the expected pad count; other entries do not verify this footprint.
   - Cross-check pad 1 and thermal pad against the datasheet figure. Re-read with the library editor if available.
8. Name it per IPC-7351 where possible (e.g. SOIC127P...) or a clear custom name (e.g. "CONN_USB_B_RA").

## Rules
- The datasheet's "recommended land pattern" is the source of truth; never invent pad sizes.
- If the datasheet does not give a land pattern, use IPC-7351 or manufacturer application note; state the source.
- Pad numbering MUST match the datasheet (pin 1, thermal pad number, DNC pins left unconnected).
- Verify with `pcb_lib_list_footprints` and, when possible, a screenshot of the library editor; a footprint with a wrong thermal pad or pin order is a real production bug.
