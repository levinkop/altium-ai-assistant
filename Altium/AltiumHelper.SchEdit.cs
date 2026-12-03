extern alias SDKInterfaces;
using System;
using System.Collections.Generic;
using DXP;
using SCH;

namespace AI.Assistant
{
    /// <summary>
    /// Schematic editing tools. All mutations can run standalone (one tool call) or
    /// batched through the EcoEngine (sch_apply_script / eco_apply). Every op handler
    /// honors args["__dry"] for dry-run validation. Coordinates are millimeters.
    /// </summary>
    public static partial class AltiumHelper
    {
        // ------------------------------------------------------------------ ECO op registration

        /// <summary>Registers schematic ECO ops with the <see cref="EcoEngine"/>.</summary>
        internal static void RegisterSchEditOps()
        {
            EcoEngine.RegisterOp("sch_place_component", a => SchPlaceComponentCore(a));
            EcoEngine.RegisterOp("sch_add_wire", a => SchAddWireCore(a));
            EcoEngine.RegisterOp("sch_add_net_label", a => SchAddNetLabelCore(a));
            EcoEngine.RegisterOp("sch_add_power_port", a => SchAddPowerPortCore(a));
            EcoEngine.RegisterOp("sch_add_port", a => SchAddPortCore(a));
            EcoEngine.RegisterOp("sch_add_junction", a => SchAddJunctionCore(a));
            EcoEngine.RegisterOp("sch_set_comment", a => SchSetComment(DesignJson.Str(a, "designator"), DesignJson.Str(a, "value"), DesignJson.Str(a, "sheet")));
            EcoEngine.RegisterOp("sch_set_parameter", a => SchSetParameter(DesignJson.Str(a, "designator"), DesignJson.Str(a, "name"), DesignJson.Str(a, "value"), DesignJson.Str(a, "sheet")));
            EcoEngine.RegisterOp("sch_set_designator", a => SchSetDesignator(DesignJson.Str(a, "designator"), DesignJson.Str(a, "new_designator"), DesignJson.Str(a, "sheet")));
            EcoEngine.RegisterOp("sch_move_component", a => SchMoveComponent(DesignJson.Str(a, "designator"), DesignJson.Num(a, "x_mm"), DesignJson.Num(a, "y_mm"), DesignJson.Str(a, "sheet")));
            EcoEngine.RegisterOp("sch_rotate_component", a => SchRotateComponent(DesignJson.Str(a, "designator"), DesignJson.Str(a, "sheet")));
            EcoEngine.RegisterOp("sch_delete_component", a => SchDeleteComponent(DesignJson.Str(a, "designator"), DesignJson.Str(a, "sheet")));
            EcoEngine.RegisterOp("sch_update_wire", a => Dry(a, "Would update the wire.") ??
                SchUpdateWire(DesignJson.Str(a, "uniqueId"), DesignJson.Str(a, "points"), DesignJson.Str(a, "sheet")));
            EcoEngine.RegisterOp("sch_delete_object", a => Dry(a, "Would delete schematic objects.") ??
                SchDeleteObject(DesignJson.Str(a, "kind"), DesignJson.Str(a, "match"), DesignJson.Str(a, "ids"), DesignJson.Str(a, "sheet")));
            EcoEngine.RegisterOp("sch_add_text", a => Dry(a, "Would add a text frame.") ??
                SchAddText(DesignJson.Str(a, "text"), DesignJson.Num(a, "x_mm"), DesignJson.Num(a, "y_mm"),
                    DesignJson.Num(a, "width_mm", 40), DesignJson.Num(a, "height_mm", 15), DesignJson.Str(a, "sheet")));
            EcoEngine.RegisterOp("sch_add_bus", a => Dry(a, "Would add a bus.") ??
                SchAddBus(DesignJson.Str(a, "points"), DesignJson.Str(a, "sheet")));
            EcoEngine.RegisterOp("sch_add_bus_entry", a => Dry(a, "Would add a bus entry.") ??
                SchAddBusEntry(DesignJson.Num(a, "x_mm"), DesignJson.Num(a, "y_mm"), DesignJson.Num(a, "size_mm", 2.54), DesignJson.Str(a, "sheet")));
            EcoEngine.RegisterOp("sch_add_sheet_symbol", a => Dry(a, "Would add a sheet symbol.") ??
                SchAddSheetSymbol(DesignJson.Str(a, "symbolName"), DesignJson.Str(a, "fileName"),
                    DesignJson.Num(a, "x_mm"), DesignJson.Num(a, "y_mm"), DesignJson.Num(a, "width_mm", 30),
                    DesignJson.Num(a, "height_mm", 20), DesignJson.Str(a, "sheet")));
            EcoEngine.RegisterOp("sch_add_sheet_entry", a => Dry(a, "Would add a sheet entry.") ??
                SchAddSheetEntry(DesignJson.Str(a, "symbolName"), DesignJson.Str(a, "entryName"),
                    DesignJson.Str(a, "ioType", "unspecified"), DesignJson.Str(a, "side", "left"),
                    DesignJson.Num(a, "distanceFromTop_mm", 5), DesignJson.Str(a, "sheet")));
            EcoEngine.RegisterOp("sch_add_no_erc", a => Dry(a, "Would add a No-ERC directive.") ??
                SchAddNoERC(DesignJson.Num(a, "x_mm"), DesignJson.Num(a, "y_mm"), DesignJson.Str(a, "kinds"), DesignJson.Str(a, "sheet")));
            EcoEngine.RegisterOp("sch_add_compile_mask", a => Dry(a, "Would add a compile mask.") ??
                SchAddCompileMask(DesignJson.Num(a, "x1_mm"), DesignJson.Num(a, "y1_mm"),
                    DesignJson.Num(a, "x2_mm"), DesignJson.Num(a, "y2_mm"), DesignJson.Str(a, "sheet")));
            EcoEngine.RegisterOp("sch_add_parameter_set", a => Dry(a, "Would add a parameter set.") ??
                SchAddParameterSet(DesignJson.Str(a, "name"), DesignJson.Num(a, "x_mm"), DesignJson.Num(a, "y_mm"),
                    DesignJson.Str(a, "parametersJson"), DesignJson.Str(a, "sheet")));
            EcoEngine.RegisterOp("sch_set_footprint", a => Dry(a, "Would set the footprint.") ??
                SchSetFootprint(DesignJson.Str(a, "designator"), DesignJson.Str(a, "footprintName"),
                    DesignJson.Str(a, "libraryPath"), DesignJson.Str(a, "sheet")));
            EcoEngine.RegisterOp("sch_set_sheet_size", a => Dry(a, "Would set the sheet size.") ??
                SchSetSheetSize(DesignJson.Num(a, "width_mm"), DesignJson.Num(a, "height_mm"), DesignJson.Str(a, "sheet")));
        }

