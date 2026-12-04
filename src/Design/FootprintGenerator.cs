using System;
using System.Collections.Generic;

namespace AI.Assistant
{
    /// <summary>One pad of a generated footprint (mm, origin = footprint center).</summary>
    public sealed class PadSpec
    {
        public string Name;
        public double X;
        public double Y;
        public double SizeX;
        public double SizeY;
        public double Hole;
        public string Shape = "rect";   // rect | round | oval
        public string Layer = "top";    // top | multilayer
    }

    /// <summary>
    /// Parametric footprint pad-stack generator (IPC-7351 nominal-density heuristics).
    /// Supported packages: CHIP (0402..2220 and custom), SOIC/SOP/TSSOP/SSOP, QFP/TQFP/LQFP,
    /// QFN/DFN, SOT23-3/5/6, SOD (2-pin diodes), BGA, DIP, HEADER (pin headers).
    /// All dimensions in millimeters. Pads are centered on the footprint origin.
    /// </summary>
    public static class FootprintGenerator
    {
        private static readonly Dictionary<string, double[]> ChipTable =
            new Dictionary<string, double[]>(StringComparer.OrdinalIgnoreCase)
            {
                // name -> body L, body W, termination T
                ["0201"] = new[] { 0.6, 0.3, 0.15 },
                ["0402"] = new[] { 1.0, 0.5, 0.25 },
                ["0603"] = new[] { 1.6, 0.8, 0.30 },
                ["0805"] = new[] { 2.0, 1.25, 0.40 },
                ["1206"] = new[] { 3.2, 1.6, 0.50 },
                ["1210"] = new[] { 3.2, 2.5, 0.50 },
                ["1808"] = new[] { 4.5, 2.0, 0.60 },
                ["1812"] = new[] { 4.5, 3.2, 0.60 },
                ["2010"] = new[] { 5.0, 2.5, 0.60 },
                ["2512"] = new[] { 6.3, 3.2, 0.60 },
                ["SOD323"] = new[] { 1.7, 1.25, 0.35 },
                ["SOD523"] = new[] { 1.2, 0.8, 0.25 },
                ["SOD123"] = new[] { 2.6, 1.6, 0.40 },
                ["SMA"] = new[] { 4.4, 2.7, 0.60 },
                ["SMB"] = new[] { 4.6, 3.9, 0.70 },
                ["SMC"] = new[] { 6.9, 6.1, 0.80 }
            };

        /// <summary>
        /// Generates pads for a package. package examples: "0603", "CHIP", "SOIC-8",
        /// "QFP-48", "QFN-32", "SOT23-5", "BGA-64", "DIP-16", "HEADER-8".
        /// Extra params (dictionary, mm): pitch, span (lead span for gull-wing),
        /// body_l, body_w, pins, rows, cols, pad_x, pad_y, hole, ball, pin_d.
        /// Returns null + error on unknown package.
        /// </summary>
        public static List<PadSpec> Generate(string package, Dictionary<string, double> p, out string error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(package))
            {
                error = "package is required";
                return null;
            }
            p = p ?? new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            string pkg = package.Trim();

            int n;
            if (ChipTable.TryGetValue(pkg, out double[] chipDims))
                return ChipPads(chipDims[0], chipDims[1], chipDims[2]);

