extern alias SDKInterfaces;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DXP;
using SCH;

namespace AI.Assistant
{
    /// <summary>
    /// Schematic object editing beyond simple placement: deleting/updating existing
    /// objects (wires, labels, ports, junctions, components), text and graphics,
    /// buses, hierarchical sheet symbols/entries, ERC directives and footprint models.
    /// Every public static method with simple parameters is auto-registered as an MCP
    /// tool by <see cref="SdkToolGenerator"/>.
    /// </summary>
    public static partial class AltiumHelper
    {
        // ------------------------------------------------------------------ helpers

        private static SCH.TObjectId? SchKindOf(string kind)
        {
            switch ((kind ?? "").Trim().ToLowerInvariant())
            {
                case "wire": return SCH.TObjectId.eWire;
                case "bus": return SCH.TObjectId.eBus;
                case "net_label": case "netlabel": return SCH.TObjectId.eNetLabel;
                case "label": case "text_label": return SCH.TObjectId.eLabel;
                case "text": case "text_frame": case "note": return SCH.TObjectId.eTextFrame;
                case "power": case "power_port": return SCH.TObjectId.ePowerObject;
                case "port": return SCH.TObjectId.ePort;
                case "junction": return SCH.TObjectId.eJunction;
                case "component": return SCH.TObjectId.eSchComponent;
                case "sheet_symbol": case "sheetsymbol": return SCH.TObjectId.eSheetSymbol;
                case "no_erc": case "noerc": return SCH.TObjectId.eNoERC;
                case "parameter_set": case "parameterset": case "directive": return SCH.TObjectId.eParameterSet;
                case "compile_mask": case "compilemask": return SCH.TObjectId.eCompileMask;
                case "bus_entry": case "busentry": return SCH.TObjectId.eBusEntry;
                default: return null;
            }
        }

        private static string SchMatchText(ISch_BasicContainer obj)
        {
            if (obj is ISch_Component comp) return SchDesignatorOf(comp) + "|" + SchCommentOf(comp);
            if (obj is ISch_Port port) return SafeStr(() => port.GetState_Name());
            return SchText(obj);
        }