        /// <summary>Returns a dry-run message when the current ECO batch is a validation pass.</summary>
        private static string Dry(Dictionary<string, object> a, string message)
        {
            return DesignJson.Bool(a, "__dry") ? message : null;
        }

        private static bool IsDry(Dictionary<string, object> a) { return DesignJson.Bool(a, "__dry"); }

        // ------------------------------------------------------------------ SCH primitives factory

        private static ISch_BasicContainer SchCreate(SCH.TObjectId id)
        {
            ISch_ServerInterface srv = GetSchServer();
            if (srv == null) throw new InvalidOperationException("Schematic server is not running.");
            object o = srv.Internal_SchObjectFactory((int)id, 0);
            if (o == null) throw new InvalidOperationException("SchObjectFactory returned null for " + id);
            return (ISch_BasicContainer)o;
        }

        private static DXP.Point SchPoint(double xMm, double yMm)
        {
            return new DXP.Point { X = MMToSch(xMm), Y = MMToSch(yMm) };
        }

        private static void SchSetLocation(ISch_BasicContainer obj, double xMm, double yMm)
        {
            var g = obj as ISch_GraphicalObject;
            if (g == null) throw new InvalidOperationException("object has no location");
            g.SetState_Location(SchPoint(xMm, yMm));
        }