            string upper = pkg.ToUpperInvariant();
            if (upper == "CHIP")
            {
                double l = Get(p, "body_l", 1.6), w = Get(p, "body_w", 0.8), t = Get(p, "term", 0.3);
                return ChipPads(l, w, t);
            }
            if (upper.StartsWith("SOIC") || upper.StartsWith("SOP") || upper.StartsWith("TSSOP") || upper.StartsWith("SSOP"))
            {
                n = ParseCount(upper) ?? (int)Get(p, "pins", 8);
                if (n % 2 != 0) { error = "SOIC/SOP/TSSOP/SSOP pin count must be even"; return null; }
                double pitch = Get(p, "pitch", upper.StartsWith("SOIC") || upper.StartsWith("SOP") ? 1.27 : 0.65);
                double span = Get(p, "span", 0);
                if (span <= 0) span = upper.StartsWith("SOIC") ? 6.0 : 6.4;
                return GullWingPads(n, 2, pitch, span);
            }
            if (upper.StartsWith("QFP") || upper.StartsWith("TQFP") || upper.StartsWith("LQFP") || upper.StartsWith("PQFP"))
            {
                n = ParseCount(upper) ?? (int)Get(p, "pins", 44);
                if (n % 4 != 0) { error = "QFP pin count must be divisible by 4"; return null; }
                double pitch = Get(p, "pitch", 0.8);
                double span = Get(p, "span", 12.0);
                return GullWingPads(n, 4, pitch, span);
            }
            if (upper.StartsWith("QFN") || upper.StartsWith("DFN") || upper.StartsWith("MLF"))
            {
                n = ParseCount(upper) ?? (int)Get(p, "pins", 32);
                double pitch = Get(p, "pitch", 0.5);
                double body = Get(p, "body_l", Get(p, "body", 5.0));
                bool centerPad = Get(p, "epad", 1) > 0.5;
                double epad = Get(p, "epad_size", body * 0.6);
                return QfnPads(n, pitch, body, centerPad, epad);
            }
            if (upper.StartsWith("SOT23"))
            {
                n = ParseCount(upper) ?? 3;
                return Sot23Pads(n);
            }
            if (upper.StartsWith("BGA"))
            {
                int pins = ParseCount(upper) ?? (int)Get(p, "pins", 64);
                int rows = (int)Get(p, "rows", (int)Math.Sqrt(pins));
                int cols = (int)Get(p, "cols", (pins + rows - 1) / rows);
                double pitch = Get(p, "pitch", 1.0);
                double ball = Get(p, "ball", pitch * 0.6);
                return BgaPads(rows, cols, pitch, ball);
            }
            if (upper.StartsWith("DIP"))
            {
                n = ParseCount(upper) ?? (int)Get(p, "pins", 8);
                double pitch = Get(p, "pitch", 2.54);
                double rowSpan = Get(p, "span", 7.62);
                double pinD = Get(p, "pin_d", 0.5);
                return ThroughHolePads(n, 2, pitch, rowSpan, pinD);
            }
            if (upper.StartsWith("HEADER") || upper.StartsWith("HDR"))
            {
                n = ParseCount(upper) ?? (int)Get(p, "pins", 8);
                int rows = (int)Get(p, "rows", 1);
                double pitch = Get(p, "pitch", 2.54);
                double rowSpan = Get(p, "span", rows > 1 ? 2.54 : 0);
                double pinD = Get(p, "pin_d", 0.64);
                return ThroughHolePads(n, rows, pitch, rowSpan, pinD);
            }

            error = "unknown package '" + package + "'. Supported: CHIP names (0402..2512, SOD*, SMA/SMB/SMC), CHIP (custom body_l/body_w), SOIC-n, SOP-n, TSSOP-n, QFP-n, QFN-n, DFN-n, SOT23-n, BGA-n, DIP-n, HEADER-n.";
            return null;
        }

        private static int? ParseCount(string pkg)
        {
            int dash = pkg.IndexOf('-');
            int start = dash + 1;
            if (dash < 0)
            {
                if (pkg.StartsWith("SOT23", StringComparison.Ordinal)) return null;
                start = pkg.Length;
                while (start > 0 && char.IsDigit(pkg[start - 1])) start--;
                if (start == pkg.Length) return null;
            }
            return int.TryParse(pkg.Substring(start), out int v) ? (int?)v : null;
        }

        private static double Get(Dictionary<string, double> p, string key, double def)
        {
            foreach (var kvp in p)
                if (string.Equals(kvp.Key, key, StringComparison.OrdinalIgnoreCase))
                    return kvp.Value;
            return def;
        }

