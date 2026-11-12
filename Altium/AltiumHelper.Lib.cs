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
                var ws = DXP.GlobalVars.DXPWorkSpace as DXP.IDXPWorkSpace;
                if (ws == null) return null;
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
                var ws = DXP.GlobalVars.DXPWorkSpace as DXP.IDXPWorkSpace;
                DXP.IDXPDocument focus = ws == null ? null : DXP.IDXPWorkSpaceHelper.DM_FocusedDocument(ws);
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
                var ws = DXP.GlobalVars.DXPWorkSpace as DXP.IDXPWorkSpace;
                DXP.IDXPDocument focus = ws == null ? null : DXP.IDXPWorkSpaceHelper.DM_FocusedDocument(ws);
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
                var ws = DXP.GlobalVars.DXPWorkSpace as DXP.IDXPWorkSpace;
                DXP.IDXPDocument focus = ws == null ? null : DXP.IDXPWorkSpaceHelper.DM_FocusedDocument(ws);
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
                var ws = DXP.GlobalVars.DXPWorkSpace as DXP.IDXPWorkSpace;
                if (ws == null) return null;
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
                var ws = DXP.GlobalVars.DXPWorkSpace as DXP.IDXPWorkSpace;
                DXP.IDXPDocument focus = ws == null ? null : DXP.IDXPWorkSpaceHelper.DM_FocusedDocument(ws);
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
                ISch_BasicContainer obj = it == null ? null : ISch_IteratorHelper.FirstSchObject(it);
                while (obj != null)
                {
                    var comp = obj as ISch_Component;
                    if (comp != null)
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
                    var pin = obj as ISch_Pin;
                    if (pin == null) return true;
                    double px = 0, py = 0;
                    SchLocation(pin, out px, out py);
                    pins.Add(new Dictionary<string, object>
                    {
                        ["designator"] = SafeStr(() => pin.GetState_Designator()),
                        ["name"] = SafeStr(() => pin.GetState_Name()),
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
                    var rect = obj as ISch_Rectangle;
                    if (rect == null) return true;
                    double rx = 0, ry = 0;
                    SchLocation(rect, out rx, out ry);
                    double cx = 0, cy = 0;
                    SchCorner(rect, out cx, out cy);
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
        /// The body rectangle is auto-sized (2.54 mm pin pitch, 7.62 mm pin length).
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

            try
            {
                if (replace)
                {
                    try
                    {
                        ISch_Component old = ISch_LibHelper.GetState_SchComponentByLibRef(lib, name);
                        if (old != null) ISch_LibHelper.RemoveSchComponent(lib, old);
                    }
                    catch (Exception ex) { Catch.Log(ex); }
                }

                var comp = (ISch_Component)SchCreate(SCH.TObjectId.eSchComponent);
                comp.SetState_LibReference(name);
                try { comp.SetState_PartCountNoPart0(0); } catch (Exception ex) { LogCatch("SchLibAddSymbol.PartCount", ex); }
                try { comp.SetState_CurrentPartID(1); } catch (Exception ex) { LogCatch("SchLibAddSymbol.CurrentPart", ex); }
                try { comp.SetState_PartIdLocked(false); } catch (Exception ex) { Catch.Log(ex); }
                if (!string.IsNullOrWhiteSpace(description))
                {
                    try { comp.SetState_ComponentDescription(description); } catch (Exception ex) { Catch.Log(ex); }
                }

                string pinErr = PopulateSymbolPins(comp, pinList);
                if (pinErr != null) return "Error: " + pinErr;

                ApplySymbolMeta(comp, designator, comment, footprint, pcbLibPath);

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

            try
            {
                ISch_Component comp = ISch_LibHelper.GetState_SchComponentByLibRef(lib, name);
                if (comp == null)
                    return "Error: symbol '" + name + "' not found in the library. Use sch_lib_list_symbols / get_open_library_info to learn the real names.";

                var toRemove = new List<ISch_BasicContainer>();
                ForEachSchObject(comp, SCH.TObjectId.ePin, "SchLibApplyPinData", child => { toRemove.Add(child); return true; });
                ForEachSchObject(comp, SCH.TObjectId.eRectangle, "SchLibApplyPinData", child => { toRemove.Add(child); return true; });
                foreach (ISch_BasicContainer child in toRemove)
                {
                    try { ISch_BasicContainerHelper.RemoveSchObject(comp, child); } catch (Exception ex) { Catch.Log(ex); }
                }

                string pinErr = PopulateSymbolPins(comp, pinList);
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
        private static string PopulateSymbolPins(ISch_Component comp, List<object> pinList)
        {
            try
            {
                var left = new List<Dictionary<string, object>>();
                var right = new List<Dictionary<string, object>>();
                var top = new List<Dictionary<string, object>>();
                var bottom = new List<Dictionary<string, object>>();
                foreach (object o in pinList)
                {
                    var pd = o as Dictionary<string, object> ?? Newtonsoft.Json.Linq.JObject.FromObject(o).ToObject<Dictionary<string, object>>();
                    switch ((DesignJson.Str(pd, "side", "left") ?? "left").ToLowerInvariant())
                    {
                        case "right": right.Add(pd); break;
                        case "top": top.Add(pd); break;
                        case "bottom": bottom.Add(pd); break;
                        default: left.Add(pd); break;
                    }
                }

                // Symbol geometry in millimetres. Every coordinate is converted to
                // Altium internal units via MMToSch (1 mil = 10000 internal units),
                // the same converters the PCB tools use - otherwise the library editor
                // renders the symbol collapsed at the origin.
                const double pitchMm = 2.54;      // 100 mil between pins
                const double pinLenMm = 7.62;     // 300 mil pin length
                int rows = Math.Max(1, Math.Max(left.Count, right.Count));
                double bodyH = rows * pitchMm;
                double bodyW = Math.Max(10.16, (MaxPinNameLen(left) + MaxPinNameLen(right)) * 1.524 + 5.08);
                int pinsAcross = Math.Max(top.Count, bottom.Count);
                if (pinsAcross > 1) bodyW = Math.Max(bodyW, (pinsAcross - 1) * pitchMm + 5.08);

                var rect = (ISch_Rectangle)SchCreate(SCH.TObjectId.eRectangle);
                try
                {
                    ISch_GraphicalObjectHelper.SetState_Location(rect, new DXP.Point { X = MMToSch(pinLenMm), Y = 0 });
                }
                catch (Exception ex)
                {
                    LogCatch("AddLibBody.RectLoc", ex);
                    try { (rect as ISch_GraphicalObject).SetState_Location(new DXP.Point { X = MMToSch(pinLenMm), Y = 0 }); }
                    catch (Exception ex2) { LogCatch("AddLibBody.RectLoc.Fallback", ex2); }
                }
                try
                {
                    ISch_RectangleHelper.SetState_Corner(rect, new DXP.Point { X = MMToSch(pinLenMm + bodyW), Y = MMToSch(bodyH) });
                }
                catch (Exception ex)
                {
                    LogCatch("AddLibBody.RectCorner", ex);
                    try { rect.SetState_Corner(new DXP.Point { X = MMToSch(pinLenMm + bodyW), Y = MMToSch(bodyH) }); }
                    catch (Exception ex2) { LogCatch("AddLibBody.RectCorner.Fallback", ex2); }
                }
                // Bind the body to part 1 / display mode 0 so the library editor renders it.
                try { (rect as ISch_GraphicalObject).SetState_OwnerPartId(1); } catch (Exception ex) { Catch.Log(ex); }
                try { (rect as ISch_GraphicalObject).SetState_OwnerPartDisplayMode(0); } catch (Exception ex) { Catch.Log(ex); }
                try { rect.SetState_Transparent(true); } catch (Exception ex) { Catch.Log(ex); }
                ISch_BasicContainerHelper.AddSchObject(comp, rect);

                double centerX = pinLenMm + bodyW / 2;
                for (int i = 0; i < left.Count; i++)
                    AddLibPin(comp, left[i], 0, bodyH - i * pitchMm, pinLenMm, 0);
                for (int i = 0; i < right.Count; i++)
                    AddLibPin(comp, right[i], pinLenMm + bodyW + pinLenMm, bodyH - i * pitchMm, pinLenMm, 2);
                double topStart = centerX - ((top.Count - 1) * pitchMm) / 2;
                for (int i = 0; i < top.Count; i++)
                    AddLibPin(comp, top[i], topStart + i * pitchMm, bodyH + pinLenMm, pinLenMm, 1);
                double bottomStart = centerX - ((bottom.Count - 1) * pitchMm) / 2;
                for (int i = 0; i < bottom.Count; i++)
                    AddLibPin(comp, bottom[i], bottomStart + i * pitchMm, -pinLenMm, pinLenMm, 3);
                return null;
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
        }

        /// <summary>
        /// Sets the component designator/comment text and links the footprint model
        /// (PCBLIB) when provided. All steps are best-effort and never throw.
        /// </summary>
        private static void ApplySymbolMeta(ISch_Component comp, string designator, string comment, string footprint, string pcbLibPath)
        {
            if (!string.IsNullOrWhiteSpace(designator))
            {
                try
                {
                    ISch_Designator d = ISch_ComponentHelper.GetState_SchDesignator(comp);
                    if (d != null) d.SetState_Text(designator);
                }
                catch (Exception ex) { LogCatch("SchLibAddSymbol.Designator", ex); }
            }
            if (!string.IsNullOrWhiteSpace(comment))
            {
                try
                {
                    ISch_Parameter c = ISch_ComponentHelper.GetState_SchComment(comp);
                    if (c != null) c.SetState_Text(comment);
                }
                catch (Exception ex) { LogCatch("SchLibAddSymbol.Comment", ex); }
            }
            if (!string.IsNullOrWhiteSpace(footprint))
            {
                try
                {
                    ISch_Implementation impl = ISch_ComponentHelper.AddSchImplementation(comp);
                    if (impl != null)
                    {
                        impl.SetState_ModelType("PCBLIB");
                        impl.SetState_ModelName(footprint);
                        try { impl.SetState_Description(footprint); } catch (Exception ex) { Catch.Log(ex); }
                        if (!string.IsNullOrWhiteSpace(pcbLibPath))
                        {
                            try { impl.AddDataFileLink("PCBLIB", pcbLibPath, ""); } catch (Exception ex) { Catch.Log(ex); }
                        }
                    }
                }
                catch (Exception ex) { LogCatch("SchLibAddSymbol.Footprint", ex); }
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
                ISch_BasicContainer obj = it == null ? null : ISch_IteratorHelper.FirstSchObject(it);
                while (obj != null)
                {
                    var c = obj as ISch_Component;
                    if (c != null && !ReferenceEquals(c, keep) && LooksLikeDefaultPlaceholder(c))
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
                if (m != null) m.Invoke(lib, null);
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
            string name = DesignJson.Str(pd, "name", designator) ?? "";
            string electrical = DesignJson.Str(pd, "electrical", "passive") ?? "passive";

            var pin = (ISch_Pin)SchCreate(SCH.TObjectId.ePin);
            try { pin.SetState_Designator(designator); } catch (Exception ex) { Catch.Log(ex); }
            try { pin.SetState_Name(name); } catch (Exception ex) { Catch.Log(ex); }
            try { pin.SetState_PinLength(MMToSch(pinLen)); } catch (Exception ex) { Catch.Log(ex); }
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
                catch (Exception ex2) { LogCatch("AddLibPin.Location.Fallback", ex2); }
            }
            // Bind the pin to part 1 / display mode 0 so the editor actually renders it.
            try { (pin as ISch_GraphicalObject).SetState_OwnerPartId(1); } catch (Exception ex) { Catch.Log(ex); }
            try { (pin as ISch_GraphicalObject).SetState_OwnerPartDisplayMode(0); } catch (Exception ex) { Catch.Log(ex); }
            TrySetPinElectrical(pin, electrical);
            if (orientation != 0)
            {
                // TRotationBy90 is 0..3 (eRotate0..eRotate270). Passing degrees (90/180/270)
                // corrupts the stored byte and makes the editor render the pin at origin.
                try { pin.SetState_Orientation(orientation); } catch (Exception ex) { LogCatch("AddLibPin.Orientation", ex); }
            }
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

            try
            {
                var lib = ((IPCB_ServerInterface)srv).Internal_LoadPCBLibraryFromFile(libraryPath) as IPCB_Library;
                if (lib != null) return lib;
            }
            catch (Exception ex) { LogCatch("GetOpenPcbLibrary.Load", ex); }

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
            try
            {
                int n = lib.ComponentCount();
                for (int i = 0; i < n; i++)
                {
                    var comp = IPCB_LibraryHelper.GetComponent(lib, i);
                    if (comp == null) continue;
                    result.Add(new Dictionary<string, object>
                    {
                        ["Name"] = SafeStr(() => comp.GetState_Pattern()),
                        ["PadCount"] = CountComponentPads(lib, comp),
                        ["Height_mm"] = Math.Round(CoordToMMs(SafeInt(() => comp.GetState_Height())), 3)
                    });
                }
            }
            catch (Exception ex) { LogCatch("PcbLibListFootprints", ex); }
            return result;
        }

        /// <summary>Counts the pads owned by one footprint component inside a .PcbLib.</summary>
        private static int CountComponentPads(IPCB_Library lib, IPCB_LibComponent comp)
        {
            try
            {
                int count = 0;
                object boardObj = lib.Internal_GetState_Board();
                var board = boardObj as IPCB_Board;
                if (board == null) return 0;
                ForEachPcbObject(board, PCB.TObjectId.ePadObject, "CountComponentPads", p =>
                {
                    var pad = p as IPCB_Pad;
                    if (pad == null) return true;
                    try
                    {
                        var owner = IPCB_PrimitiveHelper.GetState_Component(pad);
                        if (owner != null && ReferenceEquals(owner, comp)) count++;
                    }
                    catch (Exception ex) { Catch.Log(ex); }
                    return true;
                });
                return count;
            }
            catch { return 0; }
        }

        /// <summary>
        /// Adds a footprint to a .PcbLib from raw pad data. pads: JSON array of
        /// {"name":"1","x":0,"y":0,"size_x":1.5,"size_y":0.9,"hole":0,"shape":"rect"|"round","layer":"top"|"multilayer"}
        /// (all mm, origin = footprint center). The library is saved afterwards.
        /// </summary>
        public static string PcbLibAddPads([Optional] string libraryPath, string footprintName, string pads, bool autoGraphics = true)
        {
            if (string.IsNullOrWhiteSpace(footprintName)) return "Error: footprintName is required.";
            List<object> padList;
            try { padList = Newtonsoft.Json.JsonConvert.DeserializeObject<List<object>>(pads ?? "[]"); }
            catch (Exception ex) { return "Error: pads JSON parse failed: " + ex.Message; }
            if (padList == null || padList.Count == 0) return "Error: pads array is empty.";

            var specs = new List<PadSpec>();
            foreach (object o in padList)
            {
                var pd = o as Dictionary<string, object> ?? Newtonsoft.Json.Linq.JObject.FromObject(o).ToObject<Dictionary<string, object>>();
                specs.Add(new PadSpec
                {
                    Name = DesignJson.Str(pd, "name", (specs.Count + 1).ToString()),
                    X = DesignJson.Num(pd, "x"),
                    Y = DesignJson.Num(pd, "y"),
                    SizeX = DesignJson.Num(pd, "size_x", 1.0),
                    SizeY = DesignJson.Num(pd, "size_y", 1.0),
                    Hole = DesignJson.Num(pd, "hole", 0),
                    Shape = DesignJson.Str(pd, "shape", "rect"),
                    Layer = DesignJson.Str(pd, "layer", "top")
                });
            }
            return PcbLibBuildFootprint(libraryPath, footprintName, specs, autoGraphics);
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
                if (existing != null) return "Error: footprint '" + footprintName + "' already exists in the library.";

                var comp = CreateFootprintComponent(lib, footprintName);
                if (comp == null) return "Error: could not create the footprint component.";
                IPCB_LibraryHelper.SetState_CurrentComponent(lib, comp);

                var board = lib.Internal_GetState_Board() as IPCB_Board;
                if (board == null) return "Error: library board is unavailable.";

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
                foreach (PadSpec spec in specs)
                    AddLibraryPad(board, spec);
                if (autoGraphics) AddGeneratedFootprintGraphics(lib, board, comp);
                try { board.EndUndo(); } catch (Exception ex) { Catch.Log(ex); }
                try { ((IPCB_ServerInterface)srv)?.PostProcess(); } catch (Exception ex) { Catch.Log(ex); }

                try { lib.RefreshView(); } catch (Exception ex) { Catch.Log(ex); }
                try { board.Update_PCBGraphicalView(false, true); } catch (Exception ex) { Catch.Log(ex); }
                string save = SaveDocument(null);
                return "Added footprint '" + footprintName + "' (" + specs.Count + " pads) to "
                    + libLabel + ". " + save;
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

        private static void AddLibraryPad(IPCB_Board board, PadSpec spec)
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
            board.AddPCBObject(pad);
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
