extern alias SDKInterfaces;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using DXP;
using PCB;
using SCH;

namespace AI.Assistant
{
    /// <summary>
    /// Library tools: create/list SchLib symbols and PcbLib footprints, add
    /// symbols/footprints, parametric footprint generation (IPC-7351 heuristics).
    /// </summary>
    public static partial class AltiumHelper
    {
        // ------------------------------------------------------------------ SchLib

        /// <summary>Creates a new schematic library (.SchLib) at fullPath and opens it.</summary>
        public static string CreateSchLibrary(string fullPath)
        {
            return CreateDocumentFile(fullPath, "SCHLIB");
        }

        /// <summary>
        /// Resolves a schematic-library reference to a live ISch_Lib.
        /// <paramref name="libraryPath"/> may be a full path, a file name that matches an
        /// open library document, or empty (use the currently open/focused library).
        /// When the library is already open in Altium its live object is used so edits
        /// stay in sync with the editor. <paramref name="savePath"/> is the disk path the
        /// library should be saved to ("" when only a free/unsaved document is available).
        /// </summary>
        private static ISch_Lib GetSchLibrary(string libraryPath, out string error, out string savePath)
        {
            error = null;
            savePath = null;
            ISch_ServerInterface srv = GetSchServer();
            if (srv == null) { error = "Schematic server is not running."; return null; }

            if (string.IsNullOrWhiteSpace(libraryPath))
            {
                ISch_Lib focused = GetFocusedSchLibrary(srv);
                if (focused != null)
                {
                    savePath = LibraryDocFullPath("SCHLIB");
                    if (!System.IO.File.Exists(savePath)) savePath = null;
                    return focused;
                }
                error = "No schematic library is open. Open a .SchLib (or create one with create_sch_library) and retry.";
                return null;
            }

            if (System.IO.File.Exists(libraryPath))
            {
                ISch_Lib live = GetOpenSchLibraryByPath(srv, libraryPath);
                if (live != null) { savePath = libraryPath; return live; }
                ISch_Lib liveFocused = GetFocusedSchLibraryByPath(srv, libraryPath);
                if (liveFocused != null) { savePath = libraryPath; return liveFocused; }
                ISch_Lib loaded = LoadSchLibraryFromFile(libraryPath, out error);
                if (loaded != null) savePath = libraryPath;
                return loaded;
            }

            string full = FindOpenLibraryPath(libraryPath, "SCHLIB");
            if (full != null)
            {
                if (System.IO.File.Exists(full))
                {
                    ISch_Lib live = GetOpenSchLibraryByPath(srv, full);
                    if (live != null) { savePath = full; return live; }
                    ISch_Lib liveFocused = GetFocusedSchLibraryByPath(srv, full);
                    if (liveFocused != null) { savePath = full; return liveFocused; }
                    ISch_Lib loaded = LoadSchLibraryFromFile(full, out error);
                    if (loaded != null) savePath = full;
                    return loaded;
                }
                ISch_Lib focused = GetFocusedSchLibrary(srv);
                if (focused != null) { savePath = null; return focused; }
                error = "Library '" + libraryPath + "' is open in Altium but not saved to disk yet. Call save_document with a fullPath (e.g. inside the project folder) first, then retry.";
                return null;
            }

            error = "library file not found: " + libraryPath
                + ". Use get_project_documents / get_open_library_info to learn the real library name and path, then pass the full path.";
            return null;
        }

        private static ISch_Lib LoadSchLibraryFromFile(string path, out string error)
        {
            error = null;
            ISch_ServerInterface srv = GetSchServer();
            if (srv == null) { error = "schematic server is not running."; return null; }
            try
            {
                var lib = ISch_ServerInterfaceHelper.CreateSchLibrary(srv);
                if (lib == null) { error = "could not create a library object."; return null; }
                lib.LoadFromFile(path);
                return lib;
            }
            catch (Exception ex)
            {
                error = "could not load library: " + ex.Message;
                return null;
            }
        }

