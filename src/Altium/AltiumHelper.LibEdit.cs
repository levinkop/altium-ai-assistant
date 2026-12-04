extern alias SDKInterfaces;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DXP;
using PCB;
using SCH;

namespace AI.Assistant
{
    /// <summary>
    /// Library graphics editing: silkscreen/courtyard/RefDes and free graphics in .PcbLib
    /// footprints, extruded 3D bodies, symbol graphics in .SchLib, and symbol/footprint
    /// deletion. Every public static method with simple parameters is auto-registered as an
    /// MCP tool by <see cref="SdkToolGenerator"/>.
    /// </summary>
    public static partial class AltiumHelper
    {
        // ------------------------------------------------------------------ PCB library graphics

        private static string WithPcbLibrary(string libraryPath, Func<IPCB_Library, IPCB_Board, string> edit)
        {
            string resolvedPath = libraryPath;
            if (string.IsNullOrWhiteSpace(resolvedPath))
            {
                resolvedPath = LibraryDocFullPath("PCBLIB");
                if (string.IsNullOrWhiteSpace(resolvedPath)) resolvedPath = FindOpenLibraryPath("", "PCBLIB");
            }
            else if (!File.Exists(resolvedPath))
            {
                string found = FindOpenLibraryPath(resolvedPath, "PCBLIB");
                if (!string.IsNullOrWhiteSpace(found)) resolvedPath = found;
            }

            IPCB_Library lib = GetOpenPcbLibrary(resolvedPath, out string err);
            if (lib == null) return "Error: " + err;
            try
            {
                StartPcbServer();
                if (!(lib.Internal_GetState_Board() is IPCB_Board board)) return "Error: library board is unavailable.";
                LibrarySavePath = string.IsNullOrWhiteSpace(resolvedPath) ? null : resolvedPath;
                return edit(lib, board);
            }
            catch (Exception ex) { return "Error: " + ex.Message; }
            finally { LibrarySavePath = null; }
        }

        /// <summary>Path used to save a .PcbLib after a graphics edit (set by WithPcbLibrary).</summary>
        [ThreadStatic]
        private static string LibrarySavePath;

        /// <summary>Saves a PCB library to its file when known, otherwise saves the focused doc.</summary>
        private static string SavePcbLibrary(IPCB_Library lib)
        {
            string path = LibrarySavePath;
            if (string.IsNullOrWhiteSpace(path))
            {
                try
                {
                    if (lib.Internal_GetState_Board() is IPCB_Board board) path = SafeStr(() => board.GetState_FileName());
                }
                catch (Exception ex) { Catch.Log(ex); }
            }
            if (string.IsNullOrWhiteSpace(path))
            {
                string save = SaveDocument(null);
                return save + " (library has no file path yet - use save_document with fullPath).";
            }
            // Save through the editor so its current board is committed to the library.
            string focused = OpenDocument(path);
            if (ToolResult.From(focused).IsError) return focused;
            string result = SaveDocument(null);
            if (!ToolResult.From(result).IsError) FitLibraryObjects(lib.Internal_GetState_Board() as IPCB_Board);
            return result;
        }

        private static IPCB_LibComponent FindLibComponent(IPCB_Library lib, string footprintName)
        {
            try { return IPCB_LibraryHelper.GetComponentByName(lib, footprintName); }
            catch (Exception ex) { LogCatch("FindLibComponent", ex); return null; }
        }

        private static List<IPCB_Pad> ComponentPads(IPCB_LibComponent comp)
        {
            var pads = new List<IPCB_Pad>();
            object iterator = null;
            try
            {
                iterator = comp.Internal_GroupIterator_Create() ?? throw new InvalidOperationException("Could not inspect footprint pads.");
                var it = (IPCB_GroupIterator)iterator;
                it.SetState_FilterAll();
                it.AddFilter_ObjectSet(new SDKInterfaces::PCB.TObjectSet(PCB.TObjectId.ePadObject));
                it.AddFilter_AllLayers();
                object item = it.Internal_FirstPCBObject();
                while (item != null)
                {
                    if (item is IPCB_Pad pad) pads.Add(pad);
                    item = it.Internal_NextPCBObject();
                }
            }
            finally
            {
                if (iterator != null) comp.GroupIterator_Destroy(ref iterator);
            }
            return pads;
        }