        // SCH robot messages keep editor subsystems and undo informed about existing objects.
        private static void ModifySchObject(ISch_BasicContainer obj, Action edit)
        {
            var server = GetSchServer();
            var robot = server == null ? null : server.Internal_GetState_RobotManager() as ISch_RobotManager;
            if (robot == null) throw new InvalidOperationException("Schematic robot manager is unavailable.");
            object noEventData = GetSdkStaticProperty("SCH.SCHConstant", "NoEventData");
            const ushort beginModify = 2, endModify = 3;
            robot.SendMessage(obj, null, beginModify, noEventData);
            try { edit(); }
            finally { robot.SendMessage(obj, null, endModify, noEventData); }
            (obj as ISch_GraphicalObject)?.GraphicallyInvalidate();
        }

        private static void SchAddToDoc(ISch_Document doc, ISch_BasicContainer obj)
        {
            ISch_BasicContainerHelper.AddSchObject(doc, obj);
            try { (obj as ISch_GraphicalObject)?.GraphicallyInvalidate(); } catch (Exception ex) { Catch.Log(ex); }
            SchRefreshDoc(doc);
        }

        /// <summary>Repaints a schematic document; Notify_FullUpdate is absent in older versions.</summary>
        private static void SchRefreshDoc(ISch_Document doc)
        {
            if (doc == null) return;
            try
            {
                var m = doc.GetType().GetMethod("Notify_FullUpdate", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
                if (m != null) m.Invoke(doc, null);
            }
            catch (Exception ex) { Catch.Log(ex); }
        }

        private static ISch_Component SchFindComponent(ISch_Document doc, string designator)
        {
            ISch_Component found = null;
            ForEachSchObject(doc, SCH.TObjectId.eSchComponent, "SchFindComponent", obj =>
            {
                var comp = obj as ISch_Component;
                if (comp != null && string.Equals(SchDesignatorOf(comp), designator, StringComparison.OrdinalIgnoreCase))
                {
                    found = comp;
                    return false;
                }
                return true;
            });
            return found;
        }

        // ------------------------------------------------------------------ placement tools

        /// <summary>
        /// Places a schematic component from a library onto a sheet.
        /// libReference: symbol name (e.g. "Resistor" or "STM32F103C8"). libraryPath:
        /// .SchLib/.IntLib full path or library name installed in Altium (may be empty
        /// when the library is already available). x_mm/y_mm: position in mm.
        /// orientation: 0/90/180/270. designator/comment optional (set after placement).
        /// </summary>
        public static string SchPlaceComponent(string libReference, string libraryPath, double x_mm, double y_mm, string designator = null, string comment = null, int orientation = 0, string sheet = null)
        {
            var a = new Dictionary<string, object>
            {
                ["libReference"] = libReference,
                ["libraryPath"] = libraryPath,
                ["x_mm"] = x_mm,
                ["y_mm"] = y_mm,
                ["designator"] = designator,
                ["comment"] = comment,
                ["orientation"] = orientation,
                ["sheet"] = sheet
            };
            return SchPlaceComponentCore(a);
        }

        private static string SchPlaceComponentCore(Dictionary<string, object> a)
        {
            string libRef = DesignJson.Str(a, "libReference");
            string libPath = DesignJson.Str(a, "libraryPath", "");
            double x = DesignJson.Num(a, "x_mm"), y = DesignJson.Num(a, "y_mm");
            string designator = DesignJson.Str(a, "designator");
            string comment = DesignJson.Str(a, "comment");
            int orientation = DesignJson.Int(a, "orientation");
            string sheet = DesignJson.Str(a, "sheet");

            if (string.IsNullOrWhiteSpace(libRef)) return "Error: libReference is required.";
            if (IsDry(a)) return "Would place '" + libRef + "' at (" + x + ", " + y + ") mm" + (string.IsNullOrEmpty(sheet) ? "" : " on " + sheet) + ".";

            try
            {
                ISch_ServerInterface srv = GetSchServer();
                if (srv == null) return "Error: schematic server is not running.";
                ISch_Document doc = GetSchDocument(sheet, out string err);
                if (doc == null) return "Error: " + err;

                ISch_Component comp = null;
                try { comp = ISch_ServerInterfaceHelper.LoadComponentFromLibrary(srv, libRef, libPath ?? ""); } catch (Exception ex) { LogCatch("SchPlaceComponent.Load", ex); }
                if (comp == null)
                    return "Error: could not load component '" + libRef + "' from library '" + libPath + "'. Check the library is installed or pass a full .SchLib/.IntLib path.";

                SchSetLocation(comp, x, y);
                try
                {
                    int rot = ((orientation / 90) % 4 + 4) % 4;
                    ISch_ComponentHelper.SetState_Orientation(comp, (TRotationBy90)rot);
                }
                catch (Exception ex) { LogCatch("SchPlaceComponent.Orientation", ex); }

                SchAddToDoc(doc, comp);

                if (!string.IsNullOrWhiteSpace(designator))
                    SchSetDesignator(comp, designator);
                if (!string.IsNullOrWhiteSpace(comment))
                    SchSetCommentText(comp, comment);

                return "Placed '" + libRef + "' at (" + x + ", " + y + ") mm"
                    + (string.IsNullOrWhiteSpace(designator) ? "" : " as " + designator) + ".";
            }
            catch (Exception ex)
            {
                return "Error: " + ex.Message;
            }
        }

        private static void SchSetDesignator(ISch_Component comp, string designator)
        {
            ISch_Designator d = ISch_ComponentHelper.GetState_SchDesignator(comp);
            if (d == null) throw new InvalidOperationException("Component has no designator object.");
            ModifySchObject(d, () => d.SetState_Text(designator));
        }

        private static void SchSetCommentText(ISch_Component comp, string comment)
        {
            ISch_Parameter c = ISch_ComponentHelper.GetState_SchComment(comp);
            if (c == null) throw new InvalidOperationException("Component has no comment object.");
            ModifySchObject(c, () => c.SetState_Text(comment));
        }

        /// <summary>
        /// Adds a wire (polyline) on a sheet. points: JSON array of [x_mm, y_mm] pairs,
        /// e.g. [[10,10],[30,10],[30,25]]. At least 2 points.
        /// </summary>
        public static string SchAddWire(string points, string sheet = null)
        {
            var a = new Dictionary<string, object> { ["points"] = points, ["sheet"] = sheet };
            return SchAddWireCore(a);
        }

        private static string SchAddWireCore(Dictionary<string, object> a)
        {
            string sheet = DesignJson.Str(a, "sheet");
            List<double[]> pts = ParsePoints(a);
            if (pts == null || pts.Count < 2) return "Error: points must be a JSON array of at least 2 [x,y] pairs (mm).";
            if (IsDry(a)) return "Would add a wire with " + pts.Count + " vertices.";

            try
            {
                ISch_Document doc = GetSchDocument(sheet, out string err);
                if (doc == null) return "Error: " + err;

                var wire = (ISch_Wire)SchCreate(SCH.TObjectId.eWire);
                var poly = (ISch_Polygon)wire;
                SetSchVertices(poly, pts);

                SchAddToDoc(doc, wire);
                return "Added wire with " + pts.Count + " verified vertices. UniqueId: " + wire.GetState_UniqueId();
            }
            catch (Exception ex)
            {
                return "Error: " + ex.Message;
            }
        }

        private static List<double[]> ParsePoints(Dictionary<string, object> a)
        {
            object raw = a != null && a.ContainsKey("points") ? DesignJson.Plain(a["points"]) : null;
            try
            {
                if (raw is string s)
                    raw = DesignJson.Plain(Newtonsoft.Json.Linq.JToken.Parse(s));
                if (!(raw is List<object> list)) return null;
                var pts = new List<double[]>();
                foreach (object item in list)
                {
                    if (!(item is List<object> pair) || pair.Count != 2) return null;
                    if (!TryPointCoordinate(pair[0], out double x) || !TryPointCoordinate(pair[1], out double y)) return null;
                    pts.Add(new[] { x, y });
                }
                return pts;
            }
            catch (Exception) { return null; }
        }

        private static bool TryPointCoordinate(object value, out double coordinate)
        {
            value = DesignJson.Plain(value);
            coordinate = 0;
            if (value == null || value is bool || value is string) return false;
            coordinate = Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture);
            return !double.IsNaN(coordinate) && !double.IsInfinity(coordinate)
                && coordinate >= int.MinValue * 0.00000254 && coordinate <= int.MaxValue * 0.00000254;
        }

