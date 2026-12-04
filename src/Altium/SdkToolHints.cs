using System.Collections.Generic;

namespace AI.Assistant
{
    /// <summary>LLM-facing descriptions for the extended tool catalog (partial).</summary>
    public static partial class SdkToolGenerator
    {
        static partial void AddToolHints(Dictionary<string, string> h)
        {
            h["PdfFindText"] = "Locate pages in a local or HTTP PDF before reading/rendering them. query contains literal case-insensitive alternatives separated by |, e.g. LQFP48 pinout|LQFP48 mechanical|pin definitions. Returns physical PDF page numbers and excerpts; printed page labels may differ. Use a specific package term, then inspect the matching page and continued table pages.";
            h["PdfRenderPage"] = "Render a local or HTTP PDF page for visual inspection; page is the 1-based physical PDF page number from pdf_find_text/pdf_read, not the printed page label. Optional region is JSON [x,y,width,height] in normalized top-left coordinates. The image is sent to the agent automatically.";
            // ---- Schematic read ----
            h["SchGetSheetInfo"] = "Current schematic sheet: file, size (mm), grids, object counts (components/wires/labels/ports). Example: {\"sheet\": \"Sheet1.SchDoc\"} or {} for the focused sheet.";
            h["SchListSheets"] = "All schematic sheets of the current project: name, path, open state. No arguments.";
            h["SchListComponents"] = "Schematic components on a sheet: designator, comment, lib reference, footprint, position (mm), pin count. mask filters designator/comment. Example: {\"mask\": \"STM32\", \"sheet\": \"Power.SchDoc\"} or {\"mask\": \"\"} for all.";
            h["SchGetComponent"] = "Full schematic component details: parameters, pins (designator/name/position), models. Example: {\"designator\": \"U1\"} or {\"designator\": \"U1\", \"sheet\": \"Main.SchDoc\"}.";
            h["SchListNets"] = "Net names on a sheet from net labels, power objects and ports (use project_compile for true connectivity). Example: {\"sheet\": \"Main.SchDoc\"} or {} for the focused sheet.";
            h["SchListWires"] = "Wires on a sheet: ordered Vertices (absolute X_mm/Y_mm), start/end positions, vertex count and UniqueId. Optional uniqueId filters to one wire. Check every vertex after edits; an error means geometry readback is incomplete. Geometry alone does not prove electrical connectivity. Example: {\"sheet\": \"Main.SchDoc\"} or {} for the focused sheet.";
            h["SchFindText"] = "Search schematic text objects (labels/net labels/ports/power/designators) by substring. Example: {\"query\": \"VCC\", \"sheet\": \"Main.SchDoc\"}.";

            // ---- Schematic edit ----
            h["SchPlaceComponent"] = "Place a symbol from a library onto a sheet at (x_mm, y_mm). libReference = symbol name; libraryPath = .SchLib/.IntLib path or installed library name; optional designator/comment/orientation (0/90/180/270). Example: {\"libReference\": \"RESC0603_130X250\", \"libraryPath\": \"C:\\\\Libs\\\\MyLib.SchLib\", \"x_mm\": 50, \"y_mm\": 40, \"designator\": \"R1\", \"comment\": \"10k\", \"orientation\": 0, \"sheet\": \"Main.SchDoc\"}.";
            h["SchAddWire"] = "Add a wire: points = JSON array of [x_mm, y_mm] pairs, at least 2 points. Example: {\"points\": \"[[30,40],[50,40],[50,60]]\", \"sheet\": \"Main.SchDoc\"}.";
            h["SchAddNetLabel"] = "Add a net label (e.g. 'VCC', 'SPI_MOSI') at (x_mm, y_mm); orientation 0/90/180/270. Example: {\"text\": \"SPI_MOSI\", \"x_mm\": 50, \"y_mm\": 40, \"orientation\": 0, \"sheet\": \"Main.SchDoc\"}.";
            h["SchAddPowerPort"] = "Add a power symbol ('VCC', 'GND'): style bar|arrow|circle|wave|gnd_power|gnd_signal|gnd_earth. Example: {\"text\": \"GND\", \"x_mm\": 50, \"y_mm\": 40, \"style\": \"gnd_power\", \"sheet\": \"Main.SchDoc\"}.";
            h["SchAddPort"] = "Add a port for sheet-to-sheet connections; ioType unspecified|input|output|bidirectional. Example: {\"name\": \"SPI_MOSI\", \"x_mm\": 30, \"y_mm\": 80, \"ioType\": \"output\", \"sheet\": \"Main.SchDoc\"}.";
            h["SchAddJunction"] = "Add a junction (connection dot) at (x_mm, y_mm). Example: {\"x_mm\": 50, \"y_mm\": 40, \"sheet\": \"Main.SchDoc\"}.";
            h["SchSetComment"] = "Set a component's comment/value (e.g. '10k', 'STM32F103C8'). Example: {\"designator\": \"R1\", \"value\": \"10k\", \"sheet\": \"Main.SchDoc\"}.";
            h["SchSetDesignator"] = "Rename a component designator (R? -> R5). Example: {\"designator\": \"R?\", \"newDesignator\": \"R5\", \"sheet\": \"Main.SchDoc\"}.";
            h["SchSetParameter"] = "Set or create a component parameter (Value, MPN, Manufacturer, Tolerance, custom). Example: {\"designator\": \"U1\", \"name\": \"Manufacturer\", \"value\": \"ST\", \"sheet\": \"Main.SchDoc\"}.";
            h["SchMoveComponent"] = "Move a schematic component to (x_mm, y_mm). Example: {\"designator\": \"R1\", \"x_mm\": 55, \"y_mm\": 45, \"sheet\": \"Main.SchDoc\"}.";
            h["SchRotateComponent"] = "Rotate a schematic component 90 degrees CCW. Example: {\"designator\": \"U1\", \"sheet\": \"Main.SchDoc\"}.";
            h["SchDeleteComponent"] = "Delete a schematic component by designator. Example: {\"designator\": \"R1\", \"sheet\": \"Main.SchDoc\"}.";
            h["SchApplyScript"] = "Batch schematic edits atomically: ops = JSON array of sch_* ops. dry_run=true to validate only. Prefer this over many single calls. Example: {\"ops\": \"[{\\\"op\\\":\\\"sch_set_comment\\\",\\\"designator\\\":\\\"R1\\\",\\\"value\\\":\\\"10k\\\"}]\", \"dry_run\": true}.";

            // ---- PCB read ----
            h["PcbListPrimitives"] = "PCB primitives with filters (type=track|via|pad|arc|fill|poly|region|net|connection|rule|class|diffpair|violation, layer, net). Paged via cursor/page_size. Example: {\"type\": \"track\", \"layer\": \"Top\", \"net\": \"GND\"} or {\"type\": \"pad\", \"layer\": \"Top\"}.";
            h["PcbGetStackup"] = "Layer stackup: names, kinds (signal/plane/dielectric/mech), copper thickness, dielectric material/height. No arguments.";
            h["PcbGetBoardShape"] = "Board outline bounding box (mm/mils) and keepout counts. No arguments.";
            h["PcbGetNetInfo"] = "Net details: pin count, via count, routed length (mm), diff pair membership. Example: {\"netName\": \"GND\"}.";
            h["PcbListUnrouted"] = "Unrouted connections (ratsnest): net + from/to pads. Empty = fully routed. No arguments.";
            h["PcbListRules"] = "Design rules: name, kind, scopes, priority, DRC flag, summary. No arguments.";
            h["PcbListDiffPairs"] = "Differential pairs: name, positive/negative nets. No arguments.";
            h["PcbListClasses"] = "Object classes (net/component/layer classes) with members. No arguments.";
            h["PcbGetComponentInfo"] = "PCB component details: footprint, position, pads (net, position, size, hole, SMD). Example: {\"designator\": \"U1\"}.";
            h["PcbMeasureDistance"] = "Distance between two board points (mm). Example: {\"x1_mm\": 10, \"y1_mm\": 10, \"x2_mm\": 40, \"y2_mm\": 30}.";

            // ---- PCB edit ----
            h["PcbMoveComponent"] = "Move a PCB component to (x_mm, y_mm). Example: {\"designator\": \"R1\", \"x_mm\": 60, \"y_mm\": 50}.";
            h["PcbRotateComponent"] = "Rotate a PCB component by degrees (default 90). Example: {\"designator\": \"U1\", \"degrees\": 90}.";
            h["PcbFlipComponent"] = "Flip a PCB component to the opposite board side. Example: {\"designator\": \"U2\"}.";
            h["PcbAddTrack"] = "Add a track segment: layer (Top|Bottom|MidLayer1..), endpoints (mm), width_mm, optional net. Example: {\"layer\": \"Top\", \"x1_mm\": 10, \"y1_mm\": 10, \"x2_mm\": 30, \"y2_mm\": 10, \"width_mm\": 0.25, \"net\": \"GND\"}.";
            h["PcbAddVia"] = "Add a via at (x_mm, y_mm): size_mm pad diameter, hole_mm drill, optional net, optional from_layer/to_layer for blind/buried/micro vias (empty = Top->Bottom through via). Example: {\"x_mm\": 30, \"y_mm\": 20, \"size_mm\": 0.8, \"hole_mm\": 0.4, \"net\": \"GND\"} or {\"x_mm\": 30, \"y_mm\": 20, \"from_layer\": \"Top\", \"to_layer\": \"MidLayer1\"}.";
            h["PcbAddPolygon"] = "Add a polygon pour: net (e.g. GND), layer, points = JSON array of [x,y] mm (3+). Repours automatically. Example: {\"net\": \"GND\", \"layer\": \"Bottom\", \"points\": \"[[10,10],[50,10],[50,40],[10,40]]\"}.";
            h["PcbRepourPolygons"] = "Repour polygon pours (all or only the given net). Example: {\"net\": \"GND\"} or {} for all.";
            h["PcbDeletePrimitives"] = "Delete primitives matching filters (type/net/layer, at least one required). Returns deleted count. Example: {\"type\": \"track\", \"net\": \"GND\"}.";
            h["PcbApplyEco"] = "Batch PCB edits atomically: ops = JSON array of pcb_* ops. dry_run=true to validate only. Prefer this over many single calls. Example: {\"ops\": \"[{\\\"op\\\":\\\"pcb_add_via\\\",\\\"x_mm\\\":30,\\\"y_mm\\\":20}]\", \"dry_run\": true}.";

            // ---- Rules / DRC ----
            h["PcbRuleCreateClearance"] = "Create a clearance rule: gap_mm, scope1/scope2 queries ('All', \"InNet('VCC')\", \"InNetClass('Power')\"). Example: {\"name\": \"Clr_NetToNet\", \"gap_mm\": 0.25, \"scope1\": \"InNet('VCC')\", \"scope2\": \"InNet('GND')\"}.";
            h["PcbRuleCreateWidth"] = "Create a routing width rule: min/preferred/max mm, scope query. Example: {\"name\": \"Width_Power\", \"min_mm\": 0.25, \"preferred_mm\": 0.5, \"max_mm\": 1.0, \"scope1\": \"InNetClass('Power')\"}.";
            h["PcbRuleSetEnabled"] = "Enable/disable a design rule's DRC check. Example: {\"name\": \"Width_Power\", \"enabled\": true}.";
            h["PcbRuleDelete"] = "Delete a design rule by name. Example: {\"name\": \"Width_Old\"}.";
            h["PcbRunDrc"] = "Run batch DRC: returns violation count + first violations, saves a report file. Example: {\"maxViolations\": 50}.";
            h["PcbListViolations"] = "Current DRC violations (from last run) with descriptions. Example: {\"maxViolations\": 100}.";

            // ---- Project / compile ----
            h["ProjectCompile"] = "Compile the project (ERC): returns violation count + first violations with descriptions. Example: {\"maxViolations\": 30}.";
            h["ProjectGetViolations"] = "Violations from the last compile without recompiling. Example: {\"maxViolations\": 50}.";

            // ---- Libraries ----
            h["CreateSchLibrary"] = "Create a new schematic library (.SchLib) and open it. fullPath may be a full path, a bare file name, or empty - when no project is open the file is placed in Documents\\AI Projects. If the file already exists it is OPENED (never overwritten) so you can continue adding symbols. The library starts with an empty placeholder component that is removed automatically when the first real symbol is added. Example: {\"fullPath\": \"C:\\\\Projects\\\\MyBoard\\\\MyLib.SchLib\"} or {\"fullPath\": \"MyLib.SchLib\"} or {}.";
            h["GetOpenLibraryInfo"] = "Describe the currently open/focused library document (SchLib or PcbLib): kind, file name, full path, saved state, symbol/footprint count. Call this (and get_project_documents) BEFORE library work to learn the real library name and path to pass to sch_lib_*/pcb_lib_* tools. No arguments.";
            h["SchLibListSymbols"] = "List symbols of a .SchLib: name, description, pin count. libraryPath may be a full path, a file name matching an open library, or empty to use the currently open library. Example: {\"libraryPath\": \"C:\\\\Projects\\\\MyBoard\\\\MyLib.SchLib\"} or {} for the open library.";
            h["SchLibAddSymbol"] = "Add a symbol to a .SchLib: pins = JSON array of {designator, name, electrical (passive|input|output|io|power|opencollector|openemitter|hiz), side (left|right|top|bottom)}. IEC resistor: name Resistor and designator R?, with two passive pins 1/2 on left/right; nonpolarized capacitor: name Capacitor and designator C?. Other devices get a generic rectangular block, so use verified library symbols or proper graphics for diodes, inductors, transistors, connectors and polarized parts. Pins are grid-aligned and meet body edges away from corners; verify sch_lib_get_symbol and inspect graphics. Optional designator (e.g. U1), comment/value, footprint (model name) and pcbLibPath (link the .PcbLib into the symbol); replace=true overwrites a symbol with the same name. The added symbol becomes the current component in the Altium library editor (visible immediately) and Altium's empty default placeholder is removed. libraryPath may be empty to use the open library. Example: {\"libraryPath\": \"C:\\\\MyLib.SchLib\", \"name\": \"MY_IC\", \"pins\": \"[{\\\"designator\\\":\\\"1\\\",\\\"name\\\":\\\"VCC\\\",\\\"electrical\\\":\\\"power\\\",\\\"side\\\":\\\"right\\\"},{\\\"designator\\\":\\\"2\\\",\\\"name\\\":\\\"OUT\\\",\\\"electrical\\\":\\\"output\\\",\\\"side\\\":\\\"right\\\"}]\", \"footprint\": \"SOIC8\"}.";
            h["SchLibApplyPinData"] = "Replace the pins and rectangle body of an existing symbol in a .SchLib - same pins JSON as sch_lib_add_symbol. Refuses symbols with non-rectangle graphics to avoid leaving inconsistent graphics. Use it to upgrade a placeholder symbol once the real pin data is known. Also updates designator/comment/footprint when provided. The updated symbol becomes the current component in the library editor. Example: {\"libraryPath\": \"C:\\\\MyLib.SchLib\", \"name\": \"MY_IC\", \"pins\": \"[{\\\"designator\\\":\\\"1\\\",\\\"name\\\":\\\"VCC\\\",\\\"electrical\\\":\\\"power\\\",\\\"side\\\":\\\"right\\\"}]\"}.";
            h["SchLibGetSymbol"] = "Dump one symbol from a .SchLib: designator, comment, description, footprint model and the full pin list (designator, name, electrical type). Use it to VERIFY a symbol after sch_lib_add_symbol / sch_lib_apply_pin_data / create_symbol_from_datasheet. libraryPath may be empty to use the open library. Example: {\"libraryPath\": \"C:\\\\MyLib.SchLib\", \"name\": \"MY_IC\"}.";
            h["PcbLibListFootprints"] = "List footprints of a .PcbLib: name, pad count, height. libraryPath may be empty to use the open library. Example: {\"libraryPath\": \"C:\\\\MyFootprints.PcbLib\"}.";
            h["PcbLibGetFootprint"] = "Read actual pads of a named footprint: names, local x_mm/y_mm relative to the library origin, copper sizes, world bounds and editor origin. Use to compare datasheet geometry after creation/reopening. Does not verify every pad-stack or model property. libraryPath may be empty for the focused library.";
            h["PcbLibOpenFootprint"] = "Open and select an existing footprint by exact name in the PcbLib editor; runs Fit All Objects and returns Name, Selected and PadCount after selection verification. Use before screenshots or continuing work in an existing library. Opening a library or listing its contents preserves the previous selected component and may leave PCBComponent_1 visible. Does not rename, create, delete or overwrite any footprint. libraryPath may be empty for the current PcbLib.";
            h["PcbLibCreateFootprint"] = "Create/open a PcbLib, generate a named standard footprint, save and verify its pad count in one call. Prefer this over separate create_pcb_library, pcb_lib_generate_footprint and pcb_lib_list_footprints calls when package dimensions are known. Completely empty existing named footprints are filled in place after inspecting all board and stored primitives; populated footprints are never overwritten. fullPath follows create_pcb_library path rules. packageJson is a JSON object with package and optional params (pitch, span, etc.), e.g. {\"package\":\"LQFP48\",\"params\":{\"pitch\":0.5,\"span\":9}}. Returns the library path and verified count; datasheet geometry and visual checks are still required.";
            h["PcbLibAddPads"] = "Create, save and Fit All Objects for a footprint. For regular rows prefer compact pads JSON {rows:[{first:1,count:12,x:-4.25,y:2.75,dx:0,dy:-0.5,size_x:1.2,size_y:0.3},...]}; exact datasheet geometry is expanded locally, avoiding outputting every pad. first/step number the pads (step defaults to 1); x/y start center and dx/dy increment in mm. Also accepts the original raw pad array: {name,x,y,size_x,size_y,hole,shape(rect|round),layer(top|multilayer)} in mm. libraryPath may be empty to use the open library; autoGraphics=true (default) also draws silkscreen, RefDes and a courtyard. Example: {\"libraryPath\": \"C:\\\\MyFootprints.PcbLib\", \"footprintName\": \"SOIC8\", \"pads\": \"[{\\\"name\\\":\\\"1\\\",\\\"x\\\":0,\\\"y\\\":0,\\\"size_x\\\":0.6,\\\"size_y\\\":1.5,\\\"hole\\\":0,\\\"shape\\\":\\\"rect\\\",\\\"layer\\\":\\\"multilayer\\\"}]\"}.";
            h["PcbLibGenerateFootprint"] = "Generate a footprint in a .PcbLib for a standard package (IPC-7351 nominal): 0402..2512, CHIP, SOIC-n, TSSOP-n, QFP-n, QFN-n, SOT23-n, BGA-n, DIP-n, HEADER-n; paramsJson overrides pitch/span/body/pins. libraryPath may be empty to use the open library; autoGraphics=true (default) draws silkscreen/RefDes/courtyard. Example: {\"libraryPath\": \"C:\\\\MyFootprints.PcbLib\", \"footprintName\": \"MY_0402\", \"package\": \"0402\"}.";
            h["LibInfo"] = "Library inventory: type detection and content counts (.SchLib/.PcbLib/.IntLib/.DbLib). Empty libraryPath describes the open library. Example: {\"libraryPath\": \"C:\\\\MyLibs\\\\Resistors.IntLib\"}.";

            // ---- BOM ----
            h["BomExtract"] = "BOM from all schematics: grouped (value+footprint, quantities) or raw rows with parameters. Example: {\"grouped\": true} or {\"grouped\": false, \"mask\": \"STM32\"}.";
            h["BomExport"] = "Export the BOM to csv|json at path (CSV includes parameter columns). Example: {\"format\": \"csv\", \"path\": \"C:\\\\Projects\\\\MyBoard\\\\bom.csv\"}.";
            h["BomValidate"] = "Validate the BOM: missing footprints, missing values, duplicate designators. No arguments.";
            h["BomCompare"] = "Diff two BOM JSON exports (bom_export format=json): groups added/removed and quantity/designator changes. Example: {\"pathA\": \"C:\\\\a.json\", \"pathB\": \"C:\\\\b.json\"}.";

            // ---- Component database ----
            h["CmpDbTables"] = "List tables of a .DbLib/.SVNDbLib component database. Example: {\"dblibPath\": \"C:\\\\MyLibs\\\\MyDb.DbLib\"}.";
            h["CmpDbQuery"] = "SELECT from a component database table; optional SQL where fragment; returns JSON rows. Example: {\"dblibPath\": \"C:\\\\MyLibs\\\\MyDb.DbLib\", \"table\": \"Resistors\", \"where\": \"Tolerance='1%'\", \"maxRows\": 20}.";
            h["CmpDbAdd"] = "Insert a row into a component database table: valuesJson = {column: value}. Example: {\"dblibPath\": \"C:\\\\MyLibs\\\\MyDb.DbLib\", \"table\": \"Resistors\", \"valuesJson\": \"{\\\"PartNumber\\\":\\\"RC0603FR-0710KL\\\",\\\"Value\\\":\\\"10k\\\"}\"}.";
            h["CmpDbSchema"] = "Column schema (name + type) of a component database table. Example: {\"dblibPath\": \"C:\\\\MyLibs\\\\MyDb.DbLib\", \"table\": \"Resistors\"}.";
            h["CmpDbUpdate"] = "Update rows of a component database table: setJson = {Column: value}, where = SQL WHERE (required). dry_run=true previews the affected count. Example: {\"dblibPath\": \"C:\\\\MyLibs\\\\MyDb.DbLib\", \"table\": \"Resistors\", \"setJson\": \"{\\\"Stock\\\": 0}\", \"where\": \"PartNumber='RC0603FR-0710KL'\", \"dry_run\": true}.";
            h["CmpDbDelete"] = "Delete rows from a component database table by SQL WHERE (required). dry_run=true previews the count. Example: {\"dblibPath\": \"C:\\\\MyLibs\\\\MyDb.DbLib\", \"table\": \"Resistors\", \"where\": \"Value='Obsolete'\", \"dry_run\": true}.";

            // ---- Documentation / web / datasheets ----
            h["DocsSearch"] = "Search the offline Altium documentation cache (TF-IDF); falls back to web results. Example: {\"query\": \"differential pair rules\", \"maxResults\": 5}.";
            h["DocsGetPage"] = "Fetch an altium.com/documentation article into the offline cache and return its text. Example: {\"url\": \"https://www.altium.com/documentation/altium-designer/...\"}.";
            h["DocsAsk"] = "RAG retrieval over the Altium docs cache: most relevant chunks with source URLs — answer from them and cite URLs. Example: {\"question\": \"How do I set a net class clearance rule?\", \"maxChunks\": 6}.";
            h["DocsCrawl"] = "Cache a whole documentation section: fetches linked articles (up to maxPages). Example: {\"sectionUrl\": \"https://www.altium.com/documentation/altium-designer/...\", \"maxPages\": 20}.";
            h["DocsStatus"] = "Offline documentation cache stats. No arguments.";
            h["DocsPrune"] = "Docs cache maintenance: remove cached articles older than N days (negative = clear all, 0 = no-op). Example: {\"olderThanDays\": 30}.";
            h["WebFetch"] = "Fetch any web page as text (scripts/styles stripped). Example: {\"url\": \"https://example.com/page\", \"maxChars\": 12000}.";
            h["WebSearch"] = "Web search (DuckDuckGo): titles + URLs. Example: {\"query\": \"STM32F103C8T6 pinout\", \"maxResults\": 8}.";
            h["DatasheetFetch"] = "Download/extract a PDF datasheet: page count + first pages of text (cached locally). Example: {\"urlOrPath\": \"https://www.ti.com/lit/ds/symlink/...pdf\", \"maxChars\": 8000}.";
            h["DatasheetPinTable"] = "Extract pin-table pages from a PDF datasheet — build the pins JSON for schlib_add_symbol from them. Example: {\"urlOrPath\": \"C:\\\\Datasheets\\\\myic.pdf\", \"maxPages\": 8}.";
            h["DatasheetPinParse"] = "Heuristic first-pass pin extraction from a datasheet PDF: structured {designator, name, type} JSON. Verify before building a symbol. Example: {\"urlOrPath\": \"C:\\\\Datasheets\\\\myic.pdf\", \"maxPages\": 8}.";
            h["CreateSymbolFromDatasheet"] = "One-call datasheet pipeline: extract the pin table from a PDF, add the symbol to a SchLib (empty schLibrary = the currently open library) and optionally generate+link a footprint. Parameters: urlOrPath, symbolName, schLibrary, designator, comment, pcbLibrary, footprintName, package (IPC-7351 name for pcb_lib_generate_footprint), packageParamsJson. Example: {\"urlOrPath\": \"C:\\\\Docs\\\\myic.pdf\", \"symbolName\": \"STM32F103\", \"designator\": \"U1\", \"comment\": \"STM32F103C8T6\", \"pcbLibrary\": \"C:\\\\Libs\\\\My.PcbLib\", \"footprintName\": \"LQFP48\", \"package\": \"LQFP48\"}.";
            h["PdfRead"] = "Read any PDF file (local path or http URL): text page by page with optional page range. Use for datasheets, manuals, application notes, reports. Example: {\"urlOrPath\": \"C:\\\\Docs\\\\manual.pdf\", \"fromPage\": 1, \"toPage\": 5, \"maxChars\": 12000}.";

            // ---- Routing ----
            h["PcbNetTopology"] = "Routing plan input: pads of a net (positions, layers, SMD) + routed segment count. Example: {\"netName\": \"CLK\"}.";
            h["RouteNet"] = "Route a net along waypoints (mm): [[x,y],...] or [[x,y,\"Layer\"],...] with automatic vias on layer changes. Example: {\"netName\": \"CLK\", \"waypoints\": \"[[10,10],[30,10],[30,25]]\", \"width_mm\": 0.25}.";
            h["RouteFanout"] = "Fan out SMD pads of a component: short escape track + via per pad (away from the body). Example: {\"designator\": \"U1\", \"escape_mm\": 2.5, \"viaSize_mm\": 0.8, \"viaHole_mm\": 0.4}.";
            h["PcbLengthReport"] = "Net length report: routed mm, segments, vias, unrouted connections. Example: {\"netName\": \"CLK\"}.";
            h["RouteDiffPair"] = "Create a straight differential pair section on Top: exactly two centerline points, edge-to-edge gap_mm (center spacing = width_mm + gap_mm). No obstacle avoidance, pad snapping or bend support; verify pad escapes, lengths and DRC separately. pairName from pcb_list_diff_pairs. Example: {\"pairName\": \"USB_Diff\", \"waypoints\": \"[[10,10],[40,10]]\", \"width_mm\": 0.2, \"gap_mm\": 0.2}.";
            h["RouteCleanup"] = "Remove zero-length and duplicate (stacked) tracks; optional net filter. Example: {\"net\": \"GND\"} or {} for the whole board.";

            // ---- Agent ----
            h["SkillList"] = "List agent skills (workflow recipes) available in this installation. No arguments.";
            h["SkillRead"] = "Load a skill's full workflow by name. Example: {\"name\": \"route-board\"}.";
            h["MemoryRead"] = "Read agent memory (scope project|global) — design decisions and preferences. Example: {\"scope\": \"project\"}.";
            h["MemoryWrite"] = "Replace agent memory content (scope, content). Example: {\"scope\": \"project\", \"content\": \"Use 0.25 mm min track width.\"}.";
            h["MemoryAppend"] = "Append a note to agent memory (scope, text). Example: {\"scope\": \"project\", \"text\": \"Board is 4-layer, GND on L2.\"}.";

            // ---- Design QA / review ----
            h["DesignHealthReport"] = "One-call design health check: schematic/PCB component counts, BOM issues, unrouted connections (total + per net), compile violations, board size. Start here when asked to review the design. No arguments.";
            h["PcbComponentOverlaps"] = "Detect overlapping PCB components (bounding boxes within a clearance margin). gap_mm: minimum allowed gap (default 0). Example: {\"gap_mm\": 0.5}.";
            h["PcbUnroutedSummary"] = "Unrouted connections grouped per net with counts, most-work-first — use to plan routing order. No arguments.";
            h["PcbBomAlignment"] = "Cross-check schematic BOM vs PCB placement: designators present on only one side and footprint mismatches. No arguments.";
            h["SchPinAudit"] = "Pin audit on a sheet (or all sheets): components with duplicate pin designators or unnamed pins. Example: {\"sheet\": \"Main.SchDoc\"} or {} for all sheets.";

            // ---- Placement & verification ----
            h["PlaceComponents"] = "Place any number of components at ABSOLUTE positions in a single transaction (one undo step). placements = JSON array of {\"designator\":\"R1\",\"x_mm\":..,\"y_mm\":..,\"rotation\":..,\"layer\":\"top\"|\"bottom\"}. rotation/layer omitted to keep current; changing side mirrors the footprint. Prefer over pcb_set_component_position for 2+ parts. dry_run=true validates only. Example: {\"placementsJson\": \"[{\\\"designator\\\":\\\"R1\\\",\\\"x_mm\\\":60,\\\"y_mm\\\":50,\\\"rotation\\\":90},{\\\"designator\\\":\\\"C5\\\",\\\"x_mm\\\":62,\\\"y_mm\\\":50,\\\"layer\\\":\\\"bottom\\\"}]\", \"dry_run\": false}.";
            h["PcbSetComponentPosition"] = "Set ONE component's absolute position/rotation/side on the PCB (single undo step). rotation omit or -1 to keep; layer 'top'|'bottom' to flip side. Returns the final position as Altium reports it. Example: {\"designator\": \"R1\", \"x_mm\": 60, \"y_mm\": 50, \"rotation\": 90, \"layer\": \"top\"}.";
            h["PcbMoveComponents"] = "Move components by a RELATIVE offset from their current position (not absolute). designators = JSON array; dx_mm/dy_mm signed offsets; rotation non-zero sets a new absolute rotation (0 keeps current). Example: {\"designatorsJson\": \"[\\\"R1\\\",\\\"C5\\\"]\", \"dx_mm\": 5, \"dy_mm\": -2}.";
            h["PcbGetSelectedComponents"] = "Currently selected PCB components: designator, comment, footprint, layer, x/y (mm), rotation, pad count. Empty when nothing is selected. No arguments.";
            h["PcbGetComponentPins"] = "Pin geometry of components (designators = JSON array, or current selection when empty): per pad - name, net, absolute x/y, dx/dy (offset from component origin in the rotation-0 frame), rotation, layer, width/height/shape. Predict pad positions for planned placements from dx/dy. Example: {\"designatorsJson\": \"[\\\"U1\\\"]\"}.";
            h["PcbNetConnections"] = "Connectivity for nets touching the given components (or selection): every pad board-wide on those nets + the net's minimum-spanning-tree airline length in mm (shorter = better placement for critical nets). Large plane nets (>maxPadsPerNet pads) return only target pads and skip the airline. Use to plan/score placement. Example: {\"designatorsJson\": \"[\\\"U12\\\",\\\"R42\\\"]\", \"maxPadsPerNet\": 40}.";
            h["PcbCheckPlacement"] = "Verify a placement: checks target components (or selection) against every other component on the same side; close pairs measured with true primitive-to-primitive distance. Reports bounding-box overlaps and pairs closer than clearance_mm. Run after placing - a screenshot is not verification. Example: {\"designatorsJson\": \"[\\\"U12\\\"]\", \"clearance_mm\": 0.15}.";
            h["PcbCheckOrientation"] = "Advisory check: 2-pad passives whose rotation could be improved, scored by per-net airline (MST) length and plane-net return distance. Reports when a different rotation (0/90/180/270) beats the current by >= min_improvement_mm. Geometry only - weigh with judgement (capacitor GND returns matter, pull-ups usually don't). Example: {\"min_improvement_mm\": 0.5}.";

            // ---- Layers / classes ----
            h["PcbSetLayerVisibility"] = "Show/hide PCB layers. layerNames = JSON array of layer names ('Top Layer', 'Bottom Layer', 'Mid-Layer 1', 'Internal Plane 2', 'Mechanical 1', 'Top Overlay', 'Top Paste', 'Top Solder', 'Multi Layer', 'Keep-Out Layer'...). visible=true shows only the listed layers and hides the rest. Example: {\"layerNames\": \"[\\\"Top Layer\\\",\\\"Bottom Layer\\\"]\", \"visible\": true}.";
            h["PcbGetLayerVisibility"] = "Current display state of PCB layers. No arguments returns the common layer set (signal/plane/special/mechanical); layerNames = JSON array queries a subset. Example: {\"layerNames\": \"[\\\"Top Layer\\\",\\\"Mechanical 1\\\"]\"} or {} for all.";
            h["PcbCreateNetClass"] = "Create a net class on the PCB (or extend an existing one with the same name) and add nets to it. netNames = JSON array; missing nets are reported without failing the batch. Example: {\"className\": \"Power\", \"netNames\": \"[\\\"VCC3V3\\\",\\\"VCC5V\\\"]\"}.";

            // ---- Capture ----
            h["PcbCaptureScreenshot"] = "Capture the Altium Designer main window as a PNG and return the file path. viewType 'pcb' (default) or 'sch' focuses that document first; zoomTo = JSON array of designators (PCB only) selects and zooms to them before capture. Example: {\"viewType\": \"pcb\", \"zoomTo\": \"[\\\"U12\\\",\\\"R42\\\"]\"} or {\"viewType\": \"pcb\"}.";

            // ---- End-to-end design workflow ----
            h["PcbSetBoardOutline"] = "Set the PCB board outline to a rectangle (width_mm x height_mm, by default with lower-left at the board origin) or a custom polygon (points = JSON array of [x,y] mm, 3+ vertices). Center and polygon coordinates are offsets in mm from the board origin. Rebuilds the board shape. Example: {\"width_mm\": 60, \"height_mm\": 40} or {\"points\": \"[[0,0],[60,0],[60,40],[0,40]]\"}.";
            h["PcbGetOutlineVertices"] = "Current board outline vertices in absolute mm coordinates (x/y per vertex) - verify after pcb_set_board_outline, accounting for the board origin. No arguments.";
            h["PcbCreateNet"] = "Create a new net on the PCB by name (for pours/test points when the net does not exist). Fails if it already exists. Example: {\"netName\": \"SHIELD\"}.";
            h["PcbAddText"] = "Add silkscreen/overlay text on the PCB: text, x_mm, y_mm, height_mm (TTF, default 1.5), layer (default 'Top Overlay'), rotation (0/90/180/270). Example: {\"text\": \"REV A\", \"x_mm\": 30, \"y_mm\": 20, \"height_mm\": 2}.";
            h["SchAnnotate"] = "Annotate schematic components across all sheets: assign unique sequential designators (R? -> R1, R2, ...). prefix limits to one prefix (e.g. 'R'); reset=true renumbers already-numbered parts in position order. Avoids duplicates. Example: {\"prefix\": \"R\"} or {\"reset\": true}.";
            h["PcbUpdateFromSchematic"] = "Import netlist from the schematic into the PCB: compiles the project, opens the PCB and runs Altium's standard 'Update PCB Document' ECO. On interactive versions a dialog appears - click Validate/Execute there. Verify with list_components / pcb_list_unrouted. No arguments.";

            // ---- Checkpoints (rollback) ----
            h["CheckpointCreate"] = "Snapshot the current project (project file + schematic/PCB/library documents) to a named checkpoint. Create one BEFORE risky edits so checkpoint_restore can roll back. No arguments.";
            h["CheckpointList"] = "List stored project checkpoints: name, file count, project folder. Use the name with checkpoint_restore. No arguments.";
            h["CheckpointRestore"] = "Restore a checkpoint: overwrites the project files on disk with the snapshot and reopens the documents. Destructive - use when a change went wrong. Example: {\"name\": \"20240816_123456_ab12cd\"}.";
            h["CheckpointDelete"] = "Delete a stored checkpoint by name. Example: {\"name\": \"20240816_123456_ab12cd\"}.";

            // ---- Engineering checks ----
            h["PcbCheckSilkscreen"] = "Detect silkscreen (overlay text/tracks) overlapping pads within gap_mm (default 0.1). A classic DFM/fab problem. Returns per-conflict details. Example: {\"gap_mm\": 0.1}.";
            h["PcbRuleCoverage"] = "Design-rule coverage report: every rule with scopes, every net class and whether a rule references it, nets that belong to no class, whether a default 'All' rule exists. Run after rules-setup to confirm each class has explicit clearance/width rules. No arguments.";
            h["PcbNetLengthTarget"] = "Net routed length vs a target (for high-speed length matching): reports delta and whether it is within tolerance; needs_meander_mm when too short. Example: {\"netName\": \"CLK\", \"target_mm\": 40, \"tolerance_mm\": 5}.";
            h["DesignReportExport"] = "Write a readable markdown report of the current design state (project, schematic, PCB, DRC, BOM, rules, unrouted) to the data dir and return the file path. For reviews/handoffs/docs. No arguments.";
            h["SkillReference"] = "Load an engineering reference skill by topic (standards, ipc-2221, e-series, trace-current, calc, impedance, component-selection, dfm, power, high-speed, rules...). Also served as the altium://reference/{topic} MCP resource. Example: {\"topic\": \"standards\"} or {\"topic\": \"impedance\"}.";

            // ---- Rules / DRC (extended) ----
            h["PcbRuleCreateAnnularRing"] = "Create a minimum annular-ring rule (via/pad ring): min_mm (e.g. 0.13), scope1 query. Example: {\"name\": \"Annular_Min\", \"min_mm\": 0.13, \"scope1\": \"All\"}.";
            h["PcbRuleCreateMask"] = "Create a solder-mask expansion rule: expansion_mm (how far the mask opening extends beyond the pad, typical 0.05-0.1), scope1 query. Example: {\"name\": \"Mask_Expansion\", \"expansion_mm\": 0.05, \"scope1\": \"All\"}.";
            h["PcbAddStitchingVias"] = "Add a staggered grid of stitching vias inside every polygon pour on a net (default GND) to tie plane layers and shorten return paths. spacing_mm (default 2.5), via size/hole. Example: {\"net\": \"GND\", \"spacing_mm\": 2.5}.";

            // ---- BOM ----
            h["BomImport"] = "Apply BOM data to the schematic in one batch: dataJson = JSON array of {\"designator\":\"R1\",\"value\":\"10k\",\"footprint\":\"0603\",\"parameters\":{\"MPN\":\"...\"}}. value=comment, footprint=Footprint parameter, parameters=arbitrary. Reports per-row errors. Example: {\"dataJson\": \"[{\\\"designator\\\":\\\"R1\\\",\\\"value\\\":\\\"10k\\\",\\\"parameters\\\":{\\\"MPN\\\":\\\"RC0603FR-0710KL\\\"}}]\"}.";

            // ---- Schematic object editing / hierarchy (extended) ----
            h["SchDeleteObject"] = "Delete schematic objects by kind: wire|bus|net_label|label|text|power|port|junction|component|sheet_symbol|no_erc|parameter_set|compile_mask|bus_entry|all. match filters by text/designator substring (empty = all of that kind), ids = comma-separated UniqueIds. kind=all needs match or ids. Example: {\"kind\": \"wire\", \"ids\": \"ABCD1234\"} or {\"kind\": \"net_label\", \"match\": \"OLD_\"}.";
            h["SchUpdateWire"] = "Replace one wire's geometry by UniqueId (from sch_list_wires): points = JSON array of [x_mm,y_mm]. Example: {\"uniqueId\": \"ABCD1234\", \"points\": \"[[30,40],[50,40]]\"}.";
            h["SchAddText"] = "Add a text frame (note) with a box: text, x_mm, y_mm, width_mm, height_mm. Example: {\"text\": \"Power section\", \"x_mm\": 20, \"y_mm\": 120, \"width_mm\": 40, \"height_mm\": 10}.";
            h["SchAddBus"] = "Add a bus polyline: points = JSON array of [x_mm,y_mm] (2+). Add net labels such as D[0..7] on it separately. Example: {\"points\": \"[[20,40],[80,40]]\"}.";
            h["SchAddBusEntry"] = "Add a bus entry (diagonal stub) at x_mm/y_mm. Example: {\"x_mm\": 50, \"y_mm\": 40}.";
            h["SchAddSheetSymbol"] = "Add a hierarchical sheet symbol referencing a child .SchDoc (symbolName, fileName, x_mm, y_mm, width_mm, height_mm). Use sch_add_sheet_entry for its ports. Example: {\"symbolName\": \"Power\", \"fileName\": \"Power.SchDoc\", \"x_mm\": 40, \"y_mm\": 30}.";
            h["SchAddSheetEntry"] = "Add a hierarchical sheet entry (port) to a sheet symbol: symbolName, entryName, ioType unspecified|input|output|bidirectional, side left|right|top|bottom, distanceFromTop_mm. Example: {\"symbolName\": \"Power\", \"entryName\": \"VCC\", \"ioType\": \"input\", \"side\": \"left\", \"distanceFromTop_mm\": 5}.";
            h["SchAddHierarchicalSheet"] = "Create a child .SchDoc (if missing) and place the matching sheet symbol on the parent sheet in one call: symbolName, fileName, x_mm, y_mm, width_mm, height_mm. Example: {\"symbolName\": \"MCU\", \"fileName\": \"MCU.SchDoc\", \"x_mm\": 60, \"y_mm\": 40}.";
            h["SchAddNoERC"] = "Add a No-ERC directive at x_mm/y_mm (suppresses ERC at that point). kinds optional raw Altium error-kind list (empty = suppress all). Example: {\"x_mm\": 40, \"y_mm\": 50}.";
            h["SchAddCompileMask"] = "Add a compile mask rectangle (excluded from compilation/ERC) between two corners. Example: {\"x1_mm\": 10, \"y1_mm\": 10, \"x2_mm\": 60, \"y2_mm\": 40}.";
            h["SchAddParameterSet"] = "Add a parameter set / directive at x_mm/y_mm: name = directive type (Net Class, Differential Pair, Parameter Set), parametersJson = JSON object of values. Example: {\"name\": \"Net Class\", \"x_mm\": 50, \"y_mm\": 60, \"parametersJson\": \"{\\\"Net Class\\\":\\\"Power\\\"}\"}.";
            h["SchSetFootprint"] = "Set or add the PCB footprint model of a schematic component: designator, footprintName, optional libraryPath. Example: {\"designator\": \"U1\", \"footprintName\": \"LQFP48\", \"libraryPath\": \"C:\\\\Libs\\\\My.PcbLib\"}.";
            h["SchSetSheetSize"] = "Set the drawing sheet size in mm (custom sheet mode). Example: {\"width_mm\": 420, \"height_mm\": 297} for A3.";

            // ---- PCB primitives / selection (extended) ----
            h["PcbAddArc"] = "Add an arc on a layer: center, radius, start/end angle (deg, start=0 end=360 = full circle), width_mm, net. Example: {\"layer\": \"Top Overlay\", \"cx_mm\": 10, \"cy_mm\": 10, \"radius_mm\": 3, \"start_deg\": 0, \"end_deg\": 180, \"width_mm\": 0.2}.";
            h["PcbAddFill"] = "Add a filled rectangle between two corners: layer, x1/y1, x2/y2, net, rotation. Example: {\"layer\": \"Top\", \"x1_mm\": 10, \"y1_mm\": 10, \"x2_mm\": 20, \"y2_mm\": 15, \"net\": \"GND\"}.";
            h["PcbAddRegion"] = "Add a solid region / board cutout: layer, points (3+ [x,y] mm), net, holes (JSON array of polygons [[[x,y],...]]), cutout=true for a board cutout. Example: {\"layer\": \"Top\", \"points\": \"[[0,0],[10,0],[10,10],[0,10]]\", \"net\": \"GND\"} or {\"cutout\": true, \"points\": \"[[20,20],[30,20],[30,30],[20,30]]\"}.";
            h["PcbAddKeepout"] = "Add a keepout region on a layer (no copper/pours inside): layer, points (3+ [x,y] mm). Example: {\"layer\": \"Keep-Out Layer\", \"points\": \"[[40,40],[50,40],[50,50],[40,50]]\"}.";
            h["PcbAddPad"] = "Add a free pad: name, x/y, size_x/size_y, hole_mm (0 = SMD), shape rect|round|octagon, net, rotation, layer top|bottom. Example: {\"name\": \"TP1\", \"x_mm\": 20, \"y_mm\": 30, \"size_x_mm\": 1.5, \"size_y_mm\": 1.5, \"hole_mm\": 0, \"net\": \"GND\"}.";
            h["PcbAddDimension"] = "Add a linear dimension between two points on a drawing layer: layer, x1/y1, x2/y2, optional text override. Example: {\"layer\": \"Mechanical 1\", \"x1_mm\": 0, \"y1_mm\": 0, \"x2_mm\": 50, \"y2_mm\": 0}.";
            h["PcbSetTeardrops"] = "Enable/disable teardrop flags on tracks/vias/pads (optional net). Example: {\"net\": \"GND\", \"enable\": true}.";
            h["PcbSelectPrimitives"] = "Select/deselect primitives by type/net/layer for surgical edits: type = track,via,pad,arc,fill,poly,region,text (comma list), net/layer substrings, include_components=true also selects components. Use pcb_delete_selected / pcb_move_selected afterwards. Example: {\"type\": \"track\", \"net\": \"GND\", \"layer\": \"Top\"}.";
            h["PcbDeleteSelected"] = "Delete every selected PCB object (components are removed with their primitives). Select first with pcb_select_primitives or in Altium.";
            h["PcbMoveSelected"] = "Move all selected PCB objects by dx_mm/dy_mm.";
            h["PcbDeleteComponent"] = "Delete a PCB component and all its primitives by designator. Example: {\"designator\": \"U3\"}.";
            h["PcbPlaceComponent"] = "Place a footprint from a .PcbLib/.IntLib directly on the board (no schematic import): footprintName, libraryPath, x/y, designator, rotation, layer top|bottom, comment. Experimental - verify with pcb_get_component_info. Example: {\"footprintName\": \"RESC0603\", \"libraryPath\": \"C:\\\\Libs\\\\My.PcbLib\", \"x_mm\": 30, \"y_mm\": 20, \"designator\": \"R10\"}.";
            h["PcbSetPad"] = "Edit an existing pad: designator (empty = free pad by name), padName, size_x_mm, size_y_mm, hole_mm (-1 = keep), shape rect|round|octagon, rotation (-1 = keep), layer. Example: {\"designator\": \"U1\", \"padName\": \"1\", \"size_x_mm\": 0.6, \"size_y_mm\": 1.2}.";
            h["PcbRenameNet"] = "Rename a PCB net: oldName, newName (fails if the new name exists). Example: {\"oldName\": \"NetR1_1\", \"newName\": \"RESET\"}.";

            // ---- Layer stack (extended) ----
            h["PcbGetLayerStack"] = "Full physical layer stack: order, kind (signal/plane/dielectric/mechanical), V6 id, copper thickness, dielectric material/height/constant (DielectricIndex for pcb_set_dielectric), plane net, used flags, stack style and drill layer pairs. No arguments.";
            h["PcbAddLayer"] = "Add a signal or plane layer to the stack: layerName (MidLayer1..30 or InternalPlane1..16), kind signal|plane, netName for planes. Example: {\"layerName\": \"MidLayer3\", \"kind\": \"signal\"} or {\"layerName\": \"InternalPlane1\", \"kind\": \"plane\", \"netName\": \"GND\"}.";
            h["PcbRemoveLayer"] = "Remove an inner signal/plane layer from the stack. Example: {\"layerName\": \"MidLayer2\"}.";
            h["PcbSetLayerProperty"] = "Set copper layer properties: layerName, copper_um (0 = keep), newName (empty = keep). Example: {\"layerName\": \"Top Layer\", \"copper_um\": 35}.";
            h["PcbSetDielectric"] = "Set dielectric height/material/Dk by DielectricIndex from pcb_get_layer_stack (0/empty = keep). Example: {\"dielectricIndex\": 0, \"height_mm\": 0.2, \"material\": \"FR-4\", \"dielectricConstant\": 4.2}.";
            h["PcbSetInternalPlaneNet"] = "Assign a net to an internal plane layer: layerName, netName. Example: {\"layerName\": \"InternalPlane1\", \"netName\": \"GND\"}.";
            h["PcbAddLayerPair"] = "Add a drill layer pair (blind/buried via span): lowLayer, highLayer. Example: {\"lowLayer\": \"Top\", \"highLayer\": \"MidLayer1\"}.";
            h["PcbSetStackStyle"] = "Set the layer-stack style: pairs|inside_pairs|buildup|custom. Example: {\"style\": \"pairs\"}.";

            // ---- Classes / differential pairs (extended) ----
            h["PcbCreateComponentClass"] = "Create or extend a component class: className, designators (JSON array). Example: {\"className\": \"ICs\", \"designators\": \"[\\\"U1\\\",\\\"U2\\\"]\"}.";
            h["PcbCreateDiffPair"] = "Define a differential pair (pair object + DifferentialPair class): pairName, posNet, negNet. Route it afterwards with route_diff_pair. Example: {\"pairName\": \"USB\", \"posNet\": \"USB_D+\", \"negNet\": \"USB_D-\"}.";
            h["PcbAddToClass"] = "Add nets/components to an existing class: className, memberNames (JSON array). Example: {\"className\": \"Power\", \"memberNames\": \"[\\\"VCC\\\",\\\"+3V3\\\"]\"}.";
            h["PcbRemoveFromClass"] = "Remove nets/components from a class: className, memberNames (JSON array).";
            h["PcbDeleteClass"] = "Delete an object class by name. Example: {\"className\": \"OldClass\"}.";
            h["PcbClassMembers"] = "List one class: member kind and all members. Example: {\"className\": \"Power\"}.";
            h["PcbDeleteDiffPair"] = "Delete a differential pair definition (pair object and class) by name.";

            // ---- Generic rules (extended) ----
            h["PcbRuleCreate"] = "Create ANY Altium design rule by kind: kind = TRuleKind name without 'eRule_' (Clearance, MaxMinWidth, DifferentialPairsRouting, MaxMinHeight, MaxMinHoleSize, SolderMaskExpansion, PasteMaskExpansion, ComponentClearance, RoutingViaStyle, PowerPlaneClearance, PolygonConnectStyle, LayerPair, HoleToHoleClearance, SilkToSolderMaskClearance, ...), name, scope1, scope2, propsJson (SDK property values; numbers for int properties are mm, use {\"value\":N,\"raw\":true} for raw ints). Example: {\"kind\": \"DifferentialPairsRouting\", \"name\": \"USB_DP\", \"scope1\": \"InDiffPair('USB')\", \"propsJson\": \"{\\\"MinGap\\\":0.2,\\\"PreferredGap\\\":0.25,\\\"MaxGap\\\":0.3}\"}.";
            h["PcbRuleGet"] = "Read every exposed property of one rule (kind, scopes, gap/width/height/mask values). Example: {\"name\": \"Clearance_All\"}.";
            h["PcbRuleSetScopes"] = "Replace the scope expressions of a rule: name, scope1, scope2. Example: {\"name\": \"Clearance_All\", \"scope1\": \"InNetClass('Power')\"}.";
            h["PcbRulesExport"] = "Export all design rules as JSON (kind, scopes, all properties) for backup or replication. No arguments.";

            // ---- Library graphics / 3D (extended) ----
            h["PcbLibAddSilkCourtyard"] = "Add silkscreen outline around the pads, RefDes text and a Mechanical-15 courtyard to a footprint: footprintName, margin_mm, courtyard_mm, optional libraryPath (empty = open library). Example: {\"footprintName\": \"RESC0603\", \"margin_mm\": 0.15, \"courtyard_mm\": 0.25}.";
            h["PcbLibAddGraphics"] = "Add free graphics to a footprint: graphicsJson array of line/rect/circle/arc/fill/text objects with layer and mm coordinates. Example: {\"footprintName\": \"RESC0603\", \"graphicsJson\": \"[{\\\"type\\\":\\\"line\\\",\\\"layer\\\":\\\"Top Overlay\\\",\\\"x1\\\":-1,\\\"y1\\\":0.6,\\\"x2\\\":1,\\\"y2\\\":0.6,\\\"width\\\":0.15}]\"}.";
            h["PcbLibAdd3DBody"] = "Add an extruded 3D body to a footprint over the pad bounds (or explicit length/width): footprintName, height_mm, length_mm, width_mm, optional libraryPath.";
            h["PcbLibAdd3DModel"] = "Embed a STEP/3D model into a footprint: footprintName, modelPath (full .step/.stp), optional libraryPath.";
            h["PcbLibDeleteFootprint"] = "Delete a footprint from a .PcbLib: footprintName, optional libraryPath (empty = open library).";
            h["SchLibAddGraphics"] = "Add graphics to a .SchLib symbol: symbolName, graphicsJson array of line/rect/polyline/arc/text objects in mm. Example: {\"symbolName\": \"STM32\", \"graphicsJson\": \"[{\\\"type\\\":\\\"line\\\",\\\"x1\\\":-5,\\\"y1\\\":0,\\\"x2\\\":5,\\\"y2\\\":0}]\"}.";
            h["SchLibDeleteSymbol"] = "Delete a symbol from a .SchLib: symbolName, optional libraryPath (empty = open library).";

            // ---- Project documents / outputs / variants (extended) ----
            h["ProjectAddDocument"] = "Add an existing document on disk to the current project: fullPath. Example: {\"fullPath\": \"C:\\\\Proj\\\\Sheet2.SchDoc\"}.";
            h["ProjectRemoveDocument"] = "Remove a document from the current project (file stays on disk): fullPath.";
            h["ProjectSetParameter"] = "Set a project parameter stored in the .PrjPcb: name, value. Example: {\"name\": \"Revision\", \"value\": \"B\"}.";
            h["ProjectGetParameters"] = "List all project parameters (name/value) from the .PrjPcb.";
            h["SaveAllDocuments"] = "Save every modified document of the project (and the project file) in one call. No arguments.";
            h["CloseDocument"] = "Close an open document by full path (saves it first when modified). Example: {\"fullPath\": \"C:\\\\Proj\\\\Sheet2.SchDoc\"}.";
            h["PcbExportStep"] = "Export the board as a STEP 3D model: filePath (.step/.stp). No arguments besides the path. Example: {\"filePath\": \"C:\\\\Proj\\\\Outputs\\\\Board.step\"}.";
            h["OutjobCreate"] = "Create/open an output job (.OutJob) next to the project (or at filePath) and return its path. Example: {} or {\"filePath\": \"C:\\\\Proj\\\\Fab.OutJob\"}.";
            h["OutjobAddOutput"] = "Add an output to an output job: output = gerber|nc_drill|odb++|ipc2581|pick_and_place|testpoint|pdf|netlist|bom OR \"Category|PredefinedName\"; outjobPath (empty = AI_Outputs.OutJob), outputDir, name. Example: {\"output\": \"gerber\"}.";
            h["OutjobGenerate"] = "Generate every output of an output job into outputDir (empty = project output folder). Returns per-output status. Example: {\"outjobPath\": \"C:\\\\Proj\\\\AI_Outputs.OutJob\"}.";
            h["OutjobListOutputs"] = "List the outputs configured in an output job (name, description, generator, document, variant).";
            h["PcbExportOutputs"] = "One-call fabrication/assembly export: creates/reuses AI_Outputs.OutJob, adds the requested outputs (comma list gerber,nc_drill,pick_and_place,odb,ipc2581,testpoint,pdf,bom,netlist) and generates them into outputDir. Example: {\"outputDir\": \"C:\\\\Proj\\\\Outputs\", \"outputs\": \"gerber,nc_drill,pick_and_place\"}.";
            h["ProjectAddVariant"] = "Create a project assembly variant: name, description. Example: {\"name\": \"No WiFi\"}.";
            h["ProjectListVariants"] = "List project variants: name, description, is current, component variations (UniqueId, kind, alternate). No arguments.";
            h["VariantAddComponent"] = "Mark a component in a variant: variantName, designator, kind fitted|not_fitted|alternate, alternatePart. Example: {\"variantName\": \"No WiFi\", \"designator\": \"U5\", \"kind\": \"not_fitted\"}.";
            h["ProjectSetVariant"] = "Make a variant the active one: name. Example: {\"name\": \"No WiFi\"}.";
            h["ProjectDeleteVariant"] = "Delete a project variant by name.";
            h["BomExtractVariant"] = "Variant-aware BOM from all schematic sheets with DNP/alternate marks: variantName, grouped (default true). Example: {\"variantName\": \"No WiFi\"}.";
        }
    }
}
