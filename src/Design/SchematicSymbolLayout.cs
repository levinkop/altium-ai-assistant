using System;
using System.Collections.Generic;
using System.Linq;

namespace AI.Assistant
{
    /// <summary>Grid-aligned geometry for simple schematic-library symbols.</summary>
    internal sealed class SchematicSymbolLayout
    {
        internal sealed class Pin
        {
            public Dictionary<string, object> Data;
            public string Side;
            public double X, Y, Length;
            public int Orientation;
        }

        internal readonly List<Pin> Pins = new List<Pin>();
        internal double Left, Right, Top, Bottom;
        internal string Shape;
        private const double Grid = 2.54;
        private const double PinLength = 5.08;

        internal static SchematicSymbolLayout Create(List<object> input, string name, string designator)
        {
            if (input == null || input.Count == 0) throw new ArgumentException("At least one pin is required.");
            var pins = new List<Pin>();
            var numbers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (object item in input)
            {
                if (item == null) throw new ArgumentException("Pin entries must be objects.");
                var data = item as Dictionary<string, object> ?? (item as Newtonsoft.Json.Linq.JObject)?.ToObject<Dictionary<string, object>>();
                if (data == null) throw new ArgumentException("Pin entries must be objects.");
                string number = (DesignJson.Str(data, "designator", "") ?? "").Trim();
                if (number.Length == 0 || !numbers.Add(number)) throw new ArgumentException("Every pin must have a unique, nonempty designator.");
                string side = (DesignJson.Str(data, "side", "") ?? "").Trim().ToLowerInvariant();
                if (side != "" && side != "left" && side != "right" && side != "top" && side != "bottom")
                    throw new ArgumentException("Unknown side '" + side + "' for pin " + number + ".");
                pins.Add(new Pin { Data = data, Side = side, Length = PinLength });
            }
            string shape = IdentifyShape(name, designator, pins);
            if (shape != "block" && pins.All(p => p.Side == "")) { pins[0].Side = "left"; pins[1].Side = "right"; }
            foreach (var pin in pins) if (pin.Side == "") pin.Side = "left";
            if (shape != "block" && !(pins.Count(p => p.Side == "left") == 1 && pins.Count(p => p.Side == "right") == 1))
                throw new ArgumentException("Two-terminal " + shape + " symbols require one pin on the left and one on the right, or omit both sides.");

            var layout = new SchematicSymbolLayout { Shape = shape };
            int rows = Math.Max(pins.Count(p => p.Side == "left"), pins.Count(p => p.Side == "right"));
            int columns = Math.Max(pins.Count(p => p.Side == "top"), pins.Count(p => p.Side == "bottom"));
            int nameChars = pins.Where(p => p.Side == "left" || p.Side == "right")
                .GroupBy(p => p.Side).Select(g => g.Max(p => (DesignJson.Str(p.Data, "name", "") ?? "").Length)).DefaultIfEmpty(0).Sum();
            int halfWidth = shape == "capacitor" ? 1 : shape != "block" ? 2 : Math.Max(2, Math.Max((columns + 2) / 2, (int)Math.Ceiling((nameChars * 1.524 + 5.08) / (2 * Grid))));
            int halfHeight = shape != "block" ? 1 : Math.Max(1, (rows + 2) / 2);
            layout.Left = -halfWidth * Grid; layout.Right = halfWidth * Grid;
            layout.Bottom = -halfHeight * Grid; layout.Top = halfHeight * Grid;
            foreach (string side in new[] { "left", "right", "top", "bottom" })
            {
                var group = pins.Where(p => p.Side == side).ToList();
                for (int i = 0; i < group.Count; i++)
                {
                    var pin = group[i];
                    // Snap the group to the 100 mil grid and leave a full-grid margin at corners.
                    double offset = ((group.Count - 1) / 2 - i) * Grid;
                    switch (side)
                    {
                        case "left": pin.X = layout.Left - PinLength; pin.Y = offset; pin.Orientation = 0; break;
                        case "right": pin.X = layout.Right + PinLength; pin.Y = offset; pin.Orientation = 2; break;
                        case "top": pin.X = -offset; pin.Y = layout.Top + PinLength; pin.Orientation = 1; break;
                        case "bottom": pin.X = -offset; pin.Y = layout.Bottom - PinLength; pin.Orientation = 3; break;
                    }
                    layout.Pins.Add(pin);
                }
            }
            return layout;
        }

        private static string IdentifyShape(string name, string designator, List<Pin> pins)
        {
            if (pins.Count != 2 || pins.Any(p => !string.Equals(DesignJson.Str(p.Data, "electrical", "passive"), "passive", StringComparison.OrdinalIgnoreCase))) return "block";
            string reference = (designator ?? "").Trim().ToUpperInvariant();
            string symbol = (name ?? "").Trim().ToUpperInvariant();
            if (reference == "R" || reference == "R?" || System.Text.RegularExpressions.Regex.IsMatch(reference, @"^R\d+$") ||
                symbol == "R" || symbol == "RES" || symbol == "RESISTOR" || symbol.StartsWith("RESISTOR_") ||
                System.Text.RegularExpressions.Regex.IsMatch(symbol, @"^(R|RES)[_-]")) return "resistor";
            if ((reference == "C" || reference == "C?" || System.Text.RegularExpressions.Regex.IsMatch(reference, @"^C\d+$") ||
                symbol == "C" || symbol == "CAP" || symbol == "CAPACITOR" || symbol.StartsWith("CAPACITOR_") ||
                System.Text.RegularExpressions.Regex.IsMatch(symbol, @"^(C|CAP)[_-]")) &&
                !symbol.Contains("POLAR") && !symbol.Contains("TANTAL") && !symbol.Contains("ELECTROLYT")) return "capacitor";
            return "block";
        }
    }
}