        private static List<ISch_BasicContainer> CollectSchObjects(ISch_Document doc, SCH.TObjectId id,
            string match, HashSet<string> ids)
        {
            var found = new List<ISch_BasicContainer>();
            ForEachSchObject(doc, id, "SchDeleteObject." + id, obj =>
            {
                if (ids != null && ids.Count > 0)
                {
                    string uid = SafeStr(() => obj.GetState_UniqueId());
                    if (uid != null && ids.Contains(uid)) found.Add(obj);
                    return true;
                }
                if (!string.IsNullOrEmpty(match))
                {
                    string text = SchMatchText(obj) ?? "";
                    if (text.IndexOf(match, StringComparison.OrdinalIgnoreCase) < 0
                        && !string.Equals(SafeStr(() => obj.GetState_UniqueId()), match, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                found.Add(obj);
                return true;
            });
            return found;
        }

        private static HashSet<string> ParseIds(string ids)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(ids)) return set;
            foreach (string part in ids.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
                set.Add(part.Trim());
            return set;
        }

        private static void SchRemoveObjects(ISch_Document doc, IEnumerable<ISch_BasicContainer> objects)
        {
            foreach (ISch_BasicContainer obj in objects)
            {
                try
                {
                    ISch_BasicContainerHelper.RemoveSchObject(doc, obj);
                }
                catch (Exception ex) { LogCatch("SchRemoveObjects", ex); }
            }
            SchRefreshDoc(doc);
        }

        // ------------------------------------------------------------------ delete / update

        /// <summary>
        /// Deletes schematic objects of one kind. kind: wire|bus|net_label|label|text|power|
        /// port|junction|component|sheet_symbol|no_erc|parameter_set|compile_mask|bus_entry|all.
        /// match: text/designator substring (empty = every object of the kind). ids: optional
        /// comma-separated UniqueIds (from sch_list_wires / sch_find_text) - takes precedence.
        /// kind=all requires match or ids so a sheet cannot be wiped accidentally.
        /// </summary>
        public static string SchDeleteObject(string kind, string match = null, string ids = null, string sheet = null)
        {
            if (string.IsNullOrWhiteSpace(kind)) return "Error: kind is required.";
            HashSet<string> idSet = ParseIds(ids);
            bool all = string.Equals(kind.Trim(), "all", StringComparison.OrdinalIgnoreCase);
            if (all && string.IsNullOrWhiteSpace(match) && idSet.Count == 0)
                return "Error: deleting everything requires a match filter or explicit ids.";

            ISch_Document doc = GetSchDocument(sheet, out string err);
            if (doc == null) return "Error: " + err;

            if (all)
            {
                var kinds = new[]
                {
                    SCH.TObjectId.eWire, SCH.TObjectId.eBus, SCH.TObjectId.eNetLabel,
                    SCH.TObjectId.eLabel, SCH.TObjectId.eTextFrame, SCH.TObjectId.ePowerObject,
                    SCH.TObjectId.ePort, SCH.TObjectId.eJunction, SCH.TObjectId.eSheetSymbol,
                    SCH.TObjectId.eNoERC, SCH.TObjectId.eParameterSet, SCH.TObjectId.eCompileMask,
                    SCH.TObjectId.eBusEntry
                };
                int total = 0;
                foreach (SCH.TObjectId id in kinds)
                {
                    var found = CollectSchObjects(doc, id, match, idSet);
                    total += found.Count;
                    SchRemoveObjects(doc, found);
                }
                return "Deleted " + total + " object(s) matching '" + match + "'.";
            }

            SCH.TObjectId? objectId = SchKindOf(kind);
            if (objectId == null) return "Error: unknown kind '" + kind + "'.";
            var victims = CollectSchObjects(doc, objectId.Value, match, idSet);
            if (victims.Count == 0) return "No matching " + kind + " objects found; nothing deleted.";
            SchRemoveObjects(doc, victims);
            return "Deleted " + victims.Count + " " + kind + " object(s).";
        }

        /// <summary>
        /// Replaces the geometry of one wire (found by UniqueId from sch_list_wires).
        /// points: JSON array of [x_mm, y_mm] pairs (2+). The old wire is removed and a new
        /// one is added in its place (net labels/junctions are not moved).
        /// </summary>
        public static string SchUpdateWire(string uniqueId, string points, string sheet = null)
        {
            if (string.IsNullOrWhiteSpace(uniqueId)) return "Error: uniqueId is required.";
            var a = new Dictionary<string, object> { ["points"] = points, ["sheet"] = sheet };
            List<double[]> pts = ParsePoints(a);
            if (pts == null || pts.Count < 2) return "Error: points must be a JSON array of at least 2 [x,y] pairs (mm).";

            ISch_Document doc = GetSchDocument(sheet, out string err);
            if (doc == null) return "Error: " + err;

            ISch_BasicContainer target = null;
            ForEachSchObject(doc, SCH.TObjectId.eWire, "SchUpdateWire.Find", obj =>
            {
                if (string.Equals(SafeStr(() => obj.GetState_UniqueId()), uniqueId, StringComparison.OrdinalIgnoreCase))
                {
                    target = obj;
                    return false;
                }
                return true;
            });
            if (target == null) return "Error: wire '" + uniqueId + "' not found on the sheet.";

            try
            {
                var poly = target as ISch_Polygon;
                if (poly == null) return "Error: target wire has no polygon geometry.";
                ModifySchObject(target, () => SetSchVertices(poly, pts));
                SchRefreshDoc(doc);
                return "Updated wire '" + uniqueId + "' (" + pts.Count + " verified vertices).";
            }
            catch (Exception ex) { return "Error: updating wire failed; inspect its current geometry: " + ex.Message; }
        }

        // ------------------------------------------------------------------ text / graphics

        /// <summary>
        /// Adds a text frame (note) on a sheet at (x_mm, y_mm) with the given box size.
        /// width_mm/height_mm define the frame; word wrap is enabled.
        /// </summary>
        public static string SchAddText(string text, double x_mm, double y_mm, double width_mm = 40, double height_mm = 15, string sheet = null)
        {
            if (string.IsNullOrWhiteSpace(text)) return "Error: text is required.";
            if (width_mm <= 0 || height_mm <= 0) return "Error: width_mm and height_mm must be positive.";
            ISch_Document doc = GetSchDocument(sheet, out string err);
            if (doc == null) return "Error: " + err;

            try
            {
                var tf = (ISch_TextFrame)SchCreate(SCH.TObjectId.eTextFrame);
                tf.SetState_Text(text);
                SchSetLocation(tf, x_mm, y_mm);
                ((ISch_Rectangle)tf).SetState_Corner(SchPoint(x_mm + width_mm, y_mm + height_mm));
                try { tf.SetState_WordWrap(true); } catch (Exception ex) { Catch.Log(ex); }
                try { tf.SetState_FontId(SafeInt(() => doc.GetState_SystemFont())); } catch (Exception ex) { Catch.Log(ex); }
                SchAddToDoc(doc, tf);
                return "Added text frame (" + text.Length + " chars) at (" + x_mm + ", " + y_mm + ") mm.";
            }
            catch (Exception ex) { return "Error: " + ex.Message; }
        }

        /// <summary>Adds a bus polyline. points: JSON array of [x_mm, y_mm] pairs (2+).</summary>
        public static string SchAddBus(string points, string sheet = null)
        {
            var a = new Dictionary<string, object> { ["points"] = points, ["sheet"] = sheet };
            List<double[]> pts = ParsePoints(a);
            if (pts == null || pts.Count < 2) return "Error: points must be a JSON array of at least 2 [x,y] pairs (mm).";
            ISch_Document doc = GetSchDocument(sheet, out string err);
            if (doc == null) return "Error: " + err;
            try
            {
                var bus = (ISch_Bus)SchCreate(SCH.TObjectId.eBus);
                var poly = (ISch_Polygon)bus;
                SetSchVertices(poly, pts);
                SchAddToDoc(doc, bus);
                return "Added bus with " + pts.Count + " vertices.";
            }
            catch (Exception ex) { return "Error: " + ex.Message; }
        }

        /// <summary>Adds a bus entry (diagonal short segment) at (x_mm, y_mm).</summary>
        public static string SchAddBusEntry(double x_mm, double y_mm, double size_mm = 2.54, string sheet = null)
        {
            ISch_Document doc = GetSchDocument(sheet, out string err);
            if (doc == null) return "Error: " + err;
            try
            {
                var entry = (ISch_BusEntry)SchCreate(SCH.TObjectId.eBusEntry);
                SchSetLocation(entry, x_mm, y_mm);
                entry.SetState_Corner(SchPoint(x_mm + size_mm, y_mm + size_mm));
                SchAddToDoc(doc, entry);
                return "Added bus entry at (" + x_mm + ", " + y_mm + ") mm.";
            }
            catch (Exception ex) { return "Error: " + ex.Message; }
        }

        // ------------------------------------------------------------------ hierarchy

        /// <summary>
        /// Adds a sheet symbol (hierarchical block) referencing a schematic file.
        /// symbolName is the block name shown on the parent sheet, fileName the child
        /// .SchDoc (name only or full path). Optional port entries are added with
        /// sch_add_sheet_entry. Example: {"symbolName": "Power", "fileName": "Power.SchDoc",
        /// "x_mm": 40, "y_mm": 30}.
        /// </summary>
        public static string SchAddSheetSymbol(string symbolName, string fileName, double x_mm, double y_mm, double width_mm = 30, double height_mm = 20, string sheet = null)
        {
            if (string.IsNullOrWhiteSpace(symbolName)) return "Error: symbolName is required.";
            if (string.IsNullOrWhiteSpace(fileName)) return "Error: fileName is required (child .SchDoc).";
            if (width_mm <= 0 || height_mm <= 0) return "Error: width_mm and height_mm must be positive.";
            ISch_Document doc = GetSchDocument(sheet, out string err);
            if (doc == null) return "Error: " + err;

            try
            {
                var sym = (ISch_SheetSymbol)SchCreate(SCH.TObjectId.eSheetSymbol);
                SchSetLocation(sym, x_mm, y_mm);
                ((ISch_Rectangle)sym).SetState_Corner(SchPoint(x_mm + width_mm, y_mm + height_mm));

                object nameObj = sym.Internal_GetState_SchSheetName();
                var nameText = nameObj as ISch_BasicContainer;
                if (nameText != null)
                {
                    nameText.SetState_Text(symbolName);
                    try { ((ISch_GraphicalObject)nameText).SetState_Location(SchPoint(x_mm, y_mm + height_mm + 1)); }
                    catch (Exception ex) { Catch.Log(ex); }
                }
                object fileObj = sym.Internal_GetState_SchSheetFileName();
                var fileText = fileObj as ISch_BasicContainer;
                if (fileText != null)
                {
                    fileText.SetState_Text(fileName);
                    try { ((ISch_GraphicalObject)fileText).SetState_Location(SchPoint(x_mm, y_mm - 2)); }
                    catch (Exception ex) { Catch.Log(ex); }
                }

                SchAddToDoc(doc, sym);
                return "Added sheet symbol '" + symbolName + "' -> " + fileName + " at (" + x_mm + ", " + y_mm + ") mm.";
            }
            catch (Exception ex) { return "Error: " + ex.Message; }
        }

        /// <summary>
        /// Adds a sheet entry (hierarchical port) to the sheet symbol whose name matches
        /// symbolName. ioType: unspecified|input|output|bidirectional. side: left|right|top|bottom.
        /// distanceFromTop_mm positions the entry along the symbol edge.
        /// </summary>
        public static string SchAddSheetEntry(string symbolName, string entryName, string ioType = "unspecified", string side = "left", double distanceFromTop_mm = 5, string sheet = null)
        {
            if (string.IsNullOrWhiteSpace(symbolName)) return "Error: symbolName is required.";
            if (string.IsNullOrWhiteSpace(entryName)) return "Error: entryName is required.";
            if (!TryPortIo(ioType, out TPortIO io)) return "Error: ioType must be unspecified, input, output or bidirectional.";
            if (!Enum.TryParse("e" + (side ?? "left").Trim() + "Side", true, out TLeftRightSide entrySide))
                return "Error: side must be left, right, top or bottom.";
            if (double.IsNaN(distanceFromTop_mm) || double.IsInfinity(distanceFromTop_mm) || distanceFromTop_mm < 0)
                return "Error: distanceFromTop_mm must be finite and nonnegative.";
            ISch_Document doc = GetSchDocument(sheet, out string err);
            if (doc == null) return "Error: " + err;

            ISch_SheetSymbol symbol = null;
            ForEachSchObject(doc, SCH.TObjectId.eSheetSymbol, "SchAddSheetEntry.Find", obj =>
            {
                var sym = obj as ISch_SheetSymbol;
                if (sym == null) return true;
                object nameObj = sym.Internal_GetState_SchSheetName();
                string name = nameObj == null ? "" : SchText(nameObj as ISch_BasicContainer);
                if (string.Equals(name, symbolName, StringComparison.OrdinalIgnoreCase))
                {
                    symbol = sym;
                    return false;
                }
                return true;
            });
            if (symbol == null) return "Error: sheet symbol '" + symbolName + "' not found.";

            try
            {
                var entry = (ISch_SheetEntry)SchCreate(SCH.TObjectId.eSheetEntry);
                entry.SetState_Name(entryName);
                entry.SetState_IOType((int)io);
                entry.SetState_Side((int)entrySide);
                entry.SetState_DistanceFromTop(MMToSch(distanceFromTop_mm));

                ISch_BasicContainerHelper.AddSchObject(symbol, entry);
                SchRefreshDoc(doc);
                return "Added sheet entry '" + entryName + "' to '" + symbolName + "' (" + ioType + ", " + side + ").";
            }
            catch (Exception ex) { return "Error: " + ex.Message; }
        }

        /// <summary>
        /// Creates a child schematic sheet (if needed) and places the matching sheet symbol
        /// on the parent sheet - one call for building project hierarchy. fileName may be a
        /// bare name ("Power.SchDoc"); it is created next to the parent sheet.
        /// </summary>
        public static string SchAddHierarchicalSheet(string symbolName, string fileName, double x_mm, double y_mm,
            double width_mm = 30, double height_mm = 20, string sheet = null)
        {
            if (string.IsNullOrWhiteSpace(symbolName)) return "Error: symbolName is required.";
            if (string.IsNullOrWhiteSpace(fileName)) return "Error: fileName is required.";
            ISch_Document parent = GetSchDocument(sheet, out string err);
            if (parent == null) return "Error: " + err;
            string parentPath = SafeStr(() => parent.GetState_DocumentName());
            if (string.IsNullOrWhiteSpace(parentPath)) return "Error: could not resolve the parent sheet path.";

            string childPath;
            try
            {
                if (Path.IsPathRooted(fileName)) childPath = fileName;
                else
                {
                    string dir = Path.GetDirectoryName(parentPath);
                    childPath = Path.Combine(dir ?? "", fileName);
                }
                if (string.IsNullOrEmpty(Path.GetExtension(childPath))) childPath += ".SchDoc";
            }
            catch (Exception ex) { return "Error: invalid fileName: " + ex.Message; }

            string created = CreateSchematicSheet(childPath);
            if (ToolResult.From(created).IsError) return created;

            // CreateSchematicSheet focused the child; re-open the parent and place the symbol there.
            ISch_Document parentDoc = GetSchDocument(parentPath, out err);
            if (parentDoc == null) return "Error: child sheet created but the parent sheet could not be reopened: " + err;
            string reference = MakeSheetReference(parentPath, childPath);
            string placed = SchAddSheetSymbol(symbolName, reference, x_mm, y_mm, width_mm, height_mm, parentPath);
            return placed.StartsWith("Error", StringComparison.OrdinalIgnoreCase)
                ? placed
                : "Created " + childPath + " and placed sheet symbol '" + symbolName + "' on " + Path.GetFileName(parentPath) + ".";
        }

        private static string MakeSheetReference(string parentPath, string childPath)
        {
            string parentDirectory = Path.GetDirectoryName(Path.GetFullPath(parentPath));
            var parentUri = new Uri(parentDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar);
            var childUri = new Uri(Path.GetFullPath(childPath));
            if (!string.Equals(parentUri.Scheme, childUri.Scheme, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(parentUri.Host, childUri.Host, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(Path.GetPathRoot(parentUri.LocalPath), Path.GetPathRoot(childUri.LocalPath), StringComparison.OrdinalIgnoreCase))
                return Path.GetFullPath(childPath);
            return Uri.UnescapeDataString(parentUri.MakeRelativeUri(childUri).ToString()).Replace('/', Path.DirectorySeparatorChar);
        }

        // ------------------------------------------------------------------ ERC / directives

        /// <summary>
        /// Adds a No-ERC directive at (x_mm, y_mm). kinds: optional raw error-kind list
        /// (Altium's suppress string); empty = suppress all checks at that point.
        /// </summary>
        public static string SchAddNoERC(double x_mm, double y_mm, string kinds = null, string sheet = null)
        {
            ISch_Document doc = GetSchDocument(sheet, out string err);
            if (doc == null) return "Error: " + err;
            try
            {
                var noErc = (ISch_NoERC)SchCreate(SCH.TObjectId.eNoERC);
                SchSetLocation(noErc, x_mm, y_mm);
                if (string.IsNullOrWhiteSpace(kinds)) noErc.SetSuppressAll(true);
                else
                {
                    noErc.SetSuppressAll(false);
                    noErc.SetStrErrorKindSetToSuppress(kinds);
                }
                SchAddToDoc(doc, noErc);
                return "Added No-ERC directive at (" + x_mm + ", " + y_mm + ") mm"
                    + (string.IsNullOrWhiteSpace(kinds) ? " (suppress all)." : ".");
            }
            catch (Exception ex) { return "Error: " + ex.Message; }
        }

        /// <summary>Adds a compile mask rectangle (excluded from compilation/ERC).</summary>
        public static string SchAddCompileMask(double x1_mm, double y1_mm, double x2_mm, double y2_mm, string sheet = null)
        {
            ISch_Document doc = GetSchDocument(sheet, out string err);
            if (doc == null) return "Error: " + err;
            try
            {
                var mask = (ISch_CompileMask)SchCreate(SCH.TObjectId.eCompileMask);
                SchSetLocation(mask, x1_mm, y1_mm);
                ((ISch_Rectangle)mask).SetState_Corner(SchPoint(x2_mm, y2_mm));
                SchAddToDoc(doc, mask);
                return "Added compile mask from (" + x1_mm + ", " + y1_mm + ") to (" + x2_mm + ", " + y2_mm + ") mm.";
            }
            catch (Exception ex) { return "Error: " + ex.Message; }
        }

        /// <summary>
        /// Adds a parameter set / directive at (x_mm, y_mm). name is the directive type
        /// (e.g. "Net Class", "Differential Pair", "Parameter Set"), parametersJson is a
        /// JSON object of name/value pairs. Example: {"name": "Net Class",
        /// "parametersJson": "{\"Net Class\":\"Power\"}"}.
        /// </summary>
        public static string SchAddParameterSet(string name, double x_mm, double y_mm, string parametersJson = null, string sheet = null)
        {
            if (string.IsNullOrWhiteSpace(name)) return "Error: name is required.";
            ISch_Document doc = GetSchDocument(sheet, out string err);
            if (doc == null) return "Error: " + err;

            Dictionary<string, object> values = null;
            if (!string.IsNullOrWhiteSpace(parametersJson))
            {
                try { values = Newtonsoft.Json.JsonConvert.DeserializeObject<Dictionary<string, object>>(parametersJson); }
                catch (Exception ex) { return "Error: parametersJson parse failed: " + ex.Message; }
            }

            try
            {
                var set = (ISch_ParameterSet)SchCreate(SCH.TObjectId.eParameterSet);
                SchSetLocation(set, x_mm, y_mm);
                try { set.SetState_Name(name); } catch (Exception ex) { Catch.Log(ex); }
                int added = 0;
                if (values != null)
                {
                    foreach (var kvp in values)
                    {
                        var par = (ISch_Parameter)SchCreate(SCH.TObjectId.eParameter);
                        par.SetState_Name(kvp.Key);
                        par.SetState_Text(kvp.Value == null ? "" : Convert.ToString(kvp.Value, System.Globalization.CultureInfo.InvariantCulture));
                        try { par.SetState_ShowName(true); } catch (Exception ex) { Catch.Log(ex); }
                        ISch_BasicContainerHelper.AddSchObject(set, par);
                        added++;
                    }
                }
                SchAddToDoc(doc, set);
                return "Added directive '" + name + "' at (" + x_mm + ", " + y_mm + ") mm with " + added + " parameter(s).";
            }
            catch (Exception ex) { return "Error: " + ex.Message; }
        }

        // ------------------------------------------------------------------ models / sheet

        /// <summary>
        /// Sets (or adds) the PCB footprint model of a schematic component. footprintName is
        /// the footprint pattern; libraryPath is optional (informational/full .PcbLib path).
        /// </summary>
        public static string SchSetFootprint(string designator, string footprintName, string libraryPath = null, string sheet = null)
        {
            if (string.IsNullOrWhiteSpace(designator)) return "Error: designator is required.";
            if (string.IsNullOrWhiteSpace(footprintName)) return "Error: footprintName is required.";
            ISch_Document doc = GetSchDocument(sheet, out string err);
            if (doc == null) return "Error: " + err;
            ISch_Component comp = SchFindComponent(doc, designator);
            if (comp == null) return "Error: component '" + designator + "' not found.";

            try
            {
                ISch_Implementation impl = null;
                ForEachSchObject(comp, SCH.TObjectId.eImplementation, "SchSetFootprint.Find", obj =>
                {
                    var candidate = obj as ISch_Implementation;
                    if (candidate == null) return true;
                    string type = SafeStr(() => candidate.GetState_ModelType());
                    if (string.Equals(type, "PCBLIB", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(type, "FOOTPRINT", StringComparison.OrdinalIgnoreCase))
                    {
                        impl = candidate;
                        return false;
                    }
                    return true;
                });
                if (impl == null)
                {
                    impl = comp.Internal_AddSchImplementation() as ISch_Implementation;
                    if (impl == null) return "Error: could not add a model to '" + designator + "'.";
                }
                ModifySchObject(impl, () =>
                {
                    ConfigureFootprintModel(impl, footprintName, libraryPath);
                });

                SchRefreshDoc(doc);
                return "Set footprint of " + designator + " to '" + footprintName + "'"
                    + (string.IsNullOrWhiteSpace(libraryPath) ? "." : " (" + libraryPath + ").");
            }
            catch (Exception ex) { return "Error: " + ex.Message; }
        }

        private static void ConfigureFootprintModel(ISch_Implementation impl, string footprintName, string libraryPath)
        {
            impl.SetState_ModelType("PCBLIB");
            impl.SetState_ModelName(footprintName);
            impl.SetState_IsCurrent(true);
            impl.SetState_UseComponentLibrary(false);
            if (!string.IsNullOrWhiteSpace(libraryPath))
            {
                impl.ClearAllDatafileLinks();
                impl.AddDataFileLink(footprintName, libraryPath, "PCBLIB");
            }
        }

        /// <summary>Sets the drawing sheet size (mm) for custom-sheet mode.</summary>
        public static string SchSetSheetSize(double width_mm, double height_mm, string sheet = null)
        {
            if (width_mm <= 0 || height_mm <= 0) return "Error: width_mm and height_mm must be positive.";
            ISch_Document doc = GetSchDocument(sheet, out string err);
            if (doc == null) return "Error: " + err;
            try
            {
                ModifySchObject(doc, () =>
                {
                    doc.SetState_UseCustomSheet(true);
                    doc.SetState_CustomX(MMToSch(width_mm));
                    doc.SetState_CustomY(MMToSch(height_mm));
                });
                SchRefreshDoc(doc);
                return "Set sheet size to " + width_mm + " x " + height_mm + " mm.";
            }
            catch (Exception ex) { return "Error: " + ex.Message; }
        }
    }
}
