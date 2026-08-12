using System.Collections.Generic;

namespace AI.Assistant
{
    /// <summary>LLM-facing descriptions for the extended tool catalog (partial).</summary>
    public static partial class SdkToolGenerator
    {
        static partial void AddToolHints(Dictionary<string, string> h)
        {
            // ---- Schematic read ----
            h["SchGetSheetInfo"] = "Current schematic sheet: file, size (mm), grids, object counts (components/wires/labels/ports). Example: {\"sheet\": \"Sheet1.SchDoc\"} or {} for the focused sheet.";
            h["SchListSheets"] = "All schematic sheets of the current project: name, path, open state. No arguments.";
            h["SchListComponents"] = "Schematic components on a sheet: designator, comment, lib reference, footprint, position (mm), pin count. mask filters designator/comment. Example: {\"mask\": \"STM32\", \"sheet\": \"Power.SchDoc\"} or {\"mask\": \"\"} for all.";
            h["SchGetComponent"] = "Full schematic component details: parameters, pins (designator/name/position), models. Example: {\"designator\": \"U1\"} or {\"designator\": \"U1\", \"sheet\": \"Main.SchDoc\"}.";
            h["SchListNets"] = "Net names on a sheet from net labels, power objects and ports (use project_compile for true connectivity). Example: {\"sheet\": \"Main.SchDoc\"} or {} for the focused sheet.";
            h["SchListWires"] = "Wires on a sheet: vertex count, start point (mm), unique id. Example: {\"sheet\": \"Main.SchDoc\"} or {} for the focused sheet.";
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
            h["PcbAddVia"] = "Add a via at (x_mm, y_mm): size_mm pad diameter, hole_mm drill, optional net. Example: {\"x_mm\": 30, \"y_mm\": 20, \"size_mm\": 0.8, \"hole_mm\": 0.4, \"net\": \"GND\"}.";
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
            h["SchLibAddSymbol"] = "Add a symbol to a .SchLib: pins = JSON array of {designator, name, electrical (passive|input|output|io|power|opencollector|openemitter|hiz), side (left|right|top|bottom)}. Body auto-sized. Optional designator (e.g. U1), comment/value, footprint (model name) and pcbLibPath (link the .PcbLib into the symbol); replace=true overwrites a symbol with the same name. The added symbol becomes the current component in the Altium library editor (visible immediately) and Altium's empty default placeholder is removed. libraryPath may be empty to use the open library. Example: {\"libraryPath\": \"C:\\\\MyLib.SchLib\", \"name\": \"MY_IC\", \"pins\": \"[{\\\"designator\\\":\\\"1\\\",\\\"name\\\":\\\"VCC\\\",\\\"electrical\\\":\\\"power\\\",\\\"side\\\":\\\"right\\\"},{\\\"designator\\\":\\\"2\\\",\\\"name\\\":\\\"OUT\\\",\\\"electrical\\\":\\\"output\\\",\\\"side\\\":\\\"right\\\"}]\", \"footprint\": \"SOIC8\"}.";
            h["SchLibApplyPinData"] = "Replace the pins (and re-draw the body) of an existing symbol in a .SchLib - same pins JSON as sch_lib_add_symbol. Use it to upgrade a placeholder symbol once the real pin data is known. Also updates designator/comment/footprint when provided. The updated symbol becomes the current component in the library editor. Example: {\"libraryPath\": \"C:\\\\MyLib.SchLib\", \"name\": \"MY_IC\", \"pins\": \"[{\\\"designator\\\":\\\"1\\\",\\\"name\\\":\\\"VCC\\\",\\\"electrical\\\":\\\"power\\\",\\\"side\\\":\\\"right\\\"}]\"}.";
            h["SchLibGetSymbol"] = "Dump one symbol from a .SchLib: designator, comment, description, footprint model and the full pin list (designator, name, electrical type). Use it to VERIFY a symbol after sch_lib_add_symbol / sch_lib_apply_pin_data / create_symbol_from_datasheet. libraryPath may be empty to use the open library. Example: {\"libraryPath\": \"C:\\\\MyLib.SchLib\", \"name\": \"MY_IC\"}.";
            h["PcbLibListFootprints"] = "List footprints of a .PcbLib: name, pad count, height. libraryPath may be empty to use the open library. Example: {\"libraryPath\": \"C:\\\\MyFootprints.PcbLib\"}.";
            h["PcbLibAddPads"] = "Add a footprint to a .PcbLib from raw pads JSON: {name,x,y,size_x,size_y,hole,shape(rect|round),layer(top|multilayer)} in mm. libraryPath may be empty to use the open library. Example: {\"libraryPath\": \"C:\\\\MyFootprints.PcbLib\", \"footprintName\": \"SOIC8\", \"pads\": \"[{\\\"name\\\":\\\"1\\\",\\\"x\\\":0,\\\"y\\\":0,\\\"size_x\\\":0.6,\\\"size_y\\\":1.5,\\\"hole\\\":0,\\\"shape\\\":\\\"rect\\\",\\\"layer\\\":\\\"multilayer\\\"}]\"}.";
            h["PcbLibGenerateFootprint"] = "Generate a footprint in a .PcbLib for a standard package (IPC-7351 nominal): 0402..2512, CHIP, SOIC-n, TSSOP-n, QFP-n, QFN-n, SOT23-n, BGA-n, DIP-n, HEADER-n; paramsJson overrides pitch/span/body/pins. libraryPath may be empty to use the open library. Example: {\"libraryPath\": \"C:\\\\MyFootprints.PcbLib\", \"footprintName\": \"MY_0402\", \"package\": \"0402\"}.";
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
            h["RouteDiffPair"] = "Route a differential pair along shared waypoints, offset by gap_mm. pairName from pcb_list_diff_pairs. Example: {\"pairName\": \"USB_Diff\", \"waypoints\": \"[[10,10],[40,10]]\", \"width_mm\": 0.2, \"gap_mm\": 0.2}.";
            h["RouteCleanup"] = "Remove zero-length and duplicate (stacked) tracks; optional net filter. Example: {\"net\": \"GND\"} or {} for the whole board.";

            // ---- Agent ----
            h["SkillList"] = "List agent skills (workflow recipes) available in this installation. No arguments.";
            h["SkillRead"] = "Load a skill's full workflow by id. Example: {\"id\": \"route-board\"}.";
            h["MemoryRead"] = "Read agent memory (scope project|global) — design decisions and preferences. Example: {\"scope\": \"project\"}.";
            h["MemoryWrite"] = "Replace agent memory content (scope, content). Example: {\"scope\": \"project\", \"content\": \"Use 0.25 mm min track width.\"}.";
            h["MemoryAppend"] = "Append a note to agent memory (scope, text). Example: {\"scope\": \"project\", \"text\": \"Board is 4-layer, GND on L2.\"}.";

            // ---- Design QA / review ----
            h["DesignHealthReport"] = "One-call design health check: schematic/PCB component counts, BOM issues, unrouted connections (total + per net), compile violations, board size. Start here when asked to review the design. No arguments.";
            h["PcbComponentOverlaps"] = "Detect overlapping PCB components (bounding boxes within a clearance margin). gap_mm: minimum allowed gap (default 0). Example: {\"gap_mm\": 0.5}.";
            h["PcbUnroutedSummary"] = "Unrouted connections grouped per net with counts, most-work-first — use to plan routing order. No arguments.";
            h["PcbBomAlignment"] = "Cross-check schematic BOM vs PCB placement: designators present on only one side and footprint mismatches. No arguments.";
            h["SchPinAudit"] = "Pin audit on a sheet (or all sheets): components with duplicate pin designators or unnamed pins. Example: {\"sheet\": \"Main.SchDoc\"} or {} for all sheets.";
        }
    }
}