        private static void SetSchVertices(ISch_Polygon polygon, List<double[]> points)
        {
            var locations = new List<DXP.Point>();
            foreach (var point in points) locations.Add(SchPoint(point[0], point[1]));
            SetSchVertexLocations(polygon, locations);
        }

        private static void SetSchVertexLocations(ISch_Polygon polygon, List<DXP.Point> locations)
        {
            // Schematic polygon vertices are 1-based (PCB polygon segments are 0-based).
            polygon.SetState_VerticesCount(locations.Count);
            for (int i = 0; i < locations.Count; i++)
                polygon.SetState_Vertex(i + 1, locations[i]);
            if (polygon.GetState_VerticesCount() != locations.Count)
                throw new InvalidOperationException("Schematic vertex count verification failed.");
            for (int i = 0; i < locations.Count; i++)
            {
                var actual = polygon.Internal_GetState_Vertex(i + 1);
                var expected = locations[i];
                if (actual == null || actual.GetX() != expected.X || actual.GetY() != expected.Y)
                    throw new InvalidOperationException("Schematic vertex " + (i + 1) + " verification failed.");
            }
        }

        /// <summary>Adds a net label (e.g. "VCC", "SPI_MOSI") at position (mm). orientation: 0/90/180/270.</summary>
        public static string SchAddNetLabel(string text, double x_mm, double y_mm, int orientation = 0, string sheet = null)
        {
            var a = new Dictionary<string, object>
            {
                ["text"] = text,
                ["x_mm"] = x_mm,
                ["y_mm"] = y_mm,
                ["orientation"] = orientation,
                ["sheet"] = sheet
            };
            return SchAddNetLabelCore(a);
        }

