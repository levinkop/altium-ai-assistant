# Create a symbol + footprint from a datasheet

description: Create schematic symbols for resistors, nonpolarized capacitors and ICs, or develop a component from its datasheet and verify pin geometry and footprint links.
tools: get_open_library_info, create_sch_library, sch_lib_add_symbol, sch_lib_apply_pin_data, sch_lib_get_symbol, pdf_find_text

requires: footprint-from-datasheet, pdf-visual-analysis, project-files

## When to use
The user asks to add a real part (IC, connector, module) to the design from a datasheet URL or local PDF.

For a simple passive component, do not require a datasheet if its symbol and pin
numbers are specified or established by the library. A resistor with designator `R?`
and two passive pins uses the IEC rectangle; a nonpolarized capacitor with `C?` uses
two plates. Use pin designators 1 and 2, empty pin names, and omit both sides or set
pin 1 left and pin 2 right. Do not select the capacitor template for polarized parts.
The generic auto-sized rectangle is appropriate for IC functional blocks, not a
universal symbol for diodes, inductors, transistors, connectors or polarized devices.
For those use a verified existing library symbol or explicitly drawn correct graphics;
do not report a generic block as a finished standard symbol.

After creation, inspect `sch_lib_get_symbol` for pin positions, orientations, length,
numbers and body. Confirm the electrical endpoints are on the schematic grid and leads
meet the body away from corners; for graphics not exposed by readback, verify in the
library editor. Place a test instance only when requested, then check wiring and actual
pin-to-pad mapping. Never claim the symbol visually verified from a success message.

## Steps
Keep the requested scope: for a symbol/footprint library task, create and verify the
library entries only. Skip sheet placement, wiring and board creation unless requested.
Create the symbol as soon as its pins are verified, before further footprint work.
Keep the same target library paths; an existing entry is a reason to inspect it, not
to create another library with a different suffix.

For graphical pinouts, application circuits or merged/continued tables, load
pdf-visual-analysis and inspect the original PDF; text parsing alone cannot establish
pin-to-column alignment or connection topology.

Locate the exact package with `pdf_find_text(urlOrPath, query)` first, for example
query `LQFP48|pin definitions`. Use its physical PDF page numbers, not printed labels.
The heuristic extraction in step 2 is optional: for a multi-package table, read the
correct package column and continued pages directly. Do not repeat a whole-document
parse after it fails to resolve package columns. Once pins are verified, proceed to
symbol creation instead of rereading the same evidence.

1. Get the datasheet: `datasheet_fetch(url_or_path)` — downloads/caches the PDF and confirms page count.
   If the user gave only a part number, find the PDF first: `web_search("<MPN> datasheet pdf")`.
2. Extract pins: `datasheet_pin_parse(url_or_path)` — machine-readable first pass
   `[{"designator","name","type"}]` (skips the table of contents automatically). Then run
   `datasheet_pin_table(url_or_path)` and VERIFY the parsed rows against the raw table text.
   Never invent pins — use only the datasheet text.
3. Create the symbol: `sch_lib_add_symbol(libraryPath, name, pins, description, designator, comment, footprint, pcbLibPath, replace)`.
   pins = `[{"designator":"1","name":"VDD","electrical":"power|input|output|io|passive","side":"left|right|top|bottom"}]`.
   Learn the real library name/path first: `get_open_library_info` (the open library) or
   `get_project_documents`. Ask the user for the target .SchLib if unknown (or create one: `create_sch_library`).
   If a placeholder symbol already exists, upgrade it with `sch_lib_apply_pin_data(libraryPath, name, pins, ...)`.
4. Generate the footprint: `pcb_lib_generate_footprint(libraryPath, footprintName, package, paramsJson)`.
   Take package + pitch + span from the datasheet's package drawing (e.g. TSSOP-20, pitch 0.65, span 6.4).
   Verify against the datasheet mechanical table before saving.
   Follow the target-identity checks in footprint-from-datasheet: match the exact
   created name in the intended library and confirm editor selection before visual
   inspection. Never analyze the default `PCBComponent_1` as the generated footprint.
   If the PcbLib file already exists, opening it does not create a footprint. List
   its contents and use `pcb_lib_open_footprint` for the intended existing name;
   do not rename a leftover placeholder to a name that already exists.
5. For library-only work, pass footprint and pcbLibPath to `sch_lib_add_symbol` when
   creating the symbol. Do not place an instance just to add a model link. Read the
   symbol back and verify the named footprint in the same PcbLib. For an existing
   symbol, inspect its pins before using `sch_lib_apply_pin_data` with the model fields.
   The following sheet-level steps apply ONLY if placement/wiring was requested.
   For that case, place the symbol on a sheet (`sch_place_component`) and set the footprint via
   `sch_set_footprint(designator, footprintName, libraryPath, sheet)` when there is no model link yet.
   A text parameter named Footprint does not create a PCB model. Verify `Models` from
   `sch_get_component` and resolve the model in the intended PcbLib before ECO transfer.
6. Only for requested schematic design work, load `edit-verify-loop` and follow its placement and connectivity procedure.
   Wire the essentials from the "Typical Application" circuit: decoupling capacitors
   (`sch_place_component` + `sch_add_power_port` for rails), pull-ups, crystal/RC if present.
7. Verify: `sch_get_component(designator)` — pins and parameters are as intended;
   compile and inspect nets and pin membership to confirm the intended connections.

## Fast path
For a well-formed datasheet with a standard package, the one-call tool can create a draft:
`create_symbol_from_datasheet(url_or_path, symbolName, schLibrary, designator, comment,
pcbLibrary, footprintName, package)` — parses the pins, adds the symbol and generates+links
the footprint in one step. Treat the result as a draft: verify every pin using
`sch_lib_get_symbol`, the original PDF pinout/package view, and the footprint editor.
`sch_lib_list_symbols` lists names; it cannot verify pin numbers or electrical types.
Text extraction cannot reliably interpret scanned pages, merged cells or package variants.

## Rules
- Adding the requested entry to the specified user library is authorized. Inspect name
  conflicts first; ask before replacing populated entries or changing vendor libraries.
- Double-check pad numbering against the datasheet (pin 1 location, thermal pad number).
- Report the created library paths at the end.