        private static ISch_Lib GetOpenSchLibraryByPath(ISch_ServerInterface srv, string path)
        {
            try
            {
                ISch_Document doc = ISch_ServerInterfaceHelper.GetSchDocumentByPath(srv, path);
                if (doc is ISch_Lib lib) return lib;
            }
            catch (Exception ex) { LogCatch("GetOpenSchLibraryByPath", ex); }

            // Fallback: scan every open document (project + free documents) for a live
            // SCHLIB whose file name or full path matches. Documents created via
            // create_sch_library are opened through the client, and GetSchDocumentByPath
            // does not always resolve them - editing a separate LoadFromFile copy would
            // leave the open editor window stale (an "empty" library for the user).
            try
            {
                if (!(DXP.GlobalVars.DXPWorkSpace is DXP.IDXPWorkSpace ws)) return null;
                string targetName = System.IO.Path.GetFileName(path);
                var docs = new List<DXP.IDXPDocument>();
                AddProjectDocs(DXP.IDXPWorkSpaceHelper.DM_FreeDocumentsProject(ws), docs);
                int n = ws.DM_ProjectCount();
                for (int i = 0; i < n; i++)
                {
                    try { AddProjectDocs(DXP.IDXPWorkSpaceHelper.DM_Projects(ws, i), docs); }
                    catch (Exception ex) { Catch.Log(ex); }
                }
                foreach (DXP.IDXPDocument d in docs)
                {
                    if (d == null) continue;
                    if (!string.Equals(d.DM_DocumentKind() ?? "", "SCHLIB", StringComparison.OrdinalIgnoreCase)) continue;
                    string full = d.DM_FullPath() ?? "";
                    if (string.Equals(full, path, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(System.IO.Path.GetFileName(full), targetName, StringComparison.OrdinalIgnoreCase))
                    {
                        try
                        {
                            ISch_Document doc = ISch_ServerInterfaceHelper.GetSchDocumentByPath(srv, full);
                            if (doc is ISch_Lib lib) return lib;
                        }
                        catch (Exception ex) { LogCatch("GetOpenSchLibraryByPath.Scan", ex); }
                    }
                }
            }
            catch (Exception ex) { LogCatch("GetOpenSchLibraryByPath.FreeDocs", ex); }
            return null;
        }

        private static ISch_Lib GetFocusedSchLibrary(ISch_ServerInterface srv)
        {
            try
            {
                DXP.IDXPDocument focus = !(DXP.GlobalVars.DXPWorkSpace is DXP.IDXPWorkSpace ws) ? null : DXP.IDXPWorkSpaceHelper.DM_FocusedDocument(ws);
                string kind = focus == null ? "" : (focus.DM_DocumentKind() ?? "");
                if (string.Equals(kind, "SCHLIB", StringComparison.OrdinalIgnoreCase))
                {
                    ISch_Document doc = ISch_ServerInterfaceHelper.GetCurrentSchDocument(srv);
                    if (doc is ISch_Lib lib) return lib;
                }
                if (focus != null)
                {
                    string full = focus.DM_FullPath() ?? "";
                    if (System.IO.File.Exists(full))
                    {
                        ISch_Document doc = ISch_ServerInterfaceHelper.GetSchDocumentByPath(srv, full);
                        if (doc is ISch_Lib lib) return lib;
                    }
                }
            }
            catch (Exception ex) { LogCatch("GetFocusedSchLibrary", ex); }
            return null;
        }

        /// <summary>
        /// Returns the live library object of the focused SCHLIB document when its path
        /// matches <paramref name="path"/> (or its file name matches). This is used to make
        /// sure edits go to the document the user is looking at, not to a detached copy.
        /// </summary>
        private static ISch_Lib GetFocusedSchLibraryByPath(ISch_ServerInterface srv, string path)
        {
            try
            {
                DXP.IDXPDocument focus = !(DXP.GlobalVars.DXPWorkSpace is DXP.IDXPWorkSpace ws) ? null : DXP.IDXPWorkSpaceHelper.DM_FocusedDocument(ws);
                if (focus == null) return null;
                if (!string.Equals(focus.DM_DocumentKind() ?? "", "SCHLIB", StringComparison.OrdinalIgnoreCase)) return null;
                string full = focus.DM_FullPath() ?? "";
                if (!System.IO.File.Exists(full)) return null;
                if (!string.Equals(full, path, StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(System.IO.Path.GetFileName(full), System.IO.Path.GetFileName(path), StringComparison.OrdinalIgnoreCase))
                    return null;
                ISch_Document doc = ISch_ServerInterfaceHelper.GetCurrentSchDocument(srv);
                if (doc is ISch_Lib lib) return lib;
            }
            catch (Exception ex) { LogCatch("GetFocusedSchLibraryByPath", ex); }
            return null;
        }

        /// <summary>Full path of the open document of the given kind that is focused, or null.</summary>
        private static string LibraryDocFullPath(string kind)
        {
            try
            {
                DXP.IDXPDocument focus = !(DXP.GlobalVars.DXPWorkSpace is DXP.IDXPWorkSpace ws) ? null : DXP.IDXPWorkSpaceHelper.DM_FocusedDocument(ws);
                if (focus == null) return null;
                if (!string.Equals(focus.DM_DocumentKind() ?? "", kind, StringComparison.OrdinalIgnoreCase)) return null;
                string full = focus.DM_FullPath() ?? "";
                return string.IsNullOrWhiteSpace(full) ? null : full;
            }
            catch (Exception ex) { LogCatch("LibraryDocFullPath", ex); return null; }
        }

        /// <summary>
        /// Finds the full path of an open document (in any project or the free-documents
        /// project) whose file name / full path matches <paramref name="nameOrPath"/> and
        /// whose kind matches <paramref name="kind"/>. Returns "" for a free, unsaved
        /// document (open but not on disk), null when not found.
        /// </summary>
        private static string FindOpenLibraryPath(string nameOrPath, string kind)
        {
            try
            {
                if (!(DXP.GlobalVars.DXPWorkSpace is DXP.IDXPWorkSpace ws)) return null;
                var docs = new List<DXP.IDXPDocument>();
                AddProjectDocs(DXP.IDXPWorkSpaceHelper.DM_FreeDocumentsProject(ws), docs);
                int n = ws.DM_ProjectCount();
                for (int i = 0; i < n; i++)
                {
                    try { AddProjectDocs(DXP.IDXPWorkSpaceHelper.DM_Projects(ws, i), docs); }
                    catch (Exception ex) { Catch.Log(ex); }
                }
                foreach (DXP.IDXPDocument d in docs)
                {
                    if (d == null) continue;
                    if (!string.Equals(d.DM_DocumentKind() ?? "", kind, StringComparison.OrdinalIgnoreCase)) continue;
                    string file = d.DM_FileName() ?? "";
                    string full = d.DM_FullPath() ?? "";
                    if (string.Equals(file, nameOrPath, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(full, nameOrPath, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(System.IO.Path.GetFileName(full), nameOrPath, StringComparison.OrdinalIgnoreCase))
                        return full;
                }
            }
            catch (Exception ex) { LogCatch("FindOpenLibraryPath", ex); }
            return null;
        }

        private static void AddProjectDocs(DXP.IDXPProject prj, List<DXP.IDXPDocument> docs)
        {
            if (prj == null) return;
            int n;
            try { n = prj.DM_LogicalDocumentCount(); }
            catch (Exception ex) { Catch.Log(ex); return; }
            for (int i = 0; i < n; i++)
            {
                try { docs.Add(prj.Internal_DM_LogicalDocuments(i) as DXP.IDXPDocument); }
                catch (Exception ex) { Catch.Log(ex); }
            }
        }

        /// <summary>
        /// Describes the currently open/focused library document (SchLib or PcbLib):
        /// kind, file name, full path, saved state and symbol/footprint count. Use this
        /// (and get_project_documents) before library operations to learn the real name
        /// and path of the library to pass to sch_lib_*/pcb_lib_* tools.
        /// </summary>
        public static string GetOpenLibraryInfo()
        {
            try
            {
                DXP.IDXPDocument focus = !(DXP.GlobalVars.DXPWorkSpace is DXP.IDXPWorkSpace ws) ? null : DXP.IDXPWorkSpaceHelper.DM_FocusedDocument(ws);
                if (focus == null) return "No document is open/focused in Altium.";
                string kind = focus.DM_DocumentKind() ?? "";
                if (!string.Equals(kind, "SCHLIB", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(kind, "PCBLIB", StringComparison.OrdinalIgnoreCase))
                    return "The focused document is not a library: " + (focus.DM_FileName() ?? "")
                        + " (kind " + kind + "). Open/create a .SchLib or .PcbLib to inspect libraries.";

                string name = focus.DM_FileName() ?? "";
                string full = focus.DM_FullPath() ?? "";
                bool saved = !string.IsNullOrWhiteSpace(full) && System.IO.File.Exists(full);
                string content;
                if (string.Equals(kind, "SCHLIB", StringComparison.OrdinalIgnoreCase))
                {
                    ISch_Lib lib = GetSchLibrary(null, out _, out _);
                    content = (lib == null ? "?" : CountSchLibSymbols(lib).ToString()) + " symbol(s)";
                }
                else
                {
                    IPCB_Library lib = GetOpenPcbLibrary(null, out _);
                    int fp = 0;
                    if (lib != null) { try { fp = lib.ComponentCount(); } catch (Exception ex) { Catch.Log(ex); } }
                    content = fp + " footprint(s)";
                    if (lib != null)
                        content += "\nCurrent footprint: " + (IPCB_LibraryHelper.GetState_CurrentComponent(lib)?.GetState_Pattern() ?? "(none)");
                }
                return "Open library: " + name + " (kind " + kind + ")\n" +
                    "FullPath: " + (saved ? full : "(free document, not saved to disk)") + "\n" +
                    "Saved to disk: " + saved + "\n" +
                    "Content: " + content;
            }
            catch (Exception ex)
            {
                return "Error: " + ex.Message;
            }
        }

        private static int CountSchLibSymbols(ISch_Lib lib)
        {
            int n = 0;
            ISch_Iterator it = null;
            try
            {
                it = ISch_LibHelper.SchLibIterator_Create(lib);
                it?.AddFilter_ObjectSet(new SDKInterfaces::SCH.TObjectSet(SCH.TObjectId.eSchComponent));
                ISch_BasicContainer obj = it == null ? null : ISch_IteratorHelper.FirstSchObject(it);
                while (obj != null)
                {
                    if (obj is ISch_Component) n++;
                    obj = ISch_IteratorHelper.NextSchObject(it);
                }
            }
            catch (Exception ex) { LogCatch("CountSchLibSymbols", ex); }
            finally
            {
                if (it != null) { try { ISch_BasicContainerHelper.SchIterator_Destroy(lib, ref it); } catch (Exception ex) { Catch.Log(ex); } }
            }
            return n;
        }

        /// <summary>Lists symbols of a .SchLib: name, description, pin count.</summary>
        public static List<Dictionary<string, object>> SchLibListSymbols([Optional] string libraryPath)
        {
            var result = new List<Dictionary<string, object>>();
            ISch_Lib lib = GetSchLibrary(libraryPath, out string err, out _);
            if (lib == null)
            {
                result.Add(new Dictionary<string, object> { ["error"] = err });
                return result;
            }

            ISch_Iterator it = null;
            try
            {
                it = ISch_LibHelper.SchLibIterator_Create(lib);
                it?.AddFilter_ObjectSet(new SDKInterfaces::SCH.TObjectSet(SCH.TObjectId.eSchComponent));
                ISch_BasicContainer obj = it == null ? null : ISch_IteratorHelper.FirstSchObject(it);
                while (obj != null)
                {
                    if (obj is ISch_Component comp)
                    {
                        result.Add(new Dictionary<string, object>
                        {
                            ["Name"] = SafeStr(() => comp.GetState_LibReference()),
                            ["Description"] = SafeStr(() => comp.GetState_ComponentDescription()),
                            ["PinCount"] = CountChildren(comp, SCH.TObjectId.ePin),
                            ["PartCount"] = SafeInt(() => comp.GetState_PartCountNoPart0()) + 1
                        });
                    }
                    obj = ISch_IteratorHelper.NextSchObject(it);
                }
            }
            catch (Exception ex) { LogCatch("SchLibListSymbols", ex); }
            finally
            {
                if (it != null) { try { ISch_BasicContainerHelper.SchIterator_Destroy(lib, ref it); } catch (Exception ex) { Catch.Log(ex); } }
            }
            return result;
        }

        /// <summary>
        /// Dumps one symbol from a .SchLib: designator, comment, description, footprint
        /// model name and the full pin list (designator, name, electrical type). Use this
        /// to verify a symbol after sch_lib_add_symbol / sch_lib_apply_pin_data.
        /// </summary>
        public static string SchLibGetSymbol([Optional] string libraryPath, string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "Error: name is required.";
            ISch_Lib lib = GetSchLibrary(libraryPath, out string err, out _);
            if (lib == null) return "Error: " + err;

            try
            {
                ISch_Component comp = ISch_LibHelper.GetState_SchComponentByLibRef(lib, name);
                if (comp == null)
                    return "Symbol '" + name + "' not found in the library. Use sch_lib_list_symbols to see the real names.";

                var info = new Dictionary<string, object>
                {
                    ["Name"] = SafeStr(() => comp.GetState_LibReference()),
                    ["Description"] = SafeStr(() => comp.GetState_ComponentDescription())
                };
                try
                {
                    ISch_Designator d = ISch_ComponentHelper.GetState_SchDesignator(comp);
                    if (d != null) info["Designator"] = SafeStr(() => d.GetState_Text());
                }
                catch (Exception ex) { Catch.Log(ex); }
                try
                {
                    ISch_Parameter c = ISch_ComponentHelper.GetState_SchComment(comp);
                    if (c != null) info["Comment"] = SafeStr(() => c.GetState_Text());
                }
                catch (Exception ex) { Catch.Log(ex); }

                var pins = new List<Dictionary<string, object>>();
                ForEachSchObject(comp, SCH.TObjectId.ePin, "SchLibGetSymbol.Pins", obj =>
                {
                    if (!(obj is ISch_Pin pin)) return true;
                    SchLocation(pin, out double px, out double py);
                    pins.Add(new Dictionary<string, object>
                    {
                        ["designator"] = SafeStr(() => pin.GetState_Designator()),
                        ["name"] = SafeStr(() => pin.GetState_Name()),
                        ["show_name"] = pin.GetState_ShowName(),
                        ["show_designator"] = pin.GetState_ShowDesignator(),
                        ["electrical"] = PinElectricalName(SafeInt(() => pin.Internal_GetState_Electrical())),
                        ["x_mm"] = Math.Round(px, 3),
                        ["y_mm"] = Math.Round(py, 3),
                        ["orientation"] = SafeInt(() => pin.Internal_GetState_Orientation()),
                        ["length_mm"] = Math.Round(SchToMM(SafeInt(() => pin.GetState_PinLength())), 3)
                    });
                    return true;
                });
                info["Pins"] = pins;

                // Body/geometry objects (rectangles, lines, arcs) with their location in mm.
                var graphics = new List<Dictionary<string, object>>();
                ForEachSchObject(comp, SCH.TObjectId.eRectangle, "SchLibGetSymbol.Rects", obj =>
                {
                    if (!(obj is ISch_Rectangle rect)) return true;
                    SchLocation(rect, out double rx, out double ry);
                    SchCorner(rect, out double cx, out double cy);
                    graphics.Add(new Dictionary<string, object>
                    {
                        ["kind"] = "rectangle",
                        ["x_mm"] = Math.Round(rx, 3),
                        ["y_mm"] = Math.Round(ry, 3),
                        ["corner_x_mm"] = Math.Round(cx, 3),
                        ["corner_y_mm"] = Math.Round(cy, 3)
                    });
                    return true;
                });
                ForEachSchObject(comp, SCH.TObjectId.eLine, "SchLibGetSymbol.Lines", obj =>
                {
                    if (!(obj is ISch_Line line)) return true;
                    if (!SchLocation(line, out double x, out double y)) return true;
                    try
                    {
                        var corner = line.Internal_GetState_Corner();
                        if (corner != null) graphics.Add(new Dictionary<string, object>
                        {
                            ["kind"] = "line", ["x_mm"] = Math.Round(x, 3), ["y_mm"] = Math.Round(y, 3),
                            ["corner_x_mm"] = Math.Round(SchToMM(corner.GetX()), 3),
                            ["corner_y_mm"] = Math.Round(SchToMM(corner.GetY()), 3)
                        });
                    }
                    catch (Exception ex) { LogCatch("SchLibGetSymbol.LineCorner", ex); }
                    return true;
                });
                if (graphics.Count > 0) info["Graphics"] = graphics;

                string fp = FirstFootprintName(comp);
                if (!string.IsNullOrEmpty(fp)) info["Footprint"] = fp;

                return DesignJson.ToJson(new List<object> { info });
            }
            catch (Exception ex)
            {
                return "Error: " + ex.Message;
            }
        }

        private static string PinElectricalName(int code)
        {
            switch (code)
            {
                case 0: return "input";
                case 1: return "io";
                case 2: return "output";
                case 3: return "opencollector";
                case 5: return "hiz";
                case 6: return "openemitter";
                case 7: return "power";
                default: return "passive";
            }
        }
        /// {"designator":"1","name":"VCC","electrical":"power","side":"left"|"right"|"top"|"bottom"}.
        /// electrical: passive|input|output|io|power|opencollector|openemitter|hiz.
        /// A resistor (R designator/name) gets a centered IEC rectangle and a nonpolarized
        /// capacitor (C designator/name) gets two plates. Other parts use an auto-sized
        /// rectangular block. Pins are spaced on a 2.54 mm grid with 5.08 mm leads.
        /// Optional designator (e.g. "U1"), comment/value, footprint model name and the
        /// .PcbLib path to link into the symbol. replace=true removes an existing symbol
        /// with the same name before adding. Saves the library when it has a disk path.
        /// </summary>
        public static string SchLibAddSymbol([Optional] string libraryPath, string name, string pins, string description = "",
            string designator = "", string comment = "", string footprint = "", string pcbLibPath = "", bool replace = false)
        {
            if (string.IsNullOrWhiteSpace(name)) return "Error: name is required.";
            ISch_Lib lib = GetSchLibrary(libraryPath, out string err, out string savePath);
            if (lib == null) return "Error: " + err;

            List<object> pinList;
            try { pinList = Newtonsoft.Json.JsonConvert.DeserializeObject<List<object>>(pins ?? "[]"); }
            catch (Exception ex) { return "Error: pins JSON parse failed: " + ex.Message; }
            if (pinList == null) pinList = new List<object>();
            try { SchematicSymbolLayout.Create(pinList, name, designator); }
            catch (Exception ex) { return "Error: invalid symbol geometry: " + ex.Message; }

            try
            {
                ISch_Component existing = ISch_LibHelper.GetState_SchComponentByLibRef(lib, name);
                if (existing != null && !replace)
                    return "Error: symbol '" + name + "' already exists. Choose a new name or explicitly set replace=true.";
                var comp = (ISch_Component)SchCreate(SCH.TObjectId.eSchComponent);
                comp.SetState_LibReference(name);
                try { comp.SetState_PartCountNoPart0(0); } catch (Exception ex) { LogCatch("SchLibAddSymbol.PartCount", ex); }
                try { comp.SetState_CurrentPartID(1); } catch (Exception ex) { LogCatch("SchLibAddSymbol.CurrentPart", ex); }
                try { comp.SetState_PartIdLocked(false); } catch (Exception ex) { Catch.Log(ex); }
                if (!string.IsNullOrWhiteSpace(description))
                {
                    try { comp.SetState_ComponentDescription(description); } catch (Exception ex) { Catch.Log(ex); }
                }

                string pinErr = PopulateSymbolPins(comp, pinList, name, designator);
                if (pinErr != null) return "Error: " + pinErr;

                ApplySymbolMeta(comp, designator, comment, footprint, pcbLibPath);

                if (existing != null)
                    ISch_LibHelper.RemoveSchComponent(lib, existing);
                ISch_LibHelper.AddSchComponent(lib, comp);
                ActivateSymbolInEditor(lib, comp);

                string target = System.IO.Path.GetFileName(string.IsNullOrEmpty(savePath) ? (libraryPath ?? "open library") : savePath);
                if (!string.IsNullOrEmpty(savePath))
                {
                    try { lib.SaveToFile(savePath); } catch (Exception ex) { return "Error: added symbol but could not save the library: " + ex.Message; }
                    return "Added symbol '" + name + "' (" + pinList.Count + " pins) to " + target + " and saved the library.";
                }
                return "Added symbol '" + name + "' (" + pinList.Count + " pins) to the open library '" + target
                    + "'. The library is not saved to disk yet - call save_document (with fullPath) to persist it.";
            }
            catch (Exception ex)
            {
                return "Error: " + ex.Message;
            }
        }

        /// <summary>
        /// Replaces the pins (and body rectangle) of an existing symbol in a .SchLib with
        /// the given pin data - same JSON shape as sch_lib_add_symbol. Also updates the
        /// designator/comment/footprint when provided. Use this to upgrade a placeholder
        /// symbol once the real pin data is known. Saves the library when it has a path.
        /// </summary>
        public static string SchLibApplyPinData([Optional] string libraryPath, string name, string pins,
            string designator = "", string comment = "", string footprint = "", string pcbLibPath = "")
        {
            if (string.IsNullOrWhiteSpace(name)) return "Error: name is required.";
            ISch_Lib lib = GetSchLibrary(libraryPath, out string err, out string savePath);
            if (lib == null) return "Error: " + err;

            List<object> pinList;
            try { pinList = Newtonsoft.Json.JsonConvert.DeserializeObject<List<object>>(pins ?? "[]"); }
            catch (Exception ex) { return "Error: pins JSON parse failed: " + ex.Message; }
            if (pinList == null) pinList = new List<object>();
            try { SchematicSymbolLayout.Create(pinList, name, designator); }
            catch (Exception ex) { return "Error: invalid symbol geometry: " + ex.Message; }

            try
            {
                ISch_Component comp = ISch_LibHelper.GetState_SchComponentByLibRef(lib, name);
                if (comp == null)
                    return "Error: symbol '" + name + "' not found in the library. Use sch_lib_list_symbols / get_open_library_info to learn the real names.";

                if (CountChildren(comp, SCH.TObjectId.eLine) > 0 || CountChildren(comp, SCH.TObjectId.ePolyline) > 0 ||
                    CountChildren(comp, SCH.TObjectId.eArc) > 0 || CountChildren(comp, SCH.TObjectId.ePolygon) > 0 ||
                    CountChildren(comp, SCH.TObjectId.eEllipse) > 0)
                    return "Error: symbol has non-rectangle graphics. Pin-data replacement would leave inconsistent graphics; inspect and rebuild the symbol explicitly.";

                var toRemove = new List<ISch_BasicContainer>();
                ForEachSchObject(comp, SCH.TObjectId.ePin, "SchLibApplyPinData", child => { toRemove.Add(child); return true; });
                ForEachSchObject(comp, SCH.TObjectId.eRectangle, "SchLibApplyPinData", child => { toRemove.Add(child); return true; });
                foreach (ISch_BasicContainer child in toRemove)
                {
                    try { ISch_BasicContainerHelper.RemoveSchObject(comp, child); } catch (Exception ex) { Catch.Log(ex); }
                }

                string pinErr = PopulateSymbolPins(comp, pinList, name, designator);
                if (pinErr != null) return "Error: " + pinErr;

                ApplySymbolMeta(comp, designator, comment, footprint, pcbLibPath);

                ActivateSymbolInEditor(lib, comp);

                string target = System.IO.Path.GetFileName(string.IsNullOrEmpty(savePath) ? (libraryPath ?? "open library") : savePath);
                if (!string.IsNullOrEmpty(savePath))
                {
                    try { lib.SaveToFile(savePath); } catch (Exception ex) { return "Error: updated pins but could not save the library: " + ex.Message; }
                    return "Updated symbol '" + name + "' with " + pinList.Count + " pins in " + target + " and saved the library.";
                }
                return "Updated symbol '" + name + "' with " + pinList.Count + " pins in the open library '" + target
                    + "'. The library is not saved to disk yet - call save_document (with fullPath) to persist it.";
            }
            catch (Exception ex)
            {
                return "Error: " + ex.Message;
            }
        }

        /// <summary>
        /// Draws the body rectangle and pins (left/right/top/bottom sides) into a library
        /// component. Returns null on success or an error message. Existing pin/rect
        /// children are NOT touched - callers remove them first when replacing.
        /// </summary>
        private static string PopulateSymbolPins(ISch_Component comp, List<object> pinList, string name, string designator)
        {
            try
            {
                var layout = SchematicSymbolLayout.Create(pinList, name, designator);
                if (layout.Shape == "capacitor")
                {
                    AddSymbolLine(comp, layout.Left, layout.Bottom, layout.Left, layout.Top);
                    AddSymbolLine(comp, layout.Right, layout.Bottom, layout.Right, layout.Top);
                }
                else
                {
                    var rect = (ISch_Rectangle)SchCreate(SCH.TObjectId.eRectangle);
                    SchSetLocation(rect, layout.Left, layout.Bottom);
                    ISch_RectangleHelper.SetState_Corner(rect, SchPoint(layout.Right, layout.Top));
                    (rect as ISch_GraphicalObject).SetState_OwnerPartId(1);
                    (rect as ISch_GraphicalObject).SetState_OwnerPartDisplayMode(0);
                    rect.SetState_Transparent(true);
                    ISch_BasicContainerHelper.AddSchObject(comp, rect);
                }
                foreach (var pin in layout.Pins)
                    AddLibPin(comp, pin.Data, pin.X, pin.Y, pin.Length, pin.Orientation);
                return null;
            }
            catch (Exception ex) { return ex.Message; }
        }

        private static void AddSymbolLine(ISch_Component comp, double x1, double y1, double x2, double y2)
        {
            var line = (ISch_Line)SchCreate(SCH.TObjectId.eLine);
            SchSetLocation(line, x1, y1);
            line.SetState_Corner(SchPoint(x2, y2));
            (line as ISch_GraphicalObject).SetState_OwnerPartId(1);
            (line as ISch_GraphicalObject).SetState_OwnerPartDisplayMode(0);
            ISch_BasicContainerHelper.AddSchObject(comp, line);
        }
        /// <summary>
        /// Sets the component designator/comment text and links the footprint model
        /// (PCBLIB) when provided. Model errors propagate to the calling library tool.
        /// </summary>
        private static void ApplySymbolMeta(ISch_Component comp, string designator, string comment, string footprint, string pcbLibPath)
        {
            if (!string.IsNullOrWhiteSpace(designator))
            {
                try
                {
                    ISch_Designator d = ISch_ComponentHelper.GetState_SchDesignator(comp);
                    d?.SetState_Text(designator);
                }
                catch (Exception ex) { LogCatch("SchLibAddSymbol.Designator", ex); }
            }
            if (!string.IsNullOrWhiteSpace(comment))
            {
                try
                {
                    ISch_Parameter c = ISch_ComponentHelper.GetState_SchComment(comp);
                    c?.SetState_Text(comment);
                }
                catch (Exception ex) { LogCatch("SchLibAddSymbol.Comment", ex); }
            }
            if (!string.IsNullOrWhiteSpace(footprint))
            {
                ISch_Implementation impl = ISch_ComponentHelper.AddSchImplementation(comp) ?? throw new InvalidOperationException("Could not add the footprint model.");
                ConfigureFootprintModel(impl, footprint, pcbLibPath);
            }
        }

        /// <summary>
        /// Makes the given symbol visible in the Altium library editor: sets it as the
        /// current component, drops Altium's default empty "Component_1" that every new
        /// library starts with, and refreshes the document view. Best-effort, never throws.
        /// </summary>
        private static void ActivateSymbolInEditor(ISch_Lib lib, ISch_Component comp)
        {
            try { ISch_LibHelper.SetState_Current_SchComponent(lib, comp); } catch (Exception ex) { LogCatch("ActivateSymbolInEditor.Current", ex); }
            try { RemoveEmptyDefaultComponent(lib, comp); } catch (Exception ex) { LogCatch("ActivateSymbolInEditor.Cleanup", ex); }
            SchRefreshLib(lib);
        }

        /// <summary>
        /// Removes the placeholder "Component_1" that Altium adds to every new schematic
        /// library when it still has no pins and no graphics. Keeps the just-added symbol.
        /// </summary>
        private static void RemoveEmptyDefaultComponent(ISch_Lib lib, ISch_Component keep)
        {
            if (lib == null) return;
            ISch_Iterator it = null;
            var toRemove = new List<ISch_Component>();
            try
            {
                it = ISch_LibHelper.SchLibIterator_Create(lib);
                it?.AddFilter_ObjectSet(new SDKInterfaces::SCH.TObjectSet(SCH.TObjectId.eSchComponent));
                ISch_BasicContainer obj = it == null ? null : ISch_IteratorHelper.FirstSchObject(it);
                while (obj != null)
                {
                    if (obj is ISch_Component c && !ReferenceEquals(c, keep) && LooksLikeDefaultPlaceholder(c))
                        toRemove.Add(c);
                    obj = ISch_IteratorHelper.NextSchObject(it);
                }
            }
            catch (Exception ex) { LogCatch("RemoveEmptyDefaultComponent.Iterate", ex); }
            finally
            {
                if (it != null) { try { ISch_BasicContainerHelper.SchIterator_Destroy(lib, ref it); } catch (Exception ex) { Catch.Log(ex); } }
            }
            foreach (ISch_Component c in toRemove)
            {
                try { ISch_LibHelper.RemoveSchComponent(lib, c); } catch (Exception ex) { LogCatch("RemoveEmptyDefaultComponent.Remove", ex); }
            }
        }

        /// <summary>
        /// True for Altium's auto-created blank placeholder: its lib reference follows the
        /// "Component_&lt;n&gt;" pattern and it has no pins and no visible graphics.
        /// </summary>
        private static bool LooksLikeDefaultPlaceholder(ISch_Component c)
        {
            try
            {
                string refName = SafeStr(() => c.GetState_LibReference()) ?? "";
                if (!refName.StartsWith("Component_", StringComparison.OrdinalIgnoreCase)) return false;
                return LooksEmpty(c);
            }
            catch (Exception ex) { LogCatch("LooksLikeDefaultPlaceholder", ex); return false; }
        }

        /// <summary>True when a component has no pins and no visible graphics - a blank placeholder.</summary>
        private static bool LooksEmpty(ISch_Component c)
        {
            try
            {
                if (CountChildren(c, SCH.TObjectId.ePin) > 0) return false;
                if (CountChildren(c, SCH.TObjectId.eRectangle) > 0) return false;
                if (CountChildren(c, SCH.TObjectId.eArc) > 0) return false;
                if (CountChildren(c, SCH.TObjectId.eLine) > 0) return false;
                if (CountChildren(c, SCH.TObjectId.ePolygon) > 0) return false;
                if (CountChildren(c, SCH.TObjectId.eEllipse) > 0) return false;
                return true;
            }
            catch (Exception ex) { LogCatch("LooksEmpty", ex); return false; }
        }

        /// <summary>Repaints a schematic library document so editor changes become visible.</summary>
        private static void SchRefreshLib(ISch_Lib lib)
        {
            if (lib == null) return;
            try
            {
                var m = lib.GetType().GetMethod("Notify_FullUpdate", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
                m?.Invoke(lib, null);
            }
            catch (Exception ex) { Catch.Log(ex); }
        }

        private static int MaxPinNameLen(List<Dictionary<string, object>> pins)
        {
            int n = 0;
            foreach (var p in pins)
            {
                string name = DesignJson.Str(p, "name", "") ?? "";
                if (name.Length > n) n = name.Length;
            }
            return n;
        }

        /// <summary>
        /// Adds one pin to a library component. orientation is the pin rotation as a
        /// TRotationBy90 value (0 = points right, 1 = down, 2 = left, 3 = up). x/y/pinLen
        /// are in millimetres and are converted to Altium internal units (1 mil = 10000
        /// units). The pin MUST have OwnerPartId=1 and OwnerPartDisplayMode=0 set, or the
        /// library editor will not render it in the current part/display mode.
        /// </summary>
        private static void AddLibPin(ISch_Component comp, Dictionary<string, object> pd, double x, double y, double pinLen, int orientation)
        {
            string designator = DesignJson.Str(pd, "designator", "") ?? "";
            string name = DesignJson.Str(pd, "name", "") ?? "";
            string electrical = DesignJson.Str(pd, "electrical", "passive") ?? "passive";

            var pin = (ISch_Pin)SchCreate(SCH.TObjectId.ePin);
            pin.SetState_Designator(designator);
            pin.SetState_Name(name);
            pin.SetState_ShowName(!string.IsNullOrWhiteSpace(name));
            pin.SetState_ShowDesignator(true);
            pin.SetState_PinLength(MMToSch(pinLen));
            // Use the public helper setter: it is the canonical way to position objects
            // inside a SchLib component. Coordinates must be Altium internal units.
            int ix = MMToSch(x), iy = MMToSch(y);
            try
            {
                ISch_GraphicalObjectHelper.SetState_Location(pin, new DXP.Point { X = ix, Y = iy });
            }
            catch (Exception ex)
            {
                LogCatch("AddLibPin.Location", ex);
                try { (pin as ISch_GraphicalObject).SetState_Location(new DXP.Point { X = ix, Y = iy }); }
                catch (Exception ex2) { throw new InvalidOperationException("Could not set pin location for " + designator, ex2); }
            }
            // Bind the pin to part 1 / display mode 0 so the editor actually renders it.
            try { (pin as ISch_GraphicalObject).SetState_OwnerPartId(1); } catch (Exception ex) { Catch.Log(ex); }
            try { (pin as ISch_GraphicalObject).SetState_OwnerPartDisplayMode(0); } catch (Exception ex) { Catch.Log(ex); }
            TrySetPinElectrical(pin, electrical);
            pin.SetState_Orientation(orientation);
            ISch_BasicContainerHelper.AddSchObject(comp, pin);
        }

        private static void TrySetPinElectrical(ISch_Pin pin, string electrical)
        {
            int code = 4; // passive
            switch ((electrical ?? "").Trim().ToLowerInvariant())
            {
                case "input": code = 0; break;
                case "io": case "bidirectional": code = 1; break;
                case "output": code = 2; break;
                case "opencollector": code = 3; break;
                case "passive": code = 4; break;
                case "hiz": code = 5; break;
                case "openemitter": code = 6; break;
                case "power": code = 7; break;
            }
            try
            {
                pin.SetState_Electrical(code);
            }
            catch (Exception ex) { Catch.Log(ex); }
        }

        // ------------------------------------------------------------------ PcbLib

        /// <summary>Opens a named footprint in the PcbLib editor and verifies its selection and pad count.</summary>
        public static Dictionary<string, object> PcbLibOpenFootprint(string footprintName, string libraryPath = null)
        {
            if (string.IsNullOrWhiteSpace(footprintName))
                return new Dictionary<string, object> { ["error"] = "footprintName is required." };
            var lib = GetOpenPcbLibrary(libraryPath, out string error);
            if (lib == null) return new Dictionary<string, object> { ["error"] = error ?? "No PCB library is open." };
            try { return OpenFootprintInLibrary(lib, footprintName); }
            catch (Exception ex) { return new Dictionary<string, object> { ["error"] = ex.Message }; }
        }

        private static Dictionary<string, object> OpenFootprintInLibrary(IPCB_Library lib, string footprintName)
        {
            SelectLibraryFootprint(lib, footprintName);
            lib.RefreshView();
            if (lib.Internal_GetState_Board() is IPCB_Board board) board.Update_PCBGraphicalView(false, true);
            string fitError = FitLibraryObjects(lib.Internal_GetState_Board() as IPCB_Board);
            return new Dictionary<string, object>
            {
                ["Name"] = footprintName,
                ["Selected"] = true,
                ["PadCount"] = CountLibraryFootprintPads(lib),
                ["View"] = fitError ?? "Fit All Objects"
            };
        }

        private static string FitLibraryObjects(IPCB_Board board = null)
        {
            try
            {
                RunOnView("PCB:Zoom", "Action=All");
                if (board != null)
                {
                    var iterator = CreateBoardIterator(board);
                    if (iterator == null) throw new InvalidOperationException("Could not inspect object extents for Fit All Objects.");
                    long minX = long.MaxValue, minY = long.MaxValue, maxX = long.MinValue, maxY = long.MinValue;
                    try
                    {
                        iterator.SetState_FilterAll();
                        for (object item = iterator.FirstPCBObject(); item != null; item = iterator.NextPCBObject())
                        {
                            var bounds = (item as IPCB_Primitive)?.Internal_BoundingRectangle();
                            if (bounds == null) continue;
                            minX = Math.Min(minX, bounds.GetX1()); minY = Math.Min(minY, bounds.GetY1());
                            maxX = Math.Max(maxX, bounds.GetX2()); maxY = Math.Max(maxY, bounds.GetY2());
                        }
                    }
                    finally { DestroyBoardIterator(board, iterator); }
                    if (maxX > minX && maxY > minY)
                    {
                        long margin = Math.Max(maxX - minX, maxY - minY) / 4;
                        board.GraphicalView_ZoomOnRect(checked((int)(minX - margin)), checked((int)(minY - margin)),
                            checked((int)(maxX + margin)), checked((int)(maxY + margin)));
                        board.GraphicalView_ZoomRedraw();
                    }
                }
                return null;
            }
            catch (Exception ex)
            {
                LogCatch("FitLibraryObjects", ex);
                return "Warning: Fit All Objects failed: " + ex.Message;
            }
        }

        /// <summary>Reads actual pad geometry and editor origin of a named footprint.</summary>
        public static Dictionary<string, object> PcbLibGetFootprint(string footprintName, string libraryPath = null)
        {
            var lib = GetOpenPcbLibrary(libraryPath, out string error);
            if (lib == null) return new Dictionary<string, object> { ["error"] = error };
            try
            {
                SelectLibraryFootprint(lib, footprintName);
                var board = (IPCB_Board)lib.Internal_GetState_Board();
                var rows = new List<Dictionary<string, object>>();
                foreach (var pad in LibraryBoardPads(board))
                    rows.Add(new Dictionary<string, object>
                    {
                        ["name"] = pad.GetState_Name(), ["x_mm"] = CoordToMMs(pad.GetState_XLocation() - board.GetState_XOrigin()),
                        ["y_mm"] = CoordToMMs(pad.GetState_YLocation() - board.GetState_YOrigin()), ["size_x_mm"] = CoordToMMs(pad.GetState_TopXSize()),
                        ["size_y_mm"] = CoordToMMs(pad.GetState_TopYSize()), ["bounds"] = BBoxMm(pad)
                    });
                return new Dictionary<string, object> { ["Name"] = footprintName, ["Pads"] = rows,
                    ["OriginX_mm"] = CoordToMMs(board.GetState_XOrigin()), ["OriginY_mm"] = CoordToMMs(board.GetState_YOrigin()) };
            }
            catch (Exception ex) { return new Dictionary<string, object> { ["error"] = ex.Message }; }
        }

        /// <summary>
        /// Creates or opens a PcbLib, builds a named standard footprint, saves it and
        /// verifies its pad count. packageJson: {"package":"QFP-48","params":{"pitch":0.5,"span":9}}.
        /// </summary>
        public static string PcbLibCreateFootprint(string fullPath, string footprintName, string packageJson)
        {
            if (string.IsNullOrWhiteSpace(footprintName)) return "Error: footprintName is required.";
            List<PadSpec> pads;
            try
            {
                var options = Newtonsoft.Json.Linq.JObject.Parse(packageJson ?? "{}");
                string package = (string)options["package"];
                var parameters = options["params"]?.ToObject<Dictionary<string, double>>();
                pads = FootprintGenerator.Generate(package, parameters, out string error);
                if (pads == null) return "Error: " + error;
            }
            catch (Exception ex) { return "Error: invalid packageJson: " + ex.Message; }
            string path;
            try { path = ResolveCreatePath(fullPath, "PCBLIB"); }
            catch (Exception ex) { return "Error: invalid library path: " + ex.Message; }
            string created = CreatePcbLibrary(path);
            if (ToolResult.From(created).IsError) return created;
            string built = PcbLibBuildFootprint(path, footprintName, pads, true);
            if (ToolResult.From(built).IsError) return built;
            var entries = PcbLibListFootprints(path);
            foreach (var entry in entries)
                if (entry.ContainsKey("error")) return "Error: footprint was created but verification failed: " + entry["error"];
            var target = entries.Find(e => e.TryGetValue("Name", out object name) && string.Equals(name as string, footprintName, StringComparison.Ordinal));
            if (target == null || Convert.ToInt32(target["PadCount"]) != pads.Count)
                return "Error: footprint was created but its saved pad count could not be verified: " + path;
            return built + " Verified footprint '" + footprintName + "': " + pads.Count + " pads. Library: " + path;
        }

        private static IPCB_Library GetOpenPcbLibrary(string libraryPath, out string error)
        {
            error = null;
            StartPcbServer();
            object srv = GetPcbServerObject();
            if (srv == null) { error = "PCB server is not running."; return null; }

            if (string.IsNullOrWhiteSpace(libraryPath))
            {
                try { return ((IPCB_ServerInterface)srv).Internal_GetCurrentPCBLibrary() as IPCB_Library; }
                catch (Exception ex) { error = "could not access the open PCB library: " + ex.Message; return null; }
            }

            if (!System.IO.File.Exists(libraryPath))
            {
                string full = FindOpenLibraryPath(libraryPath, "PCBLIB");
                if (full != null) libraryPath = full;
            }

            if (!System.IO.File.Exists(libraryPath))
            {
                error = "library file not found: " + libraryPath
                    + ". Use get_open_library_info / get_project_documents to learn the real library path.";
                return null;
            }

            string r = OpenDocument(libraryPath);
            if (ToolResult.From(r).IsError) { error = r; return null; }
            try
            {
                return ((IPCB_ServerInterface)srv).Internal_GetCurrentPCBLibrary() as IPCB_Library;
            }
            catch (Exception ex)
            {
                error = "could not access the library: " + ex.Message;
                return null;
            }
        }

        /// <summary>Lists footprints of a .PcbLib: name (pattern), pad count, description.</summary>
        public static List<Dictionary<string, object>> PcbLibListFootprints([Optional] string libraryPath)
        {
            var result = new List<Dictionary<string, object>>();
            IPCB_Library lib = GetOpenPcbLibrary(libraryPath, out string err);
            if (lib == null)
            {
                result.Add(new Dictionary<string, object> { ["error"] = err });
                return result;
            }
            return ReadLibraryFootprints(lib);
        }

        private static List<Dictionary<string, object>> ReadLibraryFootprints(IPCB_Library lib)
        {
            var result = new List<Dictionary<string, object>>();
            try
            {
                string original = IPCB_LibraryHelper.GetState_CurrentComponent(lib)?.GetState_Pattern();
                try
                {
                    int n = lib.ComponentCount();
                    for (int i = 0; i < n; i++)
                    {
                        var comp = IPCB_LibraryHelper.GetComponent(lib, i);
                        if (comp == null) continue;
                        string name = comp.GetState_Pattern();
                        SelectLibraryFootprint(lib, name);
                        int height = comp.GetState_Height();
                        result.Add(new Dictionary<string, object>
                        {
                            ["Name"] = name,
                            ["PadCount"] = CountLibraryFootprintPads(lib),
                            ["Height_mm"] = height == 0 ? 0.0 : Math.Round(CoordToMMs(height), 3)
                        });
                    }
                }
                finally
                {
                    if (!string.IsNullOrEmpty(original)) SelectLibraryFootprint(lib, original);
                }
            }
            catch (Exception ex)
            {
                LogCatch("PcbLibListFootprints", ex);
                result.Add(new Dictionary<string, object> { ["error"] = "Could not inspect library footprints: " + ex.Message });
            }
            return result;
        }

        private static void SelectLibraryFootprint(IPCB_Library lib, string name)
        {
            if (!lib.SetBoardToComponentByName(name))
                throw new InvalidOperationException("Could not display footprint '" + name + "'.");
            string current = IPCB_LibraryHelper.GetState_CurrentComponent(lib)?.GetState_Pattern();
            if (!string.Equals(current, name, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Footprint selection failed: requested '" + name + "', current '" + (current ?? "(none)") + "'.");
        }

        private static int CountLibraryFootprintPads(IPCB_Library lib)
        {
            if (!(lib.Internal_GetState_Board() is IPCB_Board board))
                throw new InvalidOperationException("Library board is unavailable.");
            return LibraryBoardPads(board).Count;
        }

        private static List<IPCB_Pad> LibraryBoardPads(IPCB_Board board)
        {
            var pads = new List<IPCB_Pad>();
            var iterator = CreateBoardIterator(board, PCB.TObjectId.ePadObject)
                ?? throw new InvalidOperationException("Could not inspect library footprint pads.");
            try
            {
                for (object item = iterator.FirstPCBObject(); item != null; item = iterator.NextPCBObject())
                    if (item is IPCB_Pad pad) pads.Add(pad);
            }
            finally { DestroyBoardIterator(board, iterator); }
            return pads;
        }

        /// <summary>
        /// Adds a footprint to a .PcbLib from raw pad data. pads: JSON array of
        /// {"name":"1","x":0,"y":0,"size_x":1.5,"size_y":0.9,"hole":0,"shape":"rect"|"round","layer":"top"|"multilayer"}
        /// (all mm, origin = footprint center). The library is saved afterwards.
        /// </summary>
        public static string PcbLibAddPads([Optional] string libraryPath, string footprintName, string pads, bool autoGraphics = true)
        {
            if (string.IsNullOrWhiteSpace(footprintName)) return "Error: footprintName is required.";
            List<PadSpec> specs;
            try { specs = ParseLibraryPads(pads); }
            catch (Exception ex) { return "Error: pads JSON invalid: " + ex.Message; }
            return PcbLibBuildFootprint(libraryPath, footprintName, specs, autoGraphics);
        }

        private static List<PadSpec> ParseLibraryPads(string json)
        {
            var value = Newtonsoft.Json.Linq.JToken.Parse(json ?? "[]");
            var rows = value as Newtonsoft.Json.Linq.JArray;
            bool compact = false;
            if (rows == null)
            {
                rows = value["rows"] as Newtonsoft.Json.Linq.JArray;
                compact = true;
            }
            if (rows == null || rows.Count == 0) throw new ArgumentException("Supply a pad array or an object with nonempty rows.");
            var specs = new List<PadSpec>();
            foreach (var row in rows)
            {
                var pd = row.ToObject<Dictionary<string, object>>();
                double countValue = compact ? DesignJson.Num(pd, "count", 0) : 1;
                if (double.IsNaN(countValue) || countValue < 1 || countValue > 4096 || countValue != Math.Truncate(countValue))
                    throw new ArgumentException("Row count must be an integer from 1 to 4096.");
                int count = (int)countValue;
                double first = DesignJson.Num(pd, "first", specs.Count + 1);
                double step = DesignJson.Num(pd, "step", 1);
                if (compact && (first != Math.Truncate(first) || step != Math.Truncate(step) || first < 1 || step == 0))
                    throw new ArgumentException("first and step must be integer pad numbering values; first must be positive and step nonzero.");
                if (specs.Count + count > 4096) throw new ArgumentException("A footprint may contain at most 4096 pads per call.");
                for (int i = 0; i < count; i++)
                {
                    var spec = new PadSpec
                    {
                        Name = compact ? (first + i * step).ToString(System.Globalization.CultureInfo.InvariantCulture) : DesignJson.Str(pd, "name", (specs.Count + 1).ToString()),
                        X = DesignJson.Num(pd, "x") + (compact ? i * DesignJson.Num(pd, "dx") : 0),
                        Y = DesignJson.Num(pd, "y") + (compact ? i * DesignJson.Num(pd, "dy") : 0),
                        SizeX = DesignJson.Num(pd, "size_x", 1), SizeY = DesignJson.Num(pd, "size_y", 1),
                        Hole = DesignJson.Num(pd, "hole", 0), Shape = DesignJson.Str(pd, "shape", "rect"),
                        Layer = DesignJson.Str(pd, "layer", "top")
                    };
                    foreach (double number in new[] { spec.X, spec.Y, spec.SizeX, spec.SizeY, spec.Hole })
                        if (double.IsNaN(number) || double.IsInfinity(number)) throw new ArgumentException("Pad geometry must be finite.");
                    if (spec.SizeX <= 0 || spec.SizeY <= 0 || spec.Hole < 0) throw new ArgumentException("Pad sizes must be positive and hole nonnegative.");
                    specs.Add(spec);
                }
            }
            return specs;
        }

        /// <summary>
        /// Generates a footprint in a .PcbLib for a standard package (IPC-7351 nominal).
        /// package: 0402..2512 | SOD* | SMA/SMB/SMC | CHIP | SOIC-n | TSSOP-n | QFP-n |
        /// QFN-n | SOT23-n | BGA-n | DIP-n | HEADER-n. paramsJson (optional):
        /// {"pitch":..,"span":..,"body_l":..,"body_w":..,"pins":..,"rows":..,"cols":..,"pin_d":..,"ball":..}.
        /// </summary>
        public static string PcbLibGenerateFootprint([Optional] string libraryPath, string footprintName, string package, string paramsJson = null, bool autoGraphics = true)
        {
            var p = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrWhiteSpace(paramsJson))
            {
                try
                {
                    var raw = Newtonsoft.Json.JsonConvert.DeserializeObject<Dictionary<string, object>>(paramsJson);
                    foreach (var kvp in raw)
                        p[kvp.Key] = Convert.ToDouble(DesignJson.Plain(kvp.Value), System.Globalization.CultureInfo.InvariantCulture);
                }
                catch (Exception ex) { return "Error: paramsJson parse failed: " + ex.Message; }
            }

            List<PadSpec> pads = FootprintGenerator.Generate(package, p, out string genErr);
            if (pads == null) return "Error: " + genErr;
            return PcbLibBuildFootprint(libraryPath, string.IsNullOrWhiteSpace(footprintName) ? package : footprintName, pads, autoGraphics);
        }

        private static string PcbLibBuildFootprint(string libraryPath, string footprintName, List<PadSpec> specs, bool autoGraphics)
        {
            if (string.IsNullOrWhiteSpace(libraryPath))
            {
                IPCB_Library openLib = GetOpenPcbLibrary(null, out string openErr);
                if (openLib == null) return "Error: " + openErr;
                return BuildFootprintInLib(openLib, "open library", footprintName, specs, autoGraphics);
            }

            string openResult = OpenDocument(libraryPath);
            if (ToolResult.From(openResult).IsError) return openResult;

            StartPcbServer();
            object srv = GetPcbServerObject();
            IPCB_Library lib;
            try { lib = ((IPCB_ServerInterface)srv).Internal_GetCurrentPCBLibrary() as IPCB_Library; }
            catch (Exception ex) { return "Error: could not access the PCB library: " + ex.Message; }
            if (lib == null) return "Error: no current PCB library (is " + System.IO.Path.GetFileName(libraryPath) + " a .PcbLib open in Altium?).";

            return BuildFootprintInLib(lib, System.IO.Path.GetFileName(libraryPath), footprintName, specs, autoGraphics);
        }

        private static string BuildFootprintInLib(IPCB_Library lib, string libLabel, string footprintName, List<PadSpec> specs, bool autoGraphics)
        {
            try
            {
                var existing = IPCB_LibraryHelper.GetComponentByName(lib, footprintName);
                if (existing != null)
                {
                    OpenFootprintInLibrary(lib, footprintName);
                    if (!IsEmptyLibraryFootprint(lib, existing))
                        return "Error: footprint '" + footprintName + "' already contains geometry and is now selected. Inspect it before deciding whether to repair it; no geometry was overwritten.";
                }

                var comp = existing ?? CreateFootprintComponent(lib, footprintName);
                if (comp == null) return "Error: could not create the footprint component.";
                SelectLibraryFootprint(lib, footprintName);

                if (!(lib.Internal_GetState_Board() is IPCB_Board board)) return "Error: library board is unavailable.";

                // Reset the library board origin to (0,0) and the component reference point,
                // otherwise a freshly created PcbLib keeps its inherited origin offset and the
                // generated pads (centered on the footprint origin) land in the negative
                // quadrant while the origin crosshair stays off-screen.
                try { board.SetState_XOrigin(0); } catch (Exception ex) { Catch.Log(ex); }
                try { board.SetState_YOrigin(0); } catch (Exception ex) { Catch.Log(ex); }
                try { board.SetState_WorldXOrigin(0); } catch (Exception ex) { Catch.Log(ex); }
                try { board.SetState_WorldYOrigin(0); } catch (Exception ex) { Catch.Log(ex); }
                try { lib.SetCurrentComponentReference(0, 0); } catch (Exception ex) { Catch.Log(ex); }

                object srv = GetPcbServerObject();
                try { ((IPCB_ServerInterface)srv)?.PreProcess(); } catch (Exception ex) { Catch.Log(ex); }
                try { board.NewUndo(); } catch (Exception ex) { Catch.Log(ex); }
                try
                {
                    PopulateFootprintBoard(lib, board, specs, autoGraphics);
                }
                finally
                {
                    try { board.EndUndo(); } catch (Exception ex) { Catch.Log(ex); }
                    try { ((IPCB_ServerInterface)srv)?.PostProcess(); } catch (Exception ex) { Catch.Log(ex); }
                }

                // The selected library footprint owns the editor board. Switching or
                // transferring a detached component here can discard the new geometry.
                int displayedCount = CountLibraryFootprintPads(lib);
                if (displayedCount != specs.Count)
                    return "Error: footprint '" + footprintName + "' displays " + displayedCount + " of "
                        + specs.Count + " expected pads; the library was not saved.";
                try { lib.RefreshView(); } catch (Exception ex) { Catch.Log(ex); }
                try { board.Update_PCBGraphicalView(false, true); } catch (Exception ex) { Catch.Log(ex); }
                string save = SaveDocument(null);
                if (ToolResult.From(save).IsError) return "Error: footprint was created but could not be saved: " + save;
                var saved = OpenFootprintInLibrary(lib, footprintName);
                if (Convert.ToInt32(saved["PadCount"]) != specs.Count)
                    return "Error: footprint '" + footprintName + "' lost pads after saving/selecting; inspect the library before retrying.";
                return "Added footprint '" + footprintName + "' (" + specs.Count + " pads) to "
                    + libLabel + ". " + save + ". Current footprint: " + footprintName;
            }
            catch (Exception ex)
            {
                return "Error: " + ex.Message;
            }
        }

        /// <summary>
        /// Creates a footprint component in a .PcbLib: create + set pattern + register +
        /// make current. The SDK's one-shot AddComponent helper is unreliable across
        /// Altium versions (it returns null), so the component is created step-by-step.
        /// </summary>
        private static IPCB_LibComponent CreateFootprintComponent(IPCB_Library lib, string footprintName)
        {
            var placeholder = ReuseEmptyDefaultFootprint(lib, footprintName);
            if (placeholder != null) return placeholder;
            IPCB_LibComponent comp = null;
            try { comp = IPCB_LibraryHelper.CreateNewComponent(lib); } catch (Exception ex) { LogCatch("CreateFootprintComponent.Create", ex); }
            if (comp == null)
            {
                try
                {
                    object srv = GetPcbServerObject();
                    comp = ((IPCB_ServerInterface)srv).Internal_CreatePCBLibComp() as IPCB_LibComponent;
                }
                catch (Exception ex) { LogCatch("CreateFootprintComponent.Server", ex); }
            }
            if (comp == null)
            {
                try { comp = IPCB_LibraryHelper.AddComponent(lib, footprintName); } catch (Exception ex) { LogCatch("CreateFootprintComponent.Add", ex); }
                if (comp != null) return comp;
                return null;
            }

            try { comp.SetState_Pattern(footprintName); } catch (Exception ex) { LogCatch("CreateFootprintComponent.Pattern", ex); }
            try { comp.SetState_Description(footprintName); } catch (Exception ex) { Catch.Log(ex); }
            bool registered = false;
            try { registered = lib.RegisterComponent(comp); } catch (Exception ex) { LogCatch("CreateFootprintComponent.Register", ex); }
            if (!registered)
            {
                try { IPCB_LibraryHelper.RegisterComponent(lib, comp); } catch (Exception ex) { LogCatch("CreateFootprintComponent.RegisterHelper", ex); }
            }
            return comp;
        }

        private static IPCB_LibComponent ReuseEmptyDefaultFootprint(IPCB_Library lib, string footprintName)
        {
            if (lib.ComponentCount() != 1) return null;
            var comp = IPCB_LibraryHelper.GetComponent(lib, 0);
            if (comp == null || !string.Equals(comp.GetState_Pattern(), "PCBComponent_1", StringComparison.OrdinalIgnoreCase))
                return null;

            SelectLibraryFootprint(lib, comp.GetState_Pattern());
            if (!(lib.Internal_GetState_Board() is IPCB_Board board))
                throw new InvalidOperationException("Library board is unavailable.");
            // Check every primitive, including graphics; zero pads alone does not mean empty.
            var iterator = CreateBoardIterator(board)
                ?? throw new InvalidOperationException("Could not inspect the default footprint.");
            try
            {
                iterator.SetState_FilterAll();
                if (iterator.FirstPCBObject() != null) return null;
            }
            finally { DestroyBoardIterator(board, iterator); }

            comp.SetState_Pattern(footprintName);
            comp.SetState_Description(footprintName);
            return comp;
        }

        private static bool IsEmptyLibraryFootprint(IPCB_Library lib, IPCB_LibComponent comp)
        {
            SelectLibraryFootprint(lib, comp.GetState_Pattern());
            if (!(lib.Internal_GetState_Board() is IPCB_Board board))
                throw new InvalidOperationException("Library board is unavailable; the existing footprint was not changed.");
            var boardIterator = CreateBoardIterator(board)
                ?? throw new InvalidOperationException("Could not inspect existing footprint geometry; no changes made.");
            try
            {
                boardIterator.SetState_FilterAll();
                if (boardIterator.FirstPCBObject() != null) return false;
            }
            finally { DestroyBoardIterator(board, boardIterator); }

            object componentIterator = null;
            try
            {
                componentIterator = comp.Internal_GroupIterator_Create()
                    ?? throw new InvalidOperationException("Could not inspect stored footprint geometry; no changes made.");
                var iterator = (IPCB_GroupIterator)componentIterator;
                iterator.SetState_FilterAll();
                return iterator.Internal_FirstPCBObject() == null;
            }
            finally
            {
                if (componentIterator != null) comp.GroupIterator_Destroy(ref componentIterator);
            }
        }

        private static void PopulateFootprintBoard(IPCB_Library lib, IPCB_Board board, List<PadSpec> specs,
            bool autoGraphics, Func<PadSpec, IPCB_Pad> createPad = null)
        {
            if (createPad == null) createPad = CreateLibraryPad;
            foreach (PadSpec spec in specs)
                board.AddPCBObject(createPad(spec));
            int actualCount = CountLibraryFootprintPads(lib);
            if (actualCount != specs.Count)
                throw new InvalidOperationException("Footprint displays " + actualCount + " of " + specs.Count
                    + " expected pads after adding them to the editor board; the library was not saved.");
            if (autoGraphics) AddGeneratedFootprintGraphics(board, LibraryBoardPads(board));
        }

        private static IPCB_Pad CreateLibraryPad(PadSpec spec)
        {
            var pad = (IPCB_Pad)PcbCreate(PCB.TObjectId.ePadObject);
            pad.SetState_Name(spec.Name ?? "");
            pad.SetState_XLocation(MMsToCoord(spec.X));
            pad.SetState_YLocation(MMsToCoord(spec.Y));
            int sx = MMsToCoord(spec.SizeX);
            int sy = MMsToCoord(spec.SizeY);
            pad.SetState_TopXSize(sx);
            pad.SetState_TopYSize(sy);
            pad.SetState_MidXSize(sx);
            pad.SetState_MidYSize(sy);
            pad.SetState_BotXSize(sx);
            pad.SetState_BotYSize(sy);

            int shape = spec.Shape == "round" ? 1 : 2; // TShape: eRounded=1, eRectangular=2
            pad.SetState_TopShape(shape);
            pad.SetState_MidShape(shape);
            pad.SetState_BotShape(shape);

            bool throughHole = spec.Hole > 0.0001 || string.Equals(spec.Layer, "multilayer", StringComparison.OrdinalIgnoreCase);
            if (throughHole)
            {
                pad.SetState_HoleSize(MMsToCoord(spec.Hole > 0.0001 ? spec.Hole : 0.6));
                pad.SetState_Layer((int)TV6_Layer.eV6_MultiLayer);
            }
            else
            {
                pad.SetState_HoleSize(0);
                pad.SetState_Layer((int)TV6_Layer.eV6_TopLayer);
            }
            return pad;
        }

        /// <summary>Library inventory: detects library type and lists content counts.</summary>
        public static string LibInfo([Optional] string libraryPath)
        {
            if (string.IsNullOrWhiteSpace(libraryPath))
                return GetOpenLibraryInfo();
            string ext = System.IO.Path.GetExtension(libraryPath).ToLowerInvariant();
            switch (ext)
            {
                case ".schlib":
                    return "SchLib: " + CountEntries(SchLibListSymbols(libraryPath)) + " symbols.";
                case ".pcblib":
                    return "PcbLib: " + CountEntries(PcbLibListFootprints(libraryPath)) + " footprints.";
                case ".intlib":
                    return "IntLib (compiled): open the source .LibPkg to edit; use lib_open to inspect via Altium.";
                case ".dblib":
                case ".svndblib":
                    return "Database library: use cmp_db_tables / cmp_db_query.";
                default:
                    return "Unknown library type '" + ext + "'. Supported: .SchLib, .PcbLib, .IntLib, .DbLib.";
            }
        }

        /// <summary>Counts real entries, ignoring error rows returned by the list helpers.</summary>
        private static int CountEntries(List<Dictionary<string, object>> rows)
        {
            if (rows == null) return 0;
            int n = 0;
            foreach (var r in rows)
                if (r != null && !r.ContainsKey("error")) n++;
            return n;
        }
    }
}
