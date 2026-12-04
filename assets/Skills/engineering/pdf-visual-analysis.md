# PDF graphics, tables and schematic connectivity extraction

description: Analyze original PDF pages for text, wires, junctions, component symbols, tables, pinouts, dimensions and drawings. Use for extracting a whole schematic or structured document content beyond plain PDF text.
tools: pdf_read, pdf_find_text, pdf_render_page, datasheet_pin_table, datasheet_pin_parse

## Source and coverage
1. Establish the exact PDF/revision, page range and requested deliverable: a document
   inventory, structured tables, connection graph, component library data or a schematic
   reconstruction. "Everything" means inventory every page and content class before
   extracting detail; do not silently review a sample and call the document complete.
2. PDF attachments supply page images for the first three pages, the local PDF path,
   total page count and supplemental local text. The selected model must support images.
   Use `pdf_render_page` for every additional page or to inspect a small region at higher
   resolution: region is [x,y,width,height], normalized from the page's top-left corner.
   Each successful call provides a real image to the agent in the next message. This is
   a page renderer, not a local vector parser or an exact electrical connectivity engine.
3. Use `pdf_read` for searchable text with page ranges, and the datasheet tools for
   candidate pin tables. These tools extract text, not full graphics, cell boundaries
   or electrical connectivity. Never treat their output as proof of a visual connection.
4. If only a URL/path or extracted text is available, establish whether a local PDF
   path can be rendered. If not, request the original PDF as an attachment or page images.
   Report rendering errors and missing model image support; do not claim a visual read.
5. Inventory pages, title/revision, orientation, page dimensions when known, drawing
   regions, tables, embedded images, notes, legends and cross-page references. Mark
   encrypted, unreadable, clipped, omitted or provider-limited pages explicitly.

## Wires and connection graph
1. Identify component references, symbols, unit/part IDs, pin numbers/names, net labels,
   ports, power symbols and off-page connectors before tracing connections.
2. Trace each visible conductor from verified pin endpoint to endpoint/junction/port.
   Distinguish wires from symbol outlines, table borders, dimension/leader lines,
   dashed functional boxes and mechanical graphics. Orientation or proximity alone
   does not establish an electrical connection.
3. Classify crossings from the actual drawing convention: junction dot, T-connection,
   bridge/jump, crossing without connection or ambiguous. Examine endpoints and small
   gaps at sufficient detail. Do not apply a blanket "every crossing connects" rule.
4. Resolve repeated net names, power rails, bus entries and cross-page ports according
   to the documented sheet hierarchy/legend. Expand bus members only when names and
   indices are visible; preserve differential polarity and distinct ground domains.
5. Record a connection graph: net ID/name, component/unit/pin members, visible segments,
   junctions, page/region evidence and certainty. Record unresolved endpoints and
   crossings separately; never invent their topology to obtain a complete graph.
6. Cross-check every visible component pin against the graph: connected, explicit NC,
   hidden/implicit with evidence, or unresolved. Reconcile off-page links in both
   directions. A plausible circuit or clean-looking drawing is not connectivity proof.

## Tables, graphics and dimensions
1. Reconstruct table rows/columns from page geometry and headings, including merged
   cells, multi-line values, units, footnotes and continued tables on subsequent pages.
   Preserve empty cells versus zero, typical versus min/max, tolerance and conditions.
2. For pin tables compare each physical pin number/name/type with the visual package
   pinout and symbol. Keep package variants, exposed pads and top/bottom views distinct.
   A successful text parse does not validate alignment between adjacent columns.
3. Inventory symbols, embedded figures, plots, labels, polarity marks and annotations.
   Preserve bounding regions and source-page references where they can be established.
   If a graph is digitized visually, label values approximate and record axis scale/units.
4. For mechanical drawings use explicit dimension text/tolerances, datum and view
   orientation. Do not turn page/pixel distances into millimeters without a verified
   scale. Visually estimated positions are not exact source vector coordinates.
5. Scanned pages require visual reading/OCR available from the selected model or an
   actual installed tool. Mark uncertain characters, decimal points and junction dots;
   low-resolution evidence does not justify confident pin or net assignments.

## Output and validation
Use a structured extraction artifact when the user requests data or reconstruction:

- Document: source/revision, page count, reviewed pages, omissions and coordinate frame.
- Components: reference, unit, value/MPN, pins, page/region evidence.
- Connections: net ID/name, component-pin members, segment/junction evidence and status.
- Tables: title, headers/units, row/cell values, merged-cell/footnote information and pages.
- Graphics: kind, page/region, labels/dimensions and extracted or unresolved content.
- Uncertainties: exact page/region, ambiguity and evidence needed to resolve it.

Give page references or drawing grid zones for engineering claims. If normalized
bounding boxes are used, define origin at the top-left, x/y in [0,1], and whether the
box is measured or visually estimated. Do not report fabricated coordinates or counts.

Reconcile component/pin/table/page inventories against the original pages, not only
the extracted text. Claim full coverage only for pages/regions and content actually
inspected; distinguish semantic visual extraction from exact vector-object extraction.
Exact paths, clipping/transforms, font geometry or lossless embedded-image extraction
require a dedicated PDF graphics engine, which the current plugin does not implement.

For reconstruction in Altium load schematic-capture and edit-verify-loop; preserve
the extracted graph and resolve ambiguities before wiring. PDF analysis alone does
not authorize design edits. After reconstruction use compiled-connectivity-audit to
compare actual pin membership with the verified source graph.