        private static bool TryPadBounds(IPCB_Board board, List<IPCB_Pad> pads, out double minX, out double minY, out double maxX, out double maxY)
        {
            minX = minY = double.MaxValue;
            maxX = maxY = double.MinValue;
            bool any = false;
            foreach (IPCB_Pad pad in pads)
            {
                try
                {
                    double cx = CoordToMMs(pad.GetState_XLocation() - board.GetState_XOrigin());
                    double cy = CoordToMMs(pad.GetState_YLocation() - board.GetState_YOrigin());
                    double sx = CoordToMMs(pad.GetState_TopXSize());
                    double sy = CoordToMMs(pad.GetState_TopYSize());
                    minX = Math.Min(minX, cx - sx / 2); maxX = Math.Max(maxX, cx + sx / 2);
                    minY = Math.Min(minY, cy - sy / 2); maxY = Math.Max(maxY, cy + sy / 2);
                    any = true;
                }
                catch (Exception ex) { Catch.Log(ex); }
            }
            return any;
        }

        private static int LibraryX(IPCB_Board board, double localMm)
        {
            return checked(board.GetState_XOrigin() + MMsToCoord(localMm));
        }

        private static int LibraryY(IPCB_Board board, double localMm)
        {
            return checked(board.GetState_YOrigin() + MMsToCoord(localMm));
        }

        private static void AddLibTrack(IPCB_Board board, int layer, double x1, double y1, double x2, double y2, double widthMm)
        {
            var track = (IPCB_Track)PcbCreate(PCB.TObjectId.eTrackObject);
            track.SetState_X1(LibraryX(board, x1));
            track.SetState_Y1(LibraryY(board, y1));
            track.SetState_X2(LibraryX(board, x2));
            track.SetState_Y2(LibraryY(board, y2));
            track.SetState_Width(MMsToCoord(widthMm));
            track.SetState_Layer(layer);
            board.AddPCBObject(track);
        }

        private static void AddLibRect(IPCB_Board board, int layer, double x1, double y1, double x2, double y2, double widthMm)
        {
            AddLibTrack(board, layer, x1, y1, x2, y1, widthMm);
            AddLibTrack(board, layer, x2, y1, x2, y2, widthMm);
            AddLibTrack(board, layer, x2, y2, x1, y2, widthMm);
            AddLibTrack(board, layer, x1, y2, x1, y1, widthMm);
        }

        private static void AddLibArc(IPCB_Board board, int layer, double cx, double cy, double radius, double start, double end, double widthMm)
        {
            var arc = (IPCB_Arc)PcbCreate(PCB.TObjectId.eArcObject);
            arc.SetState_CenterX(LibraryX(board, cx));
            arc.SetState_CenterY(LibraryY(board, cy));
            arc.SetState_Radius(MMsToCoord(radius));
            arc.SetState_StartAngle(start);
            arc.SetState_EndAngle(end);
            arc.SetState_LineWidth(MMsToCoord(widthMm));
            arc.SetState_Layer(layer);
            board.AddPCBObject(arc);
        }

        private static void AddLibText(IPCB_Board board, int layer, string text, double x, double y, double heightMm, double rotation, bool mirror)
        {
            var txt = (IPCB_Text)PcbCreate(PCB.TObjectId.eTextObject);
            txt.SetState_Text(text ?? "");
            txt.SetState_XLocation(LibraryX(board, x));
            txt.SetState_YLocation(LibraryY(board, y));
            txt.SetState_Size(MMsToCoord(heightMm));
            txt.SetState_Layer(layer);
            try { txt.SetState_Rotation(rotation); } catch (Exception ex) { Catch.Log(ex); }
            try { txt.SetState_Mirror(mirror); } catch (Exception ex) { Catch.Log(ex); }
            board.AddPCBObject(txt);
        }

