# Create a footprint from a datasheet

description: Create and verify a named footprint in a PcbLib from a datasheet, using the standard package generator or custom pads. Keep verification on the created footprint rather than Altium's default PCBComponent_1 placeholder.
tools: get_open_library_info, create_pcb_library, pcb_lib_create_footprint, pcb_lib_generate_footprint, pcb_lib_add_pads, pcb_lib_open_footprint, pcb_lib_list_footprints, pcb_lib_get_footprint, pdf_find_text

topics: footprint, pad, package, thermal-pad, castellated, connector, landing, courtyard, silkscreen

## When to use
The user needs a footprint from a package drawing, either generated with
`pcb_lib_generate_footprint` or built with `pcb_lib_add_pads` for unusual geometry.

## Target identity and editor focus
- Keep one target library path throughout the task. An existing footprint or conflicting
  readback does not justify a second library under a suffix such as `_ST` or `_new`.
  Inspect the existing target and report a blocker if it cannot be verified.
- Locate the exact package drawing with `pdf_find_text(urlOrPath, query)` before
  reading/rendering pages. Its numbers are physical PDF pages, not printed labels.
- Record the absolute library path returned by `create_pcb_library` and the exact
  intended footprint name. Keep this pair as the target for creation, graphics,
  model links and verification; a focused library is not a selected footprint.
- A new PcbLib may contain an empty `PCBComponent_1`. It is an Altium placeholder,
  which creation helpers reuse and rename when it is the sole, completely empty
  component. Do not create a second footprint manually in this case.
  Do not select the first list entry or substitute the
  current editor component for the explicit target. Leave unrelated entries intact.
- `create_pcb_library` may reopen an existing file without creating anything.
  Inspect its inventory: if the intended footprint already exists alongside
  `PCBComponent_1`, open the intended footprint with `pcb_lib_open_footprint`.
  Do not rename the placeholder to an already existing name or claim that reopening
  the file created or repaired the target. A zero pad count requires inspection;
  the target may contain graphics even when it has no pads.
  Creation tools can now fill a completely empty existing named footprint in place:
  they check all primitives on the selected library board and in the component,
  including graphics. Continue with the same creation call and path when the target
  is empty. A populated target or failed inspection remains protected from changes.
- After creation, call `pcb_lib_list_footprints` with the same library path and
  find the entry whose `Name` exactly matches the created footprint name.
  For example, verify `STM32F103C8T6_LQFP48`, not `PCBComponent_1`, in that library.
- Before inspecting a screenshot, confirm that the library editor is displaying
  that exact footprint. Use `pcb_lib_open_footprint(footprintName, libraryPath)` and
  check Name, Selected and PadCount. If it displays the placeholder, switch to the
  named footprint with this tool. Opening the PcbLib alone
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
   For a standard package whose dimensions are already established, prefer
   `pcb_lib_create_footprint(fullPath, footprintName, packageJson)` to create/open the
   library, generate, save and verify the named footprint in one call. packageJson
   contains package and optional params, for example
   `{"package":"LQFP48","params":{"pitch":0.5,"span":9}}`.
   Its successful result supplies the actual path and verified pad count; do not
   repeat creation or list queries without a change or an unresolved concern.
   Continue the datasheet geometry and visual checks below.
4. Compute pad positions from the land-pattern grid:
   - dual row: rows at +/-(land-row span/2) from center; columns at k * pitch.
     Identify whether the drawing is a top or bottom view before assigning pin 1 and
     numbering; never assume a corner or reuse lead span as land-row span.
   - thermal pad: use the manufacturer's recommended copper and paste pattern;
     exposed-pad body dimensions alone do not specify the copper land or paste apertures.
5. For regular rows use compact JSON in the pads string to avoid serializing every pad
   through the model. The tool expands exact, verified geometry locally. Example LQFP48
   land pattern (use only if these dimensions match the actual source):
   {"rows":[
     {"first":1,"count":12,"x":-4.25,"y":2.75,"dy":-0.5,"size_x":1.2,"size_y":0.3},
     {"first":13,"count":12,"x":-2.75,"y":-4.25,"dx":0.5,"size_x":0.3,"size_y":1.2},
     {"first":25,"count":12,"x":4.25,"y":-2.75,"dy":0.5,"size_x":1.2,"size_y":0.3},
     {"first":37,"count":12,"x":2.75,"y":4.25,"dx":-0.5,"size_x":0.3,"size_y":1.2}]}
   first/step define numbering (step defaults to 1); x/y are the first pad center,
   dx/dy are increments in mm (default zero). Unusual pad names use the original array.
   Graphics coordinates are local to the footprint reference; the helper adds the current
   library origin. Do not add the internal world offset yourself.
   Creation, opening the named footprint and graphics completion run Fit All Objects
   automatically. Do not spend another model turn issuing a zoom command.
   Create the pads: `pcb_lib_add_pads(libraryPath, footprintName, pads)` with pads JSON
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
   - Use pcb_lib_get_footprint for actual local pad centers and copper sizes. Compare
     them with the source, including pad 1, all row directions and exposed pads.
     Local x_mm/y_mm subtract the library origin; world bounds include its internal offset.
8. Name it per IPC-7351 where possible (e.g. SOIC127P...) or a clear custom name (e.g. "CONN_USB_B_RA").

## Rules
- The datasheet's "recommended land pattern" is the source of truth; never invent pad sizes.
- If the datasheet does not give a land pattern, use IPC-7351 or manufacturer application note; state the source.
- Pad numbering MUST match the datasheet (pin 1, thermal pad number, DNC pins left unconnected).
- Verify with `pcb_lib_list_footprints` and, when possible, a screenshot of the library editor; a footprint with a wrong thermal pad or pin order is a real production bug.
- After library inventory or switching between SchLib and PcbLib, explicitly open
  the intended footprint before its visual check or PcbLib handoff. Inventory reads
  preserve the previous selection; they do not select the requested part.