        private static string SchAddNetLabelCore(Dictionary<string, object> a)
        {
            string text = DesignJson.Str(a, "text");
            double x = DesignJson.Num(a, "x_mm"), y = DesignJson.Num(a, "y_mm");
            int orientation = DesignJson.Int(a, "orientation");
            string sheet = DesignJson.Str(a, "sheet");
            if (string.IsNullOrWhiteSpace(text)) return "Error: text is required.";
            if (IsDry(a)) return "Would add net label '" + text + "' at (" + x + ", " + y + ") mm.";

            try
            {
                ISch_Document doc = GetSchDocument(sheet, out string err);
                if (doc == null) return "Error: " + err;

                var label = (ISch_NetLabel)SchCreate(SCH.TObjectId.eNetLabel);
                label.SetState_Text(text);
                SchSetLocation(label, x, y);
                try { ISch_LabelHelper.SetState_Orientation(label, (TRotationBy90)(((orientation / 90) % 4 + 4) % 4)); }
                catch (Exception ex) { LogCatch("SchAddNetLabel.Orientation", ex); }

                SchAddToDoc(doc, label);
                return "Added net label '" + text + "' at (" + x + ", " + y + ") mm.";
            }
            catch (Exception ex)
            {
                return "Error: " + ex.Message;
            }
        }

        /// <summary>
        /// Adds a power port (e.g. "VCC", "GND", "+5V"). style: bar|arrow|circle|wave|
        /// gnd_power|gnd_signal|gnd_earth (default bar).
        /// </summary>
        public static string SchAddPowerPort(string text, double x_mm, double y_mm, string style = "bar", string sheet = null)
        {
            var a = new Dictionary<string, object>
            {
                ["text"] = text,
                ["x_mm"] = x_mm,
                ["y_mm"] = y_mm,
                ["style"] = style,
                ["sheet"] = sheet
            };
            return SchAddPowerPortCore(a);
        }