        /// <summary>
        /// Adds silkscreen outline (rectangle around the pads), reference designator text and
        /// a courtyard on Mechanical 15 to a footprint. margin_mm = silk offset from pads,
        /// courtyard_mm = additional courtyard offset. Detects the assembly side from the pads.
        /// </summary>
        public static string PcbLibAddSilkCourtyard(string footprintName, double margin_mm = 0.15, double courtyard_mm = 0.25, string libraryPath = null)
        {
            if (string.IsNullOrWhiteSpace(footprintName)) return "Error: footprintName is required.";
            return WithPcbLibrary(libraryPath, (lib, board) =>
            {
                IPCB_LibComponent comp = FindLibComponent(lib, footprintName);
                if (comp == null) return "Error: footprint '" + footprintName + "' not found in the library.";
                SelectLibraryFootprint(lib, footprintName);
                List<IPCB_Pad> pads = LibraryBoardPads(board);
                if (pads.Count == 0) return "Error: footprint '" + footprintName + "' has no pads - add pads first.";

                if (!TryPadBounds(board, pads, out double minX, out double minY, out double maxX, out double maxY)) return "Error: could not read pad bounds.";

                bool bottom = pads.Any(p => SafeStr(() => LayerNameOf(p)).IndexOf("bottom", StringComparison.OrdinalIgnoreCase) >= 0);
                int overlay = (int)(bottom ? TV6_Layer.eV6_BottomOverlay : TV6_Layer.eV6_TopOverlay);
                int courtyard = (int)TV6_Layer.eV6_Mechanical15;

                object srv = GetPcbServerObject();
                try { ((IPCB_ServerInterface)srv)?.PreProcess(); } catch (Exception ex) { Catch.Log(ex); }
                try { board.NewUndo(); } catch (Exception ex) { Catch.Log(ex); }
                try
                {
                    SelectLibraryFootprint(lib, footprintName);

                    AddLibRect(board, overlay, minX - margin_mm, minY - margin_mm, maxX + margin_mm, maxY + margin_mm, 0.15);
                    AddLibRect(board, courtyard, minX - margin_mm - courtyard_mm, minY - margin_mm - courtyard_mm,
                        maxX + margin_mm + courtyard_mm, maxY + margin_mm + courtyard_mm, 0.05);
                    AddLibText(board, overlay, ".Designator", minX - margin_mm, maxY + margin_mm + 0.3, 1.0, 0, bottom);
                }
                finally
                {
                    try { board.EndUndo(); } catch (Exception ex) { Catch.Log(ex); }
                    try { ((IPCB_ServerInterface)srv)?.PostProcess(); } catch (Exception ex) { Catch.Log(ex); }
                }
                try { lib.RefreshView(); } catch (Exception ex) { Catch.Log(ex); }
                string save = SavePcbLibrary(lib);
                if (ToolResult.From(save).IsError) return save;
                return "Added silkscreen, courtyard and RefDes to '" + footprintName + "'. " + save;
            });
        }

