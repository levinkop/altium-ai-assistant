extern alias SDKInterfaces;
using System;
using System.Collections.Generic;
using System.Reflection;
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

        private static ISch_Lib LoadSchLibrary(string path, out string error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(path)) { error = "libraryPath is required."; return null; }
            if (!System.IO.File.Exists(path)) { error = "library file not found: " + path; return null; }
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

        /// <summary>Lists symbols of a .SchLib: name, description, pin count.</summary>
        public static List<Dictionary<string, object>> SchLibListSymbols(string libraryPath)
        {
            var result = new List<Dictionary<string, object>>();
            ISch_Lib lib = LoadSchLibrary(libraryPath, out string err);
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
        /// Adds a new symbol to a .SchLib. pins: JSON array of
        /// {"designator":"1","name":"VCC","electrical":"passive","side":"left"|"right"}.
        /// electrical: passive|input|output|io|power|opencollector|openemitter|hiz.
        /// The body rectangle is auto-sized (2.54 mm pin pitch, 7.62 mm pin length).
        /// </summary>
        public static string SchLibAddSymbol(string libraryPath, string name, string pins, string description = "")
        {
            if (string.IsNullOrWhiteSpace(name)) return "Error: name is required.";
            ISch_Lib lib = LoadSchLibrary(libraryPath, out string err);
            if (lib == null) return "Error: " + err;

            List<object> pinList;
            try { pinList = Newtonsoft.Json.JsonConvert.DeserializeObject<List<object>>(pins ?? "[]"); }
            catch (Exception ex) { return "Error: pins JSON parse failed: " + ex.Message; }
            if (pinList == null) pinList = new List<object>();

            try
            {
                var left = new List<Dictionary<string, object>>();
                var right = new List<Dictionary<string, object>>();
                foreach (object o in pinList)
                {
                    var pd = o as Dictionary<string, object> ?? Newtonsoft.Json.Linq.JObject.FromObject(o).ToObject<Dictionary<string, object>>();
                    string side = (DesignJson.Str(pd, "side", "left") ?? "left").ToLowerInvariant();
                    (side == "right" ? right : left).Add(pd);
                }

                const int pitch = 10;      // SCH units (10 units = 100 mil = 2.54 mm)
                const int pinLen = 30;     // 300 mil
                int rows = Math.Max(1, Math.Max(left.Count, right.Count));
                int bodyH = rows * pitch;
                int bodyW = Math.Max(40, MaxPinNameLen(left) * 6 + MaxPinNameLen(right) * 6 + 20);

                var comp = (ISch_Component)SchCreate(SCH.TObjectId.eSchComponent);
                comp.SetState_LibReference(name);
                if (!string.IsNullOrWhiteSpace(description))
                {
                    try { comp.SetState_ComponentDescription(description); } catch (Exception ex) { Catch.Log(ex); }
                }

                var rect = (ISch_Rectangle)SchCreate(SCH.TObjectId.eRectangle);
                (rect as ISch_GraphicalObject).SetState_Location(new DXP.Point { X = pinLen, Y = 0 });
                rect.SetState_Corner(new DXP.Point { X = pinLen + bodyW, Y = bodyH });
                try { rect.SetState_Transparent(true); } catch (Exception ex) { Catch.Log(ex); }
                ISch_BasicContainerHelper.AddSchObject(comp, rect);

                for (int i = 0; i < left.Count; i++)
                    AddLibPin(comp, left[i], 0, bodyH - i * pitch, pinLen, false);
                for (int i = 0; i < right.Count; i++)
                    AddLibPin(comp, right[i], pinLen + bodyW + pinLen, bodyH - i * pitch, pinLen, true);

                ISch_LibHelper.AddSchComponent(lib, comp);
                lib.SaveToFile(libraryPath);
                return "Added symbol '" + name + "' (" + (left.Count + right.Count) + " pins) to " + System.IO.Path.GetFileName(libraryPath) + " and saved the library.";
            }
            catch (Exception ex)
            {
                return "Error: " + ex.Message;
            }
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

        private static void AddLibPin(ISch_Component comp, Dictionary<string, object> pd, int x, int y, int pinLen, bool rightSide)
        {
            string designator = DesignJson.Str(pd, "designator", "") ?? "";
            string name = DesignJson.Str(pd, "name", designator) ?? "";
            string electrical = DesignJson.Str(pd, "electrical", "passive") ?? "passive";

            var pin = (ISch_Pin)SchCreate(SCH.TObjectId.ePin);
            try { pin.SetState_Designator(designator); } catch (Exception ex) { Catch.Log(ex); }
            try { pin.SetState_Name(name); } catch (Exception ex) { Catch.Log(ex); }
            try { pin.SetState_PinLength(pinLen); } catch (Exception ex) { Catch.Log(ex); }
            (pin as ISch_GraphicalObject).SetState_Location(new DXP.Point { X = x, Y = y });
            TrySetPinElectrical(pin, electrical);
            if (rightSide)
            {
                try
                {
                    var g = pin as ISch_GraphicalObject;
                    var loc = g.Internal_GetState_Location();
                    g.RotateBy90(loc, 2);
                }
                catch (Exception ex) { LogCatch("AddLibPin.Rotate", ex); }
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
                MethodInfo m = pin.GetType().GetMethod("SetState_Electrical", new[] { typeof(int) });
                if (m != null) m.Invoke(pin, new object[] { code });
            }
            catch (Exception ex) { Catch.Log(ex); }
        }

        // ------------------------------------------------------------------ PcbLib

        private static IPCB_Library GetOpenPcbLibrary(string libraryPath, out string error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(libraryPath)) { error = "libraryPath is required."; return null; }
            if (!System.IO.File.Exists(libraryPath)) { error = "library file not found: " + libraryPath; return null; }
            StartPcbServer();
            object srv = GetPcbServerObject();
            if (srv == null) { error = "PCB server is not running."; return null; }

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
        public static List<Dictionary<string, object>> PcbLibListFootprints(string libraryPath)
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
        public static string PcbLibAddPads(string libraryPath, string footprintName, string pads)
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
            return PcbLibBuildFootprint(libraryPath, footprintName, specs);
        }

        /// <summary>
        /// Generates a footprint in a .PcbLib for a standard package (IPC-7351 nominal).
        /// package: 0402..2512 | SOD* | SMA/SMB/SMC | CHIP | SOIC-n | TSSOP-n | QFP-n |
        /// QFN-n | SOT23-n | BGA-n | DIP-n | HEADER-n. paramsJson (optional):
        /// {"pitch":..,"span":..,"body_l":..,"body_w":..,"pins":..,"rows":..,"cols":..,"pin_d":..,"ball":..}.
        /// </summary>
        public static string PcbLibGenerateFootprint(string libraryPath, string footprintName, string package, string paramsJson = null)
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
            return PcbLibBuildFootprint(libraryPath, string.IsNullOrWhiteSpace(footprintName) ? package : footprintName, pads);
        }

        private static string PcbLibBuildFootprint(string libraryPath, string footprintName, List<PadSpec> specs)
        {
            string openResult = OpenDocument(libraryPath);
            if (ToolResult.From(openResult).IsError) return openResult;

            StartPcbServer();
            object srv = GetPcbServerObject();
            IPCB_Library lib;
            try { lib = ((IPCB_ServerInterface)srv).Internal_GetCurrentPCBLibrary() as IPCB_Library; }
            catch (Exception ex) { return "Error: could not access the PCB library: " + ex.Message; }
            if (lib == null) return "Error: no current PCB library (is " + System.IO.Path.GetFileName(libraryPath) + " a .PcbLib open in Altium?).";

            try
            {
                var existing = IPCB_LibraryHelper.GetComponentByName(lib, footprintName);
                if (existing != null) return "Error: footprint '" + footprintName + "' already exists in the library.";

                var comp = IPCB_LibraryHelper.AddComponent(lib, footprintName);
                if (comp == null) return "Error: could not create the footprint component.";
                IPCB_LibraryHelper.SetState_CurrentComponent(lib, comp);

                var board = lib.Internal_GetState_Board() as IPCB_Board;
                if (board == null) return "Error: library board is unavailable.";

                foreach (PadSpec spec in specs)
                    AddLibraryPad(board, spec);

                try { lib.RefreshView(); } catch (Exception ex) { Catch.Log(ex); }
                string save = SaveDocument(null);
                return "Added footprint '" + footprintName + "' (" + specs.Count + " pads) to "
                    + System.IO.Path.GetFileName(libraryPath) + ". " + save;
            }
            catch (Exception ex)
            {
                return "Error: " + ex.Message;
            }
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
        public static string LibInfo(string libraryPath)
        {
            if (string.IsNullOrWhiteSpace(libraryPath)) return "Error: libraryPath is required.";
            string ext = System.IO.Path.GetExtension(libraryPath).ToLowerInvariant();
            switch (ext)
            {
                case ".schlib":
                    return "SchLib: " + SchLibListSymbols(libraryPath).Count + " symbols.";
                case ".pcblib":
                    return "PcbLib: " + PcbLibListFootprints(libraryPath).Count + " footprints.";
                case ".intlib":
                    return "IntLib (compiled): open the source .LibPkg to edit; use lib_open to inspect via Altium.";
                case ".dblib":
                case ".svndblib":
                    return "Database library: use cmp_db_tables / cmp_db_query.";
                default:
                    return "Unknown library type '" + ext + "'. Supported: .SchLib, .PcbLib, .IntLib, .DbLib.";
            }
        }
    }
}
