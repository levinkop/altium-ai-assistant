# Create a symbol + footprint from a datasheet

description: End-to-end pipeline from a datasheet PDF to a placed schematic component with a generated footprint.

## When to use
The user asks to add a real part (IC, connector, module) to the design from a datasheet URL or local PDF.

## Steps
1. Get the datasheet: `datasheet_fetch(url_or_path)` — downloads/caches the PDF and confirms page count.
   If the user gave only a part number, find the PDF first: `web_search("<MPN> datasheet pdf")`.
2. Extract pins: `datasheet_pin_table(url_or_path)` — returns the pin-table pages.
   Build the pins JSON yourself: `[{"designator":"1","name":"VDD","electrical":"power|input|output|io|passive","side":"left|right"}]`.
   Put power/inputs on the left, outputs on the right. Never invent pins — use only the datasheet text.
3. Create the symbol: `schlib_add_symbol(libraryPath, name, pins, description)`.
   Ask the user for the target .SchLib if unknown (or create one: `create_sch_library`).
4. Generate the footprint: `pcblib_generate_footprint(libraryPath, name, package, params)`.
   Take package + pitch + span from the datasheet's package drawing (e.g. TSSOP-20, pitch 0.65, span 6.4).
   Verify against the datasheet mechanical table before saving.
5. Link them: place the symbol on a sheet (`sch_place_component`) and set the footprint via
   `sch_set_parameter(designator, "Footprint", "<generated name>")` when there is no model link yet.
6. Wire the essentials from the "Typical Application" circuit: decoupling capacitors
   (`sch_place_component` + `sch_add_power_port` for rails), pull-ups, crystal/RC if present.
7. Verify: `sch_get_component(designator)` — pins and parameters are as intended.

## Rules
- Ask before writing into an existing user library; never modify vendor libraries silently.
- Double-check pad numbering against the datasheet (pin 1 location, thermal pad number).
- Report the created library paths at the end.