        /// <summary>
        /// Adds free graphics to a footprint. graphicsJson: JSON array of objects:
        /// {"type":"line","layer":"Top Overlay","x1":..,"y1":..,"x2":..,"y2":..,"width":0.15}
        /// {"type":"rect","layer":..,"x1":..,"y1":..,"x2":..,"y2":..,"width":0.15}
        /// {"type":"circle","layer":..,"cx":..,"cy":..,"radius":..,"width":0.15}
        /// {"type":"arc","layer":..,"cx":..,"cy":..,"radius":..,"start":0,"end":180,"width":0.15}
        /// {"type":"fill","layer":..,"x1":..,"y1":..,"x2":..,"y2":..}
        /// {"type":"text","layer":..,"x":..,"y":..,"text":"REF**","height":1,"rotation":0,"mirror":false}
        /// </summary>
        public static string PcbLibAddGraphics(string footprintName, string graphicsJson, string libraryPath = null)
        {
            if (string.IsNullOrWhiteSpace(footprintName)) return "Error: footprintName is required.";
            List<object> items;
            try { items = Newtonsoft.Json.JsonConvert.DeserializeObject<List<object>>(graphicsJson ?? "[]"); }
            catch (Exception ex) { return "Error: graphics JSON parse failed: " + ex.Message; }
            if (items == null || items.Count == 0) return "Error: graphics array is empty.";

            return WithPcbLibrary(libraryPath, (lib, board) =>
            {
                IPCB_LibComponent comp = FindLibComponent(lib, footprintName);
                if (comp == null) return "Error: footprint '" + footprintName + "' not found in the library.";

                object srv = GetPcbServerObject();
                int added = 0;
                try { ((IPCB_ServerInterface)srv)?.PreProcess(); } catch (Exception ex) { Catch.Log(ex); }
                try { board.NewUndo(); } catch (Exception ex) { Catch.Log(ex); }
                try
                {
                    SelectLibraryFootprint(lib, footprintName);
                    foreach (object raw in items)
                    {
                        var g = raw as Dictionary<string, object>
                            ?? Newtonsoft.Json.Linq.JObject.FromObject(raw).ToObject<Dictionary<string, object>>();
                        string type = DesignJson.Str(g, "type", "line").Trim().ToLowerInvariant();
                        int layer = LayerFromName(DesignJson.Str(g, "layer", "Top Overlay"));
                        double width = DesignJson.Num(g, "width", 0.15);
                        switch (type)
                        {
                            case "line":
                                AddLibTrack(board, layer, DesignJson.Num(g, "x1"), DesignJson.Num(g, "y1"),
                                    DesignJson.Num(g, "x2"), DesignJson.Num(g, "y2"), width);
                                added++;
                                break;
                            case "rect":
                            case "rectangle":
                                AddLibRect(board, layer, DesignJson.Num(g, "x1"), DesignJson.Num(g, "y1"),
                                    DesignJson.Num(g, "x2"), DesignJson.Num(g, "y2"), width);
                                added++;
                                break;
                            case "circle":
                                AddLibArc(board, layer, DesignJson.Num(g, "cx"), DesignJson.Num(g, "cy"),
                                    DesignJson.Num(g, "radius"), 0, 360, width);
                                added++;
                                break;
                            case "arc":
                                AddLibArc(board, layer, DesignJson.Num(g, "cx"), DesignJson.Num(g, "cy"),
                                    DesignJson.Num(g, "radius"), DesignJson.Num(g, "start"), DesignJson.Num(g, "end", 180), width);
                                added++;
                                break;
                            case "fill":
                                var fill = (IPCB_Fill)PcbCreate(PCB.TObjectId.eFillObject);
                                fill.SetState_LocationX(LibraryX(board, Math.Min(DesignJson.Num(g, "x1"), DesignJson.Num(g, "x2"))));
                                fill.SetState_LocationY(LibraryY(board, Math.Min(DesignJson.Num(g, "y1"), DesignJson.Num(g, "y2"))));
                                fill.SetState_Width(MMsToCoord(Math.Abs(DesignJson.Num(g, "x2") - DesignJson.Num(g, "x1"))));
                                fill.SetState_Length(MMsToCoord(Math.Abs(DesignJson.Num(g, "y2") - DesignJson.Num(g, "y1"))));
                                fill.SetState_Layer(layer);
                                board.AddPCBObject(fill);
                                added++;
                                break;
                            case "text":
                                AddLibText(board, layer, DesignJson.Str(g, "text", ""), DesignJson.Num(g, "x"), DesignJson.Num(g, "y"),
                                    DesignJson.Num(g, "height", 1.0), DesignJson.Num(g, "rotation"), DesignJson.Bool(g, "mirror"));
                                added++;
                                break;
                        }
                    }
                }
                finally
                {
                    try { board.EndUndo(); } catch (Exception ex) { Catch.Log(ex); }
                    try { ((IPCB_ServerInterface)srv)?.PostProcess(); } catch (Exception ex) { Catch.Log(ex); }
                }
                try { lib.RefreshView(); } catch (Exception ex) { Catch.Log(ex); }
                string save = SavePcbLibrary(lib);
                if (ToolResult.From(save).IsError) return save;
                return "Added " + added + " graphic object(s) to '" + footprintName + "'. " + save;
            });
        }