        private static string SchAddPowerPortCore(Dictionary<string, object> a)
        {
            string text = DesignJson.Str(a, "text");
            double x = DesignJson.Num(a, "x_mm"), y = DesignJson.Num(a, "y_mm");
            string style = DesignJson.Str(a, "style", "bar");
            string sheet = DesignJson.Str(a, "sheet");
            if (string.IsNullOrWhiteSpace(text)) return "Error: text (net name) is required.";
            if (IsDry(a)) return "Would add power port '" + text + "' (" + style + ") at (" + x + ", " + y + ") mm.";

            try
            {
                ISch_Document doc = GetSchDocument(sheet, out string err);
                if (doc == null) return "Error: " + err;

                var power = (ISch_PowerObject)SchCreate(SCH.TObjectId.ePowerObject);
                power.SetState_Text(text);
                SchSetLocation(power, x, y);
                try { ISch_PowerObjectHelper.SetState_Style(power, PowerStyleOf(style)); }
                catch (Exception ex) { LogCatch("SchAddPowerPort.Style", ex); }

                SchAddToDoc(doc, power);
                return "Added power port '" + text + "' at (" + x + ", " + y + ") mm.";
            }
            catch (Exception ex)
            {
                return "Error: " + ex.Message;
            }
        }

        private static TPowerObjectStyle PowerStyleOf(string style)
        {
            switch ((style ?? "bar").Trim().ToLowerInvariant())
            {
                case "circle": case "powercircle": return TPowerObjectStyle.ePowerCircle;
                case "arrow": case "powerarrow": return TPowerObjectStyle.ePowerArrow;
                case "wave": return TPowerObjectStyle.ePowerWave;
                case "gnd": case "gnd_power": case "gndpower": return TPowerObjectStyle.ePowerGndPower;
                case "gnd_signal": case "gndsignal": return TPowerObjectStyle.ePowerGndSignal;
                case "gnd_earth": case "gndearth": case "earth": return TPowerObjectStyle.ePowerGndEarth;
                default: return TPowerObjectStyle.ePowerBar;
            }
        }

        /// <summary>Adds a port at position (mm). ioType: unspecified|input|output|bidirectional.</summary>
        public static string SchAddPort(string name, double x_mm, double y_mm, string ioType = "unspecified", string sheet = null)
        {
            var a = new Dictionary<string, object>
            {
                ["name"] = name,
                ["x_mm"] = x_mm,
                ["y_mm"] = y_mm,
                ["ioType"] = ioType,
                ["sheet"] = sheet
            };
            return SchAddPortCore(a);
        }

        private static string SchAddPortCore(Dictionary<string, object> a)
        {
            string name = DesignJson.Str(a, "name");
            double x = DesignJson.Num(a, "x_mm"), y = DesignJson.Num(a, "y_mm");
            string ioType = DesignJson.Str(a, "ioType", "unspecified");
            string sheet = DesignJson.Str(a, "sheet");
            if (string.IsNullOrWhiteSpace(name)) return "Error: name is required.";
            if (!TryPortIo(ioType, out TPortIO io)) return "Error: ioType must be unspecified, input, output or bidirectional.";
            if (IsDry(a)) return "Would add port '" + name + "' at (" + x + ", " + y + ") mm.";

            try
            {
                ISch_Document doc = GetSchDocument(sheet, out string err);
                if (doc == null) return "Error: " + err;

                var port = (ISch_Port)SchCreate(SCH.TObjectId.ePort);
                port.SetState_Name(name);
                SchSetLocation(port, x, y);
                ISch_PortHelper.SetState_IOType(port, io);

                SchAddToDoc(doc, port);
                return "Added port '" + name + "' at (" + x + ", " + y + ") mm.";
            }
            catch (Exception ex)
            {
                return "Error: " + ex.Message;
            }
        }

        private static bool TryPortIo(string value, out TPortIO io)
        {
            io = TPortIO.ePortUnspecified;
            switch ((value ?? "unspecified").Trim().ToLowerInvariant())
            {
                case "unspecified": return true;
                case "input": io = TPortIO.ePortInput; return true;
                case "output": io = TPortIO.ePortOutput; return true;
                case "bidirectional": case "bidir": io = TPortIO.ePortBidirectional; return true;
                default: return false;
            }
        }

