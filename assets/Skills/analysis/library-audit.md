# Library audit and consistency

description: Audit libraries and the symbol-footprint-BOM chain for consistency: missing footprints, footprint/package mismatches, duplicate symbols, IPC-7351 naming, schematic-PCB alignment. Use when asked to "check libraries" or after importing parts.

topics: library, audit, footprint, symbol, ipc-7351, consistency, alignment

## When to use
The user asks to check libraries, verify parts, or the review found footprint/BOM problems. Goal: every schematic component resolves to a real symbol with a real footprint that matches the placed part.

## Steps
1. Inventory:
   - Schematic side: `bom_extract(grouped=false)` - every designator with its Footprint parameter (missing footprint = problem).
   - `get_open_library_info` / `lib_info` for the open library; `sch_lib_list_symbols` / `pcb_lib_list_footprints` to enumerate what exists.
2. Check the symbol-footprint chain per part:
   - Component has a current PCBLIB implementation (`sch_get_component`, `Models`).
     A Footprint text parameter or a clean BOM alone does not prove a model link exists.
   - The footprint exists in the referenced .PcbLib (or is a known standard): search the project/installed libraries; `pcb_lib_list_footprints` for candidate libs.
   - The footprint matches the part package (ask or check the datasheet - a resistor vs a capacitor body can be swapped silently).
3. Schematic-PCB alignment: `pcb_bom_alignment` - designators present on only one side and footprint mismatches.
4. Library hygiene:
   - Duplicate symbol/footprint names (sch_lib_list_symbols / pcb_lib_list_footprints - compare names).
   - IPC-7351 naming where practical (reference-standards) so parts are recognizable.
   - Pin 1 / numbering sanity on critical symbols (sch_lib_get_symbol).
5. Report: per-part status (OK / missing footprint / missing symbol / mismatch), plus library-level findings. Fix model links with `sch_set_footprint`; create missing footprints with footprint-from-datasheet or `pcb_lib_generate_footprint` under review-and-fix. Check symbol pin numbers against pad names, including exposed pads and multi-part symbols.

## Rules
- A "footprint" that does not exist in any library is a real bug - flag it even if Altium does not error.
- Do not rename/delete existing library items without approval; a shared library affects other projects.
- Verify by reading, not assuming: re-run bom_validate and pcb_bom_alignment after fixes.