        /// <summary>
        /// Adds an extruded 3D body to a footprint (over the pad bounds, or an explicit
        /// length/width). height_mm is the body height (default 1 mm).
        /// </summary>
        public static string PcbLibAdd3DBody(string footprintName, double height_mm = 1.0, double length_mm = 0, double width_mm = 0, string libraryPath = null)
        {
            if (string.IsNullOrWhiteSpace(footprintName)) return "Error: footprintName is required.";
            if (height_mm <= 0) return "Error: height_mm must be positive.";
            return WithPcbLibrary(libraryPath, (lib, board) =>
            {
                IPCB_LibComponent comp = FindLibComponent(lib, footprintName);
                if (comp == null) return "Error: footprint '" + footprintName + "' not found in the library.";
                List<IPCB_Pad> pads = ComponentPads(comp);
                if (!TryPadBounds(board, pads, out double minX, out double minY, out double maxX, out double maxY)) return "Error: footprint has no pads; pass explicit length_mm/width_mm.";
                if (length_mm > 0 && width_mm > 0)
                {
                    double cx = (minX + maxX) / 2, cy = (minY + maxY) / 2;
                    minX = cx - length_mm / 2; maxX = cx + length_mm / 2;
                    minY = cy - width_mm / 2; maxY = cy + width_mm / 2;
                }

                object srv = GetPcbServerObject();
                try { ((IPCB_ServerInterface)srv)?.PreProcess(); } catch (Exception ex) { Catch.Log(ex); }
                try { board.NewUndo(); } catch (Exception ex) { Catch.Log(ex); }
                try
                {
                    SelectLibraryFootprint(lib, footprintName);
                    var body = (IPCB_ComponentBody)PcbCreate(PCB.TObjectId.eComponentBodyObject);
                    body.SetState_Layer((int)TV6_Layer.eV6_TopLayer);

                    var contour = (IPCB_Contour)((IPCB_ServerInterface)srv).Internal_PCBContourFactory();
                    contour.AddPoint(LibraryX(board, minX), LibraryY(board, minY));
                    contour.AddPoint(LibraryX(board, maxX), LibraryY(board, minY));
                    contour.AddPoint(LibraryX(board, maxX), LibraryY(board, maxY));
                    contour.AddPoint(LibraryX(board, minX), LibraryY(board, maxY));
                    body.SetOutlineContour(contour);

                    object model = body.Internal_ModelFactory_CreateExtruded(0, MMsToCoord(height_mm), 0xFF808080);
                    if (model != null)
                    {
                        body.SetModel(model);
                        body.SetState_FromModel();
                    }
                    board.AddPCBObject(body);
                }
                finally
                {
                    try { board.EndUndo(); } catch (Exception ex) { Catch.Log(ex); }
                    try { ((IPCB_ServerInterface)srv)?.PostProcess(); } catch (Exception ex) { Catch.Log(ex); }
                }
                try { lib.RefreshView(); } catch (Exception ex) { Catch.Log(ex); }
                string save = SavePcbLibrary(lib);
                if (ToolResult.From(save).IsError) return save;
                return "Added extruded 3D body (" + height_mm + " mm) to '" + footprintName + "'. " + save;
            });
        }