        /// <summary>Two-terminal chip (IPC-7351 nominal: toe 0.35, heel 0.35, side 0.05).</summary>
        public static List<PadSpec> ChipPads(double bodyL, double bodyW, double term)
        {
            double z = bodyL + 2 * 0.35;
            double g = Math.Max(0.2, bodyL - 2 * term - 2 * 0.35);
            double padLen = (z - g) / 2.0;
            double padW = bodyW + 2 * 0.05;
            double cx = (g + padLen) / 2.0;
            return new List<PadSpec>
            {
                new PadSpec { Name = "1", X = -cx, SizeX = padLen, SizeY = padW },
                new PadSpec { Name = "2", X = cx, SizeX = padLen, SizeY = padW }
            };
        }

        /// <summary>Gull-wing packages (SOIC/QFP): rows of pads along 2 or 4 sides.</summary>
        public static List<PadSpec> GullWingPads(int pins, int sides, double pitch, double span)
        {
            var pads = new List<PadSpec>();
            const double toe = 0.40;
            const double under = 1.00;
            double padLen = toe + under;
            double padW = Math.Min(0.60, pitch * 0.55);
            double centerOffset = span / 2.0 + toe - padLen / 2.0;

            int perSide = pins / sides;
            int idx = 1;
            for (int side = 0; side < sides; side++)
            {
                for (int i = 0; i < perSide; i++)
                {
                    double along = (i - (perSide - 1) / 2.0) * pitch;
                    var pad = new PadSpec { Name = idx.ToString(), SizeX = padLen, SizeY = padW };
                    switch (side)
                    {
                        case 0: pad.X = -centerOffset; pad.Y = -along; pad.SizeX = padLen; pad.SizeY = padW; break;
                        case 1:
                            if (sides == 2) { pad.X = centerOffset; pad.Y = along; }
                            else { pad.X = along; pad.Y = -centerOffset; pad.SizeX = padW; pad.SizeY = padLen; }
                            break;
                        case 2: pad.X = centerOffset; pad.Y = along; break;
                        case 3: pad.X = -along; pad.Y = centerOffset; pad.SizeX = padW; pad.SizeY = padLen; break;
                    }
                    pads.Add(pad);
                    idx++;
                }
            }
            return pads;
        }

        /// <summary>QFN/DFN: perimeter pads on the package bottom + optional exposed pad.</summary>
        public static List<PadSpec> QfnPads(int pins, double pitch, double body, bool centerPad, double epadSize)
        {
            var pads = new List<PadSpec>();
            if (pins % 4 != 0)
            {
                // two-row DFN
                int per = pins / 2;
                double padW2 = Math.Min(0.30, pitch * 0.55);
                double padL2 = 0.85;
                for (int i = 0; i < per; i++)
                {
                    double along = (i - (per - 1) / 2.0) * pitch;
                    pads.Add(new PadSpec { Name = (i + 1).ToString(), X = -body / 2 + 0.3 - padL2 / 2 + padL2, Y = along, SizeX = padL2, SizeY = padW2 });
                    pads.Add(new PadSpec { Name = (pins - i).ToString(), X = body / 2 - 0.3 + padL2 / 2 - padL2, Y = -along, SizeX = padL2, SizeY = padW2 });
                }
            }
            else
            {
                int per = pins / 4;
                double padW = Math.Min(0.30, pitch * 0.55);
                double padL = 0.85;
                double off = body / 2.0 - 0.35;
                int idx = 1;
                for (int side = 0; side < 4; side++)
                {
                    for (int i = 0; i < per; i++)
                    {
                        double along = (i - (per - 1) / 2.0) * pitch;
                        var pad = new PadSpec { Name = idx.ToString(), SizeX = padL, SizeY = padW };
                        switch (side)
                        {
                            case 0: pad.X = -off; pad.Y = -along; break;
                            case 1: pad.X = along; pad.Y = -off; pad.SizeX = padW; pad.SizeY = padL; break;
                            case 2: pad.X = off; pad.Y = along; break;
                            case 3: pad.X = -along; pad.Y = off; pad.SizeX = padW; pad.SizeY = padL; break;
                        }
                        pads.Add(pad);
                        idx++;
                    }
                }
            }
            if (centerPad)
            {
                pads.Add(new PadSpec
                {
                    Name = (pins + 1).ToString(),
                    SizeX = epadSize,
                    SizeY = epadSize,
                    Shape = "rect"
                });
            }
            return pads;
        }