        /// <summary>Adds a junction (connection dot) at position (mm).</summary>
        public static string SchAddJunction(double x_mm, double y_mm, string sheet = null)
        {
            var a = new Dictionary<string, object> { ["x_mm"] = x_mm, ["y_mm"] = y_mm, ["sheet"] = sheet };
            return SchAddJunctionCore(a);
        }

        private static string SchAddJunctionCore(Dictionary<string, object> a)
        {
            double x = DesignJson.Num(a, "x_mm"), y = DesignJson.Num(a, "y_mm");
            string sheet = DesignJson.Str(a, "sheet");
            if (IsDry(a)) return "Would add junction at (" + x + ", " + y + ") mm.";
            try
            {
                ISch_Document doc = GetSchDocument(sheet, out string err);
                if (doc == null) return "Error: " + err;
                var junction = (ISch_Junction)SchCreate(SCH.TObjectId.eJunction);
                SchSetLocation(junction, x, y);
                SchAddToDoc(doc, junction);
                return "Added junction at (" + x + ", " + y + ") mm.";
            }
            catch (Exception ex)
            {
                return "Error: " + ex.Message;
            }
        }

        // ------------------------------------------------------------------ modify tools

        /// <summary>Sets the comment (value) of a schematic component, e.g. "10k".</summary>
        public static string SchSetComment(string designator, string value, string sheet = null)
        {
            if (string.IsNullOrWhiteSpace(designator)) return "Error: designator is required.";
            ISch_Document doc = GetSchDocument(sheet, out string err);
            if (doc == null) return "Error: " + err;
            ISch_Component comp = SchFindComponent(doc, designator);
            if (comp == null) return "Error: component '" + designator + "' not found.";
            SchSetCommentText(comp, value ?? "");
            SchRefreshDoc(doc);
            return "Set comment of " + designator + " to '" + value + "'.";
        }

        /// <summary>Renames a component designator (e.g. R? -> R1).</summary>
        public static string SchSetDesignator(string designator, string newDesignator, string sheet = null)
        {
            if (string.IsNullOrWhiteSpace(designator) || string.IsNullOrWhiteSpace(newDesignator))
                return "Error: designator and newDesignator are required.";
            ISch_Document doc = GetSchDocument(sheet, out string err);
            if (doc == null) return "Error: " + err;
            ISch_Component comp = SchFindComponent(doc, designator);
            if (comp == null) return "Error: component '" + designator + "' not found.";
            SchSetDesignator(comp, newDesignator);
            SchRefreshDoc(doc);
            return "Renamed " + designator + " to " + newDesignator + ".";
        }

        /// <summary>
        /// Sets (or creates) a parameter on a schematic component, e.g. name="Value",
        /// "Tolerance", "Manufacturer", "MPN", "Footprint".
        /// </summary>
        public static string SchSetParameter(string designator, string name, string value, string sheet = null)
        {
            if (string.IsNullOrWhiteSpace(designator) || string.IsNullOrWhiteSpace(name))
                return "Error: designator and name are required.";
            ISch_Document doc = GetSchDocument(sheet, out string err);
            if (doc == null) return "Error: " + err;
            ISch_Component comp = SchFindComponent(doc, designator);
            if (comp == null) return "Error: component '" + designator + "' not found.";

            ISch_Parameter target = null;
            ForEachSchObject(comp, SCH.TObjectId.eParameter, "SchSetParameter.Find", obj =>
            {
                var par = obj as ISch_Parameter;
                if (par != null && string.Equals(SafeStr(() => par.GetState_Name()), name, StringComparison.OrdinalIgnoreCase))
                {
                    target = par;
                    return false;
                }
                return true;
            });

            try
            {
                if (target == null)
                {
                    target = ISch_ComponentHelper.AddSchParameter(comp);
                    if (target == null) return "Error: could not create parameter on " + designator + ".";
                }
                ModifySchObject(target, () =>
                {
                    target.SetState_Name(name);
                    target.SetState_Text(value ?? "");
                });
                SchRefreshDoc(doc);
                return "Set parameter '" + name + "' = '" + value + "' on " + designator + ".";
            }
            catch (Exception ex)
            {
                return "Error: " + ex.Message;
            }
        }