        /// <summary>
        /// Embeds a STEP/3D model file into a footprint (a 3D body linked to the model).
        /// modelPath is the full path to the .step/.stp file.
        /// </summary>
        public static string PcbLibAdd3DModel(string footprintName, string modelPath, string libraryPath = null)
        {
            if (string.IsNullOrWhiteSpace(footprintName)) return "Error: footprintName is required.";
            if (string.IsNullOrWhiteSpace(modelPath)) return "Error: modelPath is required.";
            if (!File.Exists(modelPath)) return "Error: 3D model not found: " + modelPath;
            return WithPcbLibrary(libraryPath, (lib, board) =>
            {
                IPCB_LibComponent comp = FindLibComponent(lib, footprintName);
                if (comp == null) return "Error: footprint '" + footprintName + "' not found in the library.";

                object srv = GetPcbServerObject();
                try { ((IPCB_ServerInterface)srv)?.PreProcess(); } catch (Exception ex) { Catch.Log(ex); }
                try { board.NewUndo(); } catch (Exception ex) { Catch.Log(ex); }
                try
                {
                    SelectLibraryFootprint(lib, footprintName);
                    var body = (IPCB_ComponentBody)PcbCreate(PCB.TObjectId.eComponentBodyObject);
                    body.SetState_Layer((int)TV6_Layer.eV6_TopLayer);
                    object model = body.Internal_ModelFactory_FromFilename(modelPath, false);
                    if (model == null) return "Error: Altium could not load the 3D model " + modelPath + ".";
                    body.SetModel(model);
                    body.SetState_FromModel();
                    board.AddPCBObject(body);
                }
                finally
                {
                    try { board.EndUndo(); } catch (Exception ex) { Catch.Log(ex); }
                    try { ((IPCB_ServerInterface)srv)?.PostProcess(); } catch (Exception ex) { Catch.Log(ex); }
                }
                try { lib.RefreshView(); } catch (Exception ex) { Catch.Log(ex); }
                string save = SavePcbLibrary(lib);
                if (ToolResult.From(save).IsError) return save;
                return "Embedded 3D model " + Path.GetFileName(modelPath) + " into '" + footprintName + "'. " + save;
            });
        }

        /// <summary>Deletes a footprint from a .PcbLib.</summary>
        public static string PcbLibDeleteFootprint(string footprintName, string libraryPath = null)
        {
            if (string.IsNullOrWhiteSpace(footprintName)) return "Error: footprintName is required.";
            return WithPcbLibrary(libraryPath, (lib, board) =>
            {
                IPCB_LibComponent comp = FindLibComponent(lib, footprintName);
                if (comp == null) return "Error: footprint '" + footprintName + "' not found in the library.";
                try { IPCB_LibraryHelper.DeRegisterComponent(lib, comp); } catch (Exception ex) { Catch.Log(ex); }
                IPCB_LibComponent toRemove = comp;
                try { IPCB_LibraryHelper.RemoveComponent(lib, ref toRemove); } catch (Exception ex) { Catch.Log(ex); }
                try { lib.RefreshView(); } catch (Exception ex) { Catch.Log(ex); }
                string save = SavePcbLibrary(lib);
                if (ToolResult.From(save).IsError) return save;
                return "Deleted footprint '" + footprintName + "'. " + save;
            });
        }

        // ------------------------------------------------------------------ SCH library graphics