        /// <summary>SOT23-3/5/6 standard patterns (pitch 0.95, span 2.8).</summary>
        public static List<PadSpec> Sot23Pads(int pins)
        {
            var pads = new List<PadSpec>();
            const double pitch = 0.95;
            const double span = 2.80;
            const double padLen = 1.05;
            const double padW = 0.60;
            double off = span / 2.0 + 0.20 - padLen / 2.0;

            switch (pins)
            {
                case 3:
                    pads.Add(new PadSpec { Name = "1", X = -off, Y = -pitch, SizeX = padLen, SizeY = padW });
                    pads.Add(new PadSpec { Name = "2", X = -off, Y = pitch, SizeX = padLen, SizeY = padW });
                    pads.Add(new PadSpec { Name = "3", X = off, Y = 0, SizeX = padLen, SizeY = padW });
                    break;
                case 5:
                    for (int i = 0; i < 3; i++)
                        pads.Add(new PadSpec { Name = (i + 1).ToString(), X = -off, Y = (i - 1) * pitch, SizeX = padLen, SizeY = padW });
                    pads.Add(new PadSpec { Name = "4", X = off, Y = pitch, SizeX = padLen, SizeY = padW });
                    pads.Add(new PadSpec { Name = "5", X = off, Y = -pitch, SizeX = padLen, SizeY = padW });
                    break;
                case 6:
                    for (int i = 0; i < 3; i++)
                        pads.Add(new PadSpec { Name = (i + 1).ToString(), X = -off, Y = (i - 1) * pitch, SizeX = padLen, SizeY = padW });
                    for (int i = 0; i < 3; i++)
                        pads.Add(new PadSpec { Name = (4 + i).ToString(), X = off, Y = (1 - i) * pitch, SizeX = padLen, SizeY = padW });
                    break;
                default:
                    return GullWingPads(pins, 2, pitch, span);
            }
            return pads;
        }

        /// <summary>BGA: full grid of round NSMD pads (pad = ball * 0.8).</summary>
        public static List<PadSpec> BgaPads(int rows, int cols, double pitch, double ball)
        {
            var pads = new List<PadSpec>();
            double padD = ball * 0.8;
            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < cols; c++)
                {
                    pads.Add(new PadSpec
                    {
                        Name = ColName(c) + (r + 1),
                        X = (c - (cols - 1) / 2.0) * pitch,
                        Y = (r - (rows - 1) / 2.0) * pitch,
                        SizeX = padD,
                        SizeY = padD,
                        Shape = "round"
                    });
                }
            }
            return pads;
        }

        private static string ColName(int c)
        {
            const string letters = "ABCDEFGHJKLMNPRTUVWY";
            return c < letters.Length ? letters[c].ToString() : "X" + c;
        }

        /// <summary>Through-hole rows (DIP/HEADER): hole = pin_d + 0.2, pad = hole + 0.5.</summary>
        public static List<PadSpec> ThroughHolePads(int pins, int rows, double pitch, double rowSpan, double pinD)
        {
            var pads = new List<PadSpec>();
            double hole = pinD + 0.2;
            double padD = hole + 0.5;
            int per = rows <= 1 ? pins : pins / rows;
            int idx = 1;
            for (int r = 0; r < rows; r++)
            {
                double x = rows <= 1 ? 0 : (r - (rows - 1) / 2.0) * rowSpan;
                for (int i = 0; i < per && idx <= pins; i++)
                {
                    pads.Add(new PadSpec
                    {
                        Name = idx.ToString(),
                        X = x,
                        Y = (i - (per - 1) / 2.0) * pitch,
                        SizeX = padD,
                        SizeY = padD,
                        Hole = hole,
                        Shape = "round",
                        Layer = "multilayer"
                    });
                    idx++;
                }
            }
            return pads;
        }
    }
}