        /// <summary>Moves a schematic component to a new position (mm).</summary>
        public static string SchMoveComponent(string designator, double x_mm, double y_mm, string sheet = null)
        {
            if (string.IsNullOrWhiteSpace(designator)) return "Error: designator is required.";
            ISch_Document doc = GetSchDocument(sheet, out string err);
            if (doc == null) return "Error: " + err;
            ISch_Component comp = SchFindComponent(doc, designator);
            if (comp == null) return "Error: component '" + designator + "' not found.";
            ModifySchObject(comp, () => SchSetLocation(comp, x_mm, y_mm));
            try { (comp as ISch_GraphicalObject)?.GraphicallyInvalidate(); } catch (Exception ex) { Catch.Log(ex); }
            SchRefreshDoc(doc);
            return "Moved " + designator + " to (" + x_mm + ", " + y_mm + ") mm.";
        }

        /// <summary>Rotates a schematic component by 90 degrees counter-clockwise.</summary>
        public static string SchRotateComponent(string designator, string sheet = null)
        {
            if (string.IsNullOrWhiteSpace(designator)) return "Error: designator is required.";
            ISch_Document doc = GetSchDocument(sheet, out string err);
            if (doc == null) return "Error: " + err;
            ISch_Component comp = SchFindComponent(doc, designator);
            if (comp == null) return "Error: component '" + designator + "' not found.";
            try
            {
                int cur = (int)ISch_ComponentHelper.GetState_Orientation(comp);
                ModifySchObject(comp, () => ISch_ComponentHelper.SetState_Orientation(comp, (TRotationBy90)((cur + 1) % 4)));
                SchRefreshDoc(doc);
                return "Rotated " + designator + " by 90 degrees.";
            }
            catch (Exception ex)
            {
                return "Error: " + ex.Message;
            }
        }

        /// <summary>Deletes a schematic component by designator.</summary>
        public static string SchDeleteComponent(string designator, string sheet = null)
        {
            if (string.IsNullOrWhiteSpace(designator)) return "Error: designator is required.";
            ISch_Document doc = GetSchDocument(sheet, out string err);
            if (doc == null) return "Error: " + err;
            ISch_Component comp = SchFindComponent(doc, designator);
            if (comp == null) return "Error: component '" + designator + "' not found.";
            try
            {
                ISch_BasicContainerHelper.RemoveSchObject(doc, comp);
                SchRefreshDoc(doc);
                return "Deleted component " + designator + ".";
            }
            catch (Exception ex)
            {
                return "Error: " + ex.Message;
            }
        }

        /// <summary>
        /// Applies a batch of schematic edits atomically (ECO script). ops is a JSON array
        /// of {"op":"sch_place_component"|"sch_add_wire"|"sch_add_net_label"|... , ...params}.
        /// dry_run=true validates without modifying the design.
        /// </summary>
        public static string SchApplyScript(string ops, bool dry_run = false, bool stop_on_error = true)
        {
            List<object> list = ParseOps(ops);
            if (list == null) return "Error: ops must be a JSON array of op objects.";
            return EcoEngine.ApplyBatch(list, dry_run, stop_on_error);
        }

        internal static List<object> ParseOps(string ops)
        {
            if (string.IsNullOrWhiteSpace(ops)) return null;
            try
            {
                var token = Newtonsoft.Json.Linq.JToken.Parse(ops);
                if (token is Newtonsoft.Json.Linq.JArray arr)
                {
                    var list = new List<object>();
                    foreach (var item in arr)
                        list.Add(item is Newtonsoft.Json.Linq.JObject jo ? (object)JsonUtil.ToDictionary(jo) : item);
                    return list;
                }
            }
            catch (Exception ex)
            {
                ServerLog.Write("ECO", "ops parse failed: " + ex.Message);
            }
            return null;
        }
    }
}