        /// <summary>
        /// Adds graphics to a symbol in a .SchLib. graphicsJson: JSON array of objects:
        /// {"type":"line","x1":..,"y1":..,"x2":..,"y2":..,"width":..}
        /// {"type":"rect","x1":..,"y1":..,"x2":..,"y2":..,"width":..,"solid":false}
        /// {"type":"polyline","points":"[[x,y],...]","width":..}
        /// {"type":"arc","cx":..,"cy":..,"radius":..,"start":0,"end":180,"width":..}
        /// {"type":"text","x":..,"y":..,"text":"...","size":..}
        /// Coordinates are millimetres.
        /// </summary>
        public static string SchLibAddGraphics(string symbolName, string graphicsJson, string libraryPath = null)
        {
            if (string.IsNullOrWhiteSpace(symbolName)) return "Error: symbolName is required.";
            List<object> items;
            try { items = Newtonsoft.Json.JsonConvert.DeserializeObject<List<object>>(graphicsJson ?? "[]"); }
            catch (Exception ex) { return "Error: graphics JSON parse failed: " + ex.Message; }
            if (items == null || items.Count == 0) return "Error: graphics array is empty.";

            ISch_Lib lib = GetSchLibrary(libraryPath, out string err, out string savePath);
            if (lib == null) return "Error: " + err;
            ISch_Component comp = ISch_LibHelper.GetState_SchComponentByLibRef(lib, symbolName);
            if (comp == null) return "Error: symbol '" + symbolName + "' not found in the library.";

            try
            {
                int added = 0;
                foreach (object raw in items)
                {
                    var g = raw as Dictionary<string, object>
                        ?? Newtonsoft.Json.Linq.JObject.FromObject(raw).ToObject<Dictionary<string, object>>();
                    string type = DesignJson.Str(g, "type", "line").Trim().ToLowerInvariant();
                    switch (type)
                    {
                        case "line":
                            added += AddSchLibLine(comp, DesignJson.Num(g, "x1"), DesignJson.Num(g, "y1"),
                                DesignJson.Num(g, "x2"), DesignJson.Num(g, "y2"), DesignJson.Num(g, "width", 1));
                            break;
                        case "rect":
                        case "rectangle":
                            added += AddSchLibRect(comp, DesignJson.Num(g, "x1"), DesignJson.Num(g, "y1"),
                                DesignJson.Num(g, "x2"), DesignJson.Num(g, "y2"),
                                DesignJson.Num(g, "width", 1), DesignJson.Bool(g, "solid"));
                            break;
                        case "polyline":
                            added += AddSchLibPolyline(comp, DesignJson.Str(g, "points"), DesignJson.Num(g, "width", 1));
                            break;
                        case "arc":
                            added += AddSchLibArc(comp, DesignJson.Num(g, "cx"), DesignJson.Num(g, "cy"),
                                DesignJson.Num(g, "radius"), DesignJson.Num(g, "start"), DesignJson.Num(g, "end", 180),
                                DesignJson.Num(g, "width", 1));
                            break;
                        case "text":
                            added += AddSchLibText(comp, DesignJson.Str(g, "text", ""), DesignJson.Num(g, "x"),
                                DesignJson.Num(g, "y"), DesignJson.Num(g, "size", 10));
                            break;
                    }
                }
                SchRefreshLib(lib);
                if (!string.IsNullOrEmpty(savePath))
                    try { lib.SaveToFile(savePath); } catch (Exception ex) { return "Error: graphics added but the library could not be saved: " + ex.Message; }
                return "Added " + added + " graphic object(s) to symbol '" + symbolName + "'"
                    + (string.IsNullOrEmpty(savePath) ? " (library not saved - call save_document)." : " and saved the library.");
            }
            catch (Exception ex) { return "Error: " + ex.Message; }
        }

        private static int AddSchLibLine(ISch_Component comp, double x1, double y1, double x2, double y2, double width)
        {
            var line = (ISch_Line)SchCreate(SCH.TObjectId.eLine);
            SchSetLocation(line, x1, y1);
            line.SetState_Corner(SchPoint(x2, y2));
            try { line.SetState_LineWidth((int)width); } catch (Exception ex) { Catch.Log(ex); }
            ISch_BasicContainerHelper.AddSchObject(comp, line);
            return 1;
        }

        private static int AddSchLibRect(ISch_Component comp, double x1, double y1, double x2, double y2, double width, bool solid)
        {
            var rect = (ISch_Rectangle)SchCreate(SCH.TObjectId.eRectangle);
            SchSetLocation(rect, x1, y1);
            rect.SetState_Corner(SchPoint(x2, y2));
            try { rect.SetState_LineWidth((int)width); } catch (Exception ex) { Catch.Log(ex); }
            try { rect.SetState_IsSolid(solid); } catch (Exception ex) { Catch.Log(ex); }
            ISch_BasicContainerHelper.AddSchObject(comp, rect);
            return 1;
        }

