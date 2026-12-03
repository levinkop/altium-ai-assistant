extern alias SDKInterfaces;
using System;
using System.Collections.Generic;
using DXP;
using SCH;

namespace AI.Assistant
{
    /// <summary>
    /// Schematic reading tools. All work through the classic ISch_* API
    /// (SCH.GlobalVars.SchServer) which exists in every Altium version.
    /// Coordinates are reported in millimetres; internal units are 1 mil = 10000 units.
    /// Every public static method with simple parameters is auto-registered as an
    /// MCP tool by <see cref="SdkToolGenerator"/>.
    /// </summary>
    public static partial class AltiumHelper
    {
        // Altium internal coordinates: 1 mil = 10000 internal units (1 unit = 2.54 nm).
        // Delegate to the SDK's own EDP.Utils converters (identical for PCB and SCH),
        // so geometry is written/read in the exact units Altium expects.
        internal static double SchToMM(int units) { return CoordToMMs(units); }
        internal static int MMToSch(double mm) { return MMsToCoord(mm); }

        /// <summary>Returns the schematic server interface or null when not running.</summary>
        internal static ISch_ServerInterface GetSchServer()
        {
            StartSchServer();
            object srv = GetSchServerObject();
            return srv as ISch_ServerInterface;
        }

        /// <summary>
        /// Returns a schematic document. When <paramref name="sheet"/> is empty, the current
        /// document; otherwise the project sheet whose file name matches (case-insensitive).
        /// Opens the first project schematic when nothing is open.
        /// </summary>
        internal static ISch_Document GetSchDocument(string sheet, out string error)
        {
            error = null;
            ISch_ServerInterface srv = GetSchServer();
            if (srv == null) { error = "Schematic server is not running."; return null; }

            ISch_Document doc = null;
            try { doc = ISch_ServerInterfaceHelper.GetCurrentSchDocument(srv); } catch (Exception ex) { LogCatch("GetSchDocument.Current", ex); }

            if (!string.IsNullOrWhiteSpace(sheet))
            {
                string path = FindProjectDocumentPath(sheet, "SCH");
                if (path == null) { error = "Schematic sheet '" + sheet + "' not found in the current project."; return null; }
                if (doc == null || !PathEquals(doc, path))
                {
                    string r = OpenDocument(path);
                    if (ToolResult.From(r).IsError) { error = r; return null; }
                    try { doc = ISch_ServerInterfaceHelper.GetSchDocumentByPath(srv, path); } catch (Exception ex) { LogCatch("GetSchDocument.ByPath", ex); }
                }
                if (doc == null) error = "Could not access schematic document: " + path;
                return doc;
            }

            if (doc == null)
            {
                string first = FirstProjectDocumentOfKind("SCH");
                if (first != null)
                {
                    OpenDocument(first);
                    try { doc = ISch_ServerInterfaceHelper.GetSchDocumentByPath(srv, first); } catch (Exception ex) { LogCatch("GetSchDocument.OpenFirst", ex); }
                }
            }
            if (doc != null)
            {
                var project = GetCurrentProject();
                string path = doc.GetState_DocumentName();
                if (project != null && !string.IsNullOrWhiteSpace(project.DM_ProjectFullPath()) &&
                    (string.IsNullOrWhiteSpace(path) || project.Internal_DM_GetDocumentFromPath(path) == null))
                {
                    error = "The current schematic does not belong to the selected project. Specify the intended sheet.";
                    return null;
                }
            }
            if (doc == null) error = "No schematic document open and none found in the current project.";
            return doc;
        }