        private static int AddSchLibPolyline(ISch_Component comp, string points, double width)
        {
            var a = new Dictionary<string, object> { ["points"] = points };
            List<double[]> pts = ParsePoints(a);
            if (pts == null || pts.Count < 2) return 0;
            var poly = (ISch_Polyline)SchCreate(SCH.TObjectId.ePolyline);
            var shape = (ISch_Polygon)poly;
            SetSchVertices(shape, pts);
            try { shape.SetState_LineWidth((int)width); } catch (Exception ex) { Catch.Log(ex); }
            ISch_BasicContainerHelper.AddSchObject(comp, poly);
            return 1;
        }

        private static int AddSchLibArc(ISch_Component comp, double cx, double cy, double radius, double start, double end, double width)
        {
            if (radius <= 0) return 0;
            var arc = (ISch_Arc)SchCreate(SCH.TObjectId.eArc);
            SchSetLocation(arc, cx, cy);
            arc.SetState_Radius(MMToSch(radius));
            arc.SetState_StartAngle(start);
            arc.SetState_EndAngle(end);
            try { arc.SetState_LineWidth((int)width); } catch (Exception ex) { Catch.Log(ex); }
            ISch_BasicContainerHelper.AddSchObject(comp, arc);
            return 1;
        }

        private static int AddSchLibText(ISch_Component comp, string text, double x, double y, double size)
        {
            _ = size; // The schematic font must be configured through Altium's font table.
            var label = (ISch_Label)SchCreate(SCH.TObjectId.eLabel);
            label.SetState_Text(text ?? "");
            SchSetLocation(label, x, y);
            ISch_BasicContainerHelper.AddSchObject(comp, label);
            return 1;
        }

        /// <summary>Deletes a symbol from a .SchLib.</summary>
        public static string SchLibDeleteSymbol(string symbolName, string libraryPath = null)
        {
            if (string.IsNullOrWhiteSpace(symbolName)) return "Error: symbolName is required.";
            ISch_Lib lib = GetSchLibrary(libraryPath, out string err, out string savePath);
            if (lib == null) return "Error: " + err;
            ISch_Component comp = ISch_LibHelper.GetState_SchComponentByLibRef(lib, symbolName);
            if (comp == null) return "Error: symbol '" + symbolName + "' not found in the library.";
            try
            {
                ISch_LibHelper.RemoveSchComponent(lib, comp);
                SchRefreshLib(lib);
                if (!string.IsNullOrEmpty(savePath)) lib.SaveToFile(savePath);
                return "Deleted symbol '" + symbolName + "'"
                    + (string.IsNullOrEmpty(savePath) ? " (library not saved - call save_document)." : " and saved the library.");
            }
            catch (Exception ex) { return "Error: " + ex.Message; }
        }

        // ------------------------------------------------------------------ auto graphics for generated footprints

        /// <summary>
        /// Adds silk/courtyard/RefDes to a footprint that was just built by the generator.
        /// Runs inside the existing PreProcess/undo bracket of the caller.
        /// </summary>
        private static void AddGeneratedFootprintGraphics(IPCB_Board board, List<IPCB_Pad> pads)
        {
            try
            {
                if (!TryPadBounds(board, pads, out double minX, out double minY, out double maxX, out double maxY)) return;

                bool bottom = pads.Any(p => SafeStr(() => LayerNameOf(p)).IndexOf("bottom", StringComparison.OrdinalIgnoreCase) >= 0);
                int overlay = (int)(bottom ? TV6_Layer.eV6_BottomOverlay : TV6_Layer.eV6_TopOverlay);
                int courtyard = (int)TV6_Layer.eV6_Mechanical15;

                AddLibRect(board, overlay, minX - 0.15, minY - 0.15, maxX + 0.15, maxY + 0.15, 0.15);
                AddLibRect(board, courtyard, minX - 0.40, minY - 0.40, maxX + 0.40, maxY + 0.40, 0.05);
                AddLibText(board, overlay, ".Designator", minX - 0.15, maxY + 0.45, 1.0, 0, bottom);
            }
            catch (Exception ex) { LogCatch("AddGeneratedFootprintGraphics", ex); }
        }
    }
}