        internal static bool PathEquals(ISch_Document doc, string fullPath)
        {
            try
            {
                string name = doc.GetState_DocumentName() ?? "";
                return string.Equals(System.IO.Path.GetFullPath(name), System.IO.Path.GetFullPath(fullPath), StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        internal static string FirstProjectDocumentOfKind(string kind)
        {
            try
            {
                IDXPProject prj = GetCurrentProject();
                if (prj == null) return null;
                int n = prj.DM_LogicalDocumentCount();
                for (int i = 0; i < n; i++)
                {
                    IDXPDocument d = prj.Internal_DM_LogicalDocuments(i) as IDXPDocument;
                    if (d == null) continue;
                    if (string.Equals(d.DM_DocumentKind(), kind, StringComparison.OrdinalIgnoreCase))
                        return d.DM_FullPath();
                }
            }
            catch (Exception ex) { LogCatch("FirstProjectDocumentOfKind", ex); }
            return null;
        }

        internal static string FindProjectDocumentPath(string nameOrFile, string kind)
        {
            try
            {
                IDXPProject prj = GetCurrentProject();
                if (prj == null) return null;
                int n = prj.DM_LogicalDocumentCount();
                string match = null;
                for (int i = 0; i < n; i++)
                {
                    IDXPDocument d = prj.Internal_DM_LogicalDocuments(i) as IDXPDocument;
                    if (d == null) continue;
                    if (!string.Equals(d.DM_DocumentKind(), kind, StringComparison.OrdinalIgnoreCase)) continue;
                    string full = d.DM_FullPath() ?? "";
                    string file = d.DM_FileName() ?? "";
                    if (string.Equals(full, nameOrFile, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(file, nameOrFile, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(System.IO.Path.GetFileName(full), nameOrFile, StringComparison.OrdinalIgnoreCase))
                    {
                        if (match != null && !string.Equals(match, full, StringComparison.OrdinalIgnoreCase)) return null;
                        match = full;
                    }
                }
                return match;
            }
            catch (Exception ex) { LogCatch("FindProjectDocumentPath", ex); }
            return null;
        }

        /// <summary>Iterates schematic objects of the given type inside a container (document/component).</summary>
        internal static void ForEachSchObject(ISch_BasicContainer container, SCH.TObjectId objectId, string logName, Func<ISch_BasicContainer, bool> action)
        {
            ISch_Iterator it = null;
            try
            {
                it = ISch_BasicContainerHelper.SchIterator_Create(container);
                if (it == null) return;
                it.AddFilter_ObjectSet(new SDKInterfaces::SCH.TObjectSet(objectId));
                ISch_BasicContainer obj = ISch_IteratorHelper.FirstSchObject(it);
                while (obj != null)
                {
                    if (!action(obj)) break;
                    obj = ISch_IteratorHelper.NextSchObject(it);
                }
            }
            catch (Exception ex) { LogCatch(logName, ex); }
            finally
            {
                if (it != null)
                {
                    try { ISch_BasicContainerHelper.SchIterator_Destroy(container, ref it); } catch (Exception ex) { Catch.Log(ex); }
                }
            }
        }

        internal static string SchText(ISch_BasicContainer obj)
        {
            try { return obj.GetState_Text() ?? ""; } catch { return ""; }
        }

        internal static string SchDescription(ISch_BasicContainer obj)
        {
            try { return obj.GetState_DescriptionString() ?? ""; } catch { return ""; }
        }

        internal static bool SchLocation(ISch_BasicContainer obj, out double xMm, out double yMm)
        {
            xMm = 0; yMm = 0;
            try
            {
                var g = obj as ISch_GraphicalObject;
                if (g == null) return false;

                // Prefer the public helper accessor: it returns the real stored location
                // for pins/graphics both in library symbols and on sheets. The raw
                // Internal_GetState_Location() may return (0,0) for objects inside a
                // SchLib component, which made sch_lib_get_symbol report 0 coordinates.
                int px = 0, py = 0;
                try
                {
                    DXP.Point pt = ISch_GraphicalObjectHelper.GetState_Location(g);
                    if (pt != null) { px = pt.X; py = pt.Y; }
                }
                catch
                {
                    DXP.IPoint p = g.Internal_GetState_Location();
                    if (p == null) return false;
                    px = p.GetX();
                    py = p.GetY();
                }
                xMm = SchToMM(px);
                yMm = SchToMM(py);
                return true;
            }
            catch { return false; }
        }

        /// <summary>Reads the opposite corner of a rectangle (mm). Uses the public helper accessor.</summary>
        internal static bool SchCorner(ISch_BasicContainer obj, out double xMm, out double yMm)
        {
            xMm = 0; yMm = 0;
            try
            {
                var rect = obj as ISch_Rectangle;
                if (rect == null) return false;
                int px = 0, py = 0;
                try
                {
                    DXP.Point pt = ISch_RectangleHelper.GetState_Corner(rect);
                    if (pt != null) { px = pt.X; py = pt.Y; }
                }
                catch
                {
                    DXP.IPoint p = rect.Internal_GetState_Corner();
                    if (p == null) return false;
                    px = p.GetX();
                    py = p.GetY();
                }
                xMm = SchToMM(px);
                yMm = SchToMM(py);
                return true;
            }
            catch { return false; }
        }

        internal static string SchDesignatorOf(ISch_Component comp)
        {
            try
            {
                ISch_Designator d = ISch_ComponentHelper.GetState_SchDesignator(comp);
                return d == null ? "" : (SchText(d) ?? "");
            }
            catch { return ""; }
        }

        internal static string SchCommentOf(ISch_Component comp)
        {
            try
            {
                ISch_Parameter c = ISch_ComponentHelper.GetState_SchComment(comp);
                return c == null ? "" : (SchText(c) ?? "");
            }
            catch { return ""; }
        }

        /// <summary>Current schematic sheet info: name, size (mm), grid, object counts by type.</summary>
        public static List<Dictionary<string, object>> SchGetSheetInfo(string sheet = null)
        {
            var result = new List<Dictionary<string, object>>();
            ISch_Document doc = GetSchDocument(sheet, out string err);
            if (doc == null)
            {
                result.Add(new Dictionary<string, object> { ["error"] = err });
                return result;
            }

            var info = new Dictionary<string, object>
            {
                ["DocumentName"] = SafeStr(() => doc.GetState_DocumentName()),
                ["SheetSizeX_mm"] = SchToMM(SafeInt(() => doc.GetState_SheetSizeX())),
                ["SheetSizeY_mm"] = SchToMM(SafeInt(() => doc.GetState_SheetSizeY())),
                ["SnapGrid_units"] = SafeInt(() => doc.GetState_SnapGridSize()),
                ["VisibleGrid_units"] = SafeInt(() => doc.GetState_VisibleGridSize()),
                ["Unit_note"] = "Coordinates in mm; internal units = 1 mil = 10000 units"
            };

            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            CountSch(doc, SCH.TObjectId.eSchComponent, counts, "components");
            CountSch(doc, SCH.TObjectId.eWire, counts, "wires");
            CountSch(doc, SCH.TObjectId.eNetLabel, counts, "net_labels");
            CountSch(doc, SCH.TObjectId.ePowerObject, counts, "power_objects");
            CountSch(doc, SCH.TObjectId.ePort, counts, "ports");
            CountSch(doc, SCH.TObjectId.eJunction, counts, "junctions");
            CountSch(doc, SCH.TObjectId.eSheetSymbol, counts, "sheet_symbols");
            CountSch(doc, SCH.TObjectId.eLabel, counts, "text_labels");
            foreach (var kvp in counts) info[kvp.Key] = kvp.Value;

            result.Add(info);
            return result;
        }

        private static void CountSch(ISch_Document doc, SCH.TObjectId id, Dictionary<string, int> counts, string key)
        {
            int n = 0;
            ForEachSchObject(doc, id, "CountSch." + key, o => { n++; return true; });
            counts[key] = n;
        }

        /// <summary>Lists schematic sheets of the current project (name, path, open state).</summary>
        public static List<Dictionary<string, object>> SchListSheets()
        {
            var result = new List<Dictionary<string, object>>();
            try
            {
                IDXPProject prj = GetCurrentProject();
                if (prj == null) return result;
                int n = prj.DM_LogicalDocumentCount();
                for (int i = 0; i < n; i++)
                {
                    IDXPDocument d = prj.Internal_DM_LogicalDocuments(i) as IDXPDocument;
                    if (d == null) continue;
                    if (!string.Equals(d.DM_DocumentKind(), "SCH", StringComparison.OrdinalIgnoreCase)) continue;
                    result.Add(new Dictionary<string, object>
                    {
                        ["Name"] = d.DM_FileName() ?? "",
                        ["FullPath"] = d.DM_FullPath() ?? "",
                        ["IsOpen"] = d.DM_DocumentIsLoaded()
                    });
                }
            }
            catch (Exception ex) { LogCatch("SchListSheets", ex); }
            return result;
        }

        /// <summary>
        /// Lists schematic components on a sheet: designator, comment, library reference,
        /// description, position (mm), orientation, pin count, footprint (first PCB model).
        /// mask filters designator/comment substring (case-insensitive).
        /// </summary>
        public static List<Dictionary<string, object>> SchListComponents(string mask = null, string sheet = null)
        {
            var result = new List<Dictionary<string, object>>();
            ISch_Document doc = GetSchDocument(sheet, out string err);
            if (doc == null)
            {
                result.Add(new Dictionary<string, object> { ["error"] = err });
                return result;
            }

            ForEachSchObject(doc, SCH.TObjectId.eSchComponent, "SchListComponents", obj =>
            {
                var comp = obj as ISch_Component;
                if (comp == null) return true;
                string des = SchDesignatorOf(comp);
                string comment = SchCommentOf(comp);
                if (!string.IsNullOrEmpty(mask)
                    && des.IndexOf(mask, StringComparison.OrdinalIgnoreCase) < 0
                    && (comment ?? "").IndexOf(mask, StringComparison.OrdinalIgnoreCase) < 0)
                    return true;

                SchLocation(comp, out double x, out double y);
                var dict = new Dictionary<string, object>
                {
                    ["Designator"] = des,
                    ["Comment"] = comment,
                    ["LibReference"] = SafeStr(() => comp.GetState_LibReference()),
                    ["DesignItemId"] = SafeStr(() => comp.GetState_DesignItemId()),
                    ["Description"] = SafeStr(() => comp.GetState_ComponentDescription()),
                    ["SourceLibrary"] = SafeStr(() => comp.GetState_SourceLibraryName()),
                    ["X_mm"] = x,
                    ["Y_mm"] = y,
                    ["Orientation"] = SafeInt(() => (int)ISch_ComponentHelper.GetState_Orientation(comp)) * 90,
                    ["Mirrored"] = SafeBool(() => comp.GetState_IsMirrored()),
                    ["PinCount"] = CountChildren(comp, SCH.TObjectId.ePin),
                    ["Footprint"] = FirstFootprintName(comp),
                    ["UniqueId"] = SafeStr(() => comp.GetState_UniqueId())
                };
                result.Add(dict);
                return true;
            });
            return result;
        }

        private static int CountChildren(ISch_Component comp, SCH.TObjectId id)
        {
            int n = 0;
            ForEachSchObject(comp, id, "CountChildren", o => { n++; return true; });
            return n;
        }

        private static string FirstFootprintName(ISch_Component comp)
        {
            string fp = "";
            ForEachSchObject(comp, SCH.TObjectId.eImplementation, "FirstFootprintName", obj =>
            {
                var impl = obj as ISch_Implementation;
                if (impl == null) return true;
                string modelType = "";
                try { modelType = impl.GetState_ModelType() ?? ""; } catch (Exception ex) { Catch.Log(ex); }
                if (modelType.IndexOf("PCB", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    try { fp = impl.GetState_ModelName() ?? ""; } catch (Exception ex) { Catch.Log(ex); }
                    if (!string.IsNullOrEmpty(fp)) return false;
                }
                return true;
            });
            return fp;
        }

        /// <summary>
        /// Full details of one schematic component by designator: parameters, pins
        /// (designator, name, position mm) and PCB model implementations.
        /// </summary>
        public static List<Dictionary<string, object>> SchGetComponent(string designator, string sheet = null)
        {
            var result = new List<Dictionary<string, object>>();
            if (string.IsNullOrWhiteSpace(designator))
            {
                result.Add(new Dictionary<string, object> { ["error"] = "designator is required" });
                return result;
            }
            ISch_Document doc = GetSchDocument(sheet, out string err);
            if (doc == null)
            {
                result.Add(new Dictionary<string, object> { ["error"] = err });
                return result;
            }

            ISch_Component found = null;
            ForEachSchObject(doc, SCH.TObjectId.eSchComponent, "SchGetComponent", obj =>
            {
                var comp = obj as ISch_Component;
                if (comp == null) return true;
                if (string.Equals(SchDesignatorOf(comp), designator, StringComparison.OrdinalIgnoreCase))
                {
                    found = comp;
                    return false;
                }
                return true;
            });

            if (found == null)
            {
                result.Add(new Dictionary<string, object> { ["error"] = "Component '" + designator + "' not found." });
                return result;
            }

            SchLocation(found, out double x, out double y);
            var info = new Dictionary<string, object>
            {
                ["Designator"] = SchDesignatorOf(found),
                ["Comment"] = SchCommentOf(found),
                ["LibReference"] = SafeStr(() => found.GetState_LibReference()),
                ["DesignItemId"] = SafeStr(() => found.GetState_DesignItemId()),
                ["Description"] = SafeStr(() => found.GetState_ComponentDescription()),
                ["SourceLibrary"] = SafeStr(() => found.GetState_SourceLibraryName()),
                ["X_mm"] = x,
                ["Y_mm"] = y,
                ["UniqueId"] = SafeStr(() => found.GetState_UniqueId())
            };

            var pins = new List<Dictionary<string, object>>();
            ForEachSchObject(found, SCH.TObjectId.ePin, "SchGetComponent.Pins", obj =>
            {
                var pin = obj as ISch_Pin;
                if (pin == null) return true;
                SchLocation(pin, out double px, out double py);
                pins.Add(new Dictionary<string, object>
                {
                    ["Designator"] = SafeStr(() => pin.GetState_Designator()),
                    ["Name"] = SafeStr(() => pin.GetState_Name()),
                    ["X_mm"] = px,
                    ["Y_mm"] = py
                });
                return true;
            });
            info["Pins"] = pins;

            var pars = new List<Dictionary<string, object>>();
            ForEachSchObject(found, SCH.TObjectId.eParameter, "SchGetComponent.Params", obj =>
            {
                var par = obj as ISch_Parameter;
                if (par == null) return true;
                string name = SafeStr(() => par.GetState_Name());
                if (string.IsNullOrEmpty(name)) return true;
                pars.Add(new Dictionary<string, object> { ["Name"] = name, ["Value"] = SchText(par) });
                return true;
            });
            info["Parameters"] = pars;

            var models = new List<Dictionary<string, object>>();
            ForEachSchObject(found, SCH.TObjectId.eImplementation, "SchGetComponent.Impl", obj =>
            {
                var impl = obj as ISch_Implementation;
                if (impl == null) return true;
                var model = new Dictionary<string, object>
                {
                    ["ModelType"] = SafeStr(() => impl.GetState_ModelType()),
                    ["ModelName"] = SafeStr(() => impl.GetState_ModelName()),
                    ["IsCurrent"] = SafeBool(() => impl.GetState_IsCurrent())
                };
                var links = new List<Dictionary<string, object>>();
                try
                {
                    int count = impl.GetState_DatafileLinkCount();
                    for (int i = 0; i < count; i++)
                    {
                        var link = impl.Internal_GetState_SchDatafileLink(i) as ISch_ModelDatafileLink;
                        if (link == null) throw new InvalidOperationException("Could not read model data-file link " + i + ".");
                        links.Add(new Dictionary<string, object>
                        {
                            ["EntityName"] = link.GetState_EntityName(),
                            ["Location"] = link.GetState_Location(),
                            ["FileKind"] = link.GetState_FileKind()
                        });
                    }
                }
                catch (Exception ex) { model["error"] = "Model links are incomplete: " + ex.Message; }
                model["DatafileLinks"] = links;
                models.Add(model);
                return true;
            });
            info["Models"] = models;

            result.Add(info);
            return result;
        }

        /// <summary>
        /// Net names used on a sheet, collected from net labels, power objects and ports.
        /// True electrical connectivity requires project compile; use project_compile.
        /// </summary>
        public static List<Dictionary<string, object>> SchListNets(string sheet = null)
        {
            var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            ISch_Document doc = GetSchDocument(sheet, out string err);
            if (doc == null)
            {
                return new List<Dictionary<string, object>> { new Dictionary<string, object> { ["error"] = err } };
            }

            ForEachSchObject(doc, SCH.TObjectId.eNetLabel, "SchListNets.Labels", o => { AddNet(names, SchText(o), "net_label"); return true; });
            ForEachSchObject(doc, SCH.TObjectId.ePowerObject, "SchListNets.Power", o => { AddNet(names, SchText(o), "power"); return true; });
            ForEachSchObject(doc, SCH.TObjectId.ePort, "SchListNets.Ports", o =>
            {
                var port = o as ISch_Port;
                AddNet(names, port == null ? "" : SafeStr(() => port.GetState_Name()), "port");
                return true;
            });

            var result = new List<Dictionary<string, object>>();
            foreach (var kvp in names)
                result.Add(new Dictionary<string, object> { ["Name"] = kvp.Key, ["Sources"] = kvp.Value });
            result.Sort((a, b) => string.Compare((string)a["Name"], (string)b["Name"], StringComparison.OrdinalIgnoreCase));
            return result;
        }

        private static void AddNet(Dictionary<string, string> names, string name, string source)
        {
            if (string.IsNullOrWhiteSpace(name)) return;
            name = name.Trim();
            if (names.TryGetValue(name, out string cur))
            {
                if (!cur.Contains(source)) names[name] = cur + "," + source;
            }
            else names[name] = source;
        }

        /// <summary>
        /// Lists wires on a sheet with all ordered vertices in absolute sheet millimeters.
        /// Geometry read failures are returned explicitly; geometry alone does not prove net connectivity.
        /// </summary>
        public static List<Dictionary<string, object>> SchListWires(string sheet = null, string uniqueId = null)
        {
            var result = new List<Dictionary<string, object>>();
            ISch_Document doc = GetSchDocument(sheet, out string err);
            if (doc == null)
            {
                result.Add(new Dictionary<string, object> { ["error"] = err });
                return result;
            }

            ForEachSchObject(doc, SCH.TObjectId.eWire, "SchListWires", obj =>
            {
                string id = SafeStr(() => obj.GetState_UniqueId());
                if (!string.IsNullOrWhiteSpace(uniqueId) && !string.Equals(id, uniqueId, StringComparison.OrdinalIgnoreCase)) return true;
                var poly = obj as ISch_Polygon;
                int vCount = 0;
                try { vCount = poly == null ? 0 : poly.GetState_VerticesCount(); } catch (Exception ex) { Catch.Log(ex); }
                var item = new Dictionary<string, object>
                {
                    ["VertexCount"] = vCount,
                    ["UniqueId"] = id
                };
                var vertices = new List<Dictionary<string, object>>();
                try
                {
                    if (poly == null || vCount < 2) throw new InvalidOperationException("Wire has no readable polygon geometry.");
                    for (int i = 1; i <= vCount; i++)
                    {
                        var point = poly.Internal_GetState_Vertex(i);
                        if (point == null) throw new InvalidOperationException("Could not read wire vertex " + i + ".");
                        vertices.Add(new Dictionary<string, object>
                        {
                            ["X_mm"] = SchToMM(point.GetX()),
                            ["Y_mm"] = SchToMM(point.GetY())
                        });
                    }
                    item["StartX_mm"] = vertices[0]["X_mm"];
                    item["StartY_mm"] = vertices[0]["Y_mm"];
                    item["EndX_mm"] = vertices[vCount - 1]["X_mm"];
                    item["EndY_mm"] = vertices[vCount - 1]["Y_mm"];
                }
                catch (Exception ex) { item["error"] = "Wire geometry is incomplete: " + ex.Message; }
                item["Vertices"] = vertices;
                result.Add(item);
                return true;
            });
            return result;
        }

        /// <summary>
        /// Searches text-bearing schematic objects (labels, net labels, ports, power objects,
        /// designators) whose text contains the query substring. Returns kind, text, position.
        /// </summary>
        public static List<Dictionary<string, object>> SchFindText(string query, string sheet = null)
        {
            var result = new List<Dictionary<string, object>>();
            if (string.IsNullOrWhiteSpace(query))
            {
                result.Add(new Dictionary<string, object> { ["error"] = "query is required" });
                return result;
            }
            ISch_Document doc = GetSchDocument(sheet, out string err);
            if (doc == null)
            {
                result.Add(new Dictionary<string, object> { ["error"] = err });
                return result;
            }

            void Scan(SCH.TObjectId id, string kind)
            {
                ForEachSchObject(doc, id, "SchFindText." + kind, obj =>
                {
                    string text = kind == "port" && obj is ISch_Port p ? SafeStr(() => p.GetState_Name()) : SchText(obj);
                    if (text.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0) return true;
                    SchLocation(obj, out double x, out double y);
                    result.Add(new Dictionary<string, object>
                    {
                        ["Kind"] = kind,
                        ["Text"] = text,
                        ["X_mm"] = x,
                        ["Y_mm"] = y
                    });
                    return true;
                });
            }

            Scan(SCH.TObjectId.eNetLabel, "net_label");
            Scan(SCH.TObjectId.ePowerObject, "power");
            Scan(SCH.TObjectId.ePort, "port");
            Scan(SCH.TObjectId.eLabel, "label");
            Scan(SCH.TObjectId.eDesignator, "designator");
            return result;
        }

        // ----------------------------------------------------------------- helpers

        internal static string SafeStr(Func<string> get)
        {
            try { return get() ?? ""; } catch { return ""; }
        }

        internal static int SafeInt(Func<int> get)
        {
            try { return get(); } catch { return 0; }
        }

        internal static bool SafeBool(Func<bool> get)
        {
            try { return get(); } catch { return false; }
        }
    }
}
