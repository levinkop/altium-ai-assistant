using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace AI.Assistant
{
    /// <summary>
    /// Minimal, dependency-free PDF text extractor used as a fallback when the optional
    /// UglyToad.PdfPig.dll is not deployed. Parses the PDF object tree, decompresses
    /// FlateDecode content streams and pulls text out of the Tj/TJ operators using each
    /// font's ToUnicode CMap when present (otherwise a WinAnsi/Latin-1 fallback).
    /// </summary>
    internal static class PdfTextExtractor
    {
        private const int MaxFileBytes = 200 * 1024 * 1024;
        private const int MaxPages = 5000;

        private static readonly Regex ObjectRegex = new Regex(@"(\d+)\s+(\d+)\s+obj\b", RegexOptions.Compiled);

        public static bool TryExtract(string path, out List<string> pageTexts, out string error)
        {
            pageTexts = null;
            error = null;
            try
            {
                byte[] data = File.ReadAllBytes(path);
                if (data.Length == 0) { error = "Error: PDF file is empty."; return false; }
                if (data.Length > MaxFileBytes) { error = "Error: PDF is too large to parse (over " + (MaxFileBytes / 1048576) + " MB)."; return false; }

                string latin = Latin1(data);
                var objects = new Dictionary<int, PdfObject>();
                int consumedUntil = 0;
                foreach (Match m in ObjectRegex.Matches(latin))
                {
                    if (m.Index < consumedUntil) continue;
                    int num = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                    if (objects.ContainsKey(num)) continue;
                    consumedUntil = Math.Max(consumedUntil, ParseObject(data, m, objects));
                }

                if (objects.Count == 0) { error = "Error: no PDF objects found (not a valid PDF)."; return false; }

                var pages = new List<PdfObject>();
                foreach (PdfObject o in objects.Values.OrderBy(x => x.Offset))
                {
                    if (!(o.Value is Dictionary<string, object> catalog) || !IsName(catalog, "Type", "Catalog")) continue;
                    var root = catalog.TryGetValue("/Pages", out object reference) ? ResolveDict(objects, reference) : null;
                    if (root is Dictionary<string, object> tree) CollectPages(objects, tree, pages, MaxPages);
                    if (pages.Count > 0) break;
                }

                if (pages.Count == 0)
                {
                    foreach (PdfObject o in objects.Values.OrderBy(x => x.Offset))
                    {
                        if (o.Value is Dictionary<string, object> d && IsName(d, "Type", "Pages"))
                            CollectPages(objects, d, pages, MaxPages);
                        if (pages.Count > 0) break;
                    }
                }
                if (pages.Count == 0)
                    pages = objects.Values.OrderBy(o => o.Offset)
                        .Where(o => o.Value is Dictionary<string, object> d && IsName(d, "Type", "Page"))
                        .Take(MaxPages).ToList();
                if (pages.Count == 0) { error = "Error: no pages found in the PDF."; return false; }

                var result = new List<string>(pages.Count);
                foreach (PdfObject page in pages)
                {
                    string text = ExtractPageText(objects, page) ?? "";
                    if (text.Length > 200000) text = text.Substring(0, 200000);
                    result.Add(text);
                }
                pageTexts = result;
                return true;
            }
            catch (Exception ex)
            {
                error = "Error: PDF extraction failed: " + ex.Message;
                return false;
            }
        }

        // ------------------------------------------------------------------ objects

        private sealed class PdfObject
        {
            public int Number;
            public int Offset;
            public object Value;
            public byte[] Stream;
        }

        private sealed class PdfRef
        {
            public int Number;
            public int Generation;
            public override string ToString() { return Number + " " + Generation + " R"; }
        }

        private static int ParseObject(byte[] data, Match m, Dictionary<int, PdfObject> objects)
        {
            int end = data.Length;
            try
            {
                int i = m.Index + m.Length;
                int num = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);

                object val = null;
                byte[] stream = null;
                try
                {
                    object v = ParseValue(data, ref i, end);
                    if (!(v is string ks) || (ks != "endobj" && ks != "endstream" && ks != "stream" && ks != "obj"))
                        val = v;
                }
                catch (Exception ex) { Catch.Log(ex); }

                i = SkipWs(data, i, end);
                if (PeekKeyword(data, i, "stream"))
                {
                    i += 6;
                    if (i < end && data[i] == (byte)'\r') i++;
                    if (i < end && data[i] == (byte)'\n') i++;
                    int start = i;
                    int eIdx = FindKeyword(data, i, "endstream");
                    if (eIdx < 0)
                    {
                        stream = Copy(data, start, end - start);
                    }
                    else
                    {
                        int e = eIdx;
                        if (e > start && data[e - 1] == (byte)'\n') e--;
                        if (e > start && data[e - 1] == (byte)'\r') e--;
                        stream = Copy(data, start, e - start);
                        i = eIdx + 9;
                    }
                }

                i = SkipWs(data, i, end);
                int eo = FindKeyword(data, i, "endobj");
                if (eo >= 0) end = eo + 6;

                if (!objects.ContainsKey(num))
                    objects[num] = new PdfObject { Number = num, Offset = m.Index, Value = val, Stream = stream };
            }
            catch (Exception ex) { Catch.Log(ex); }
            return end;
        }

        private static byte[] Copy(byte[] data, int offset, int length)
        {
            var result = new byte[length];
            Array.Copy(data, offset, result, 0, length);
            return result;
        }

        // ------------------------------------------------------------------ value parsing

        private static bool IsWhite(byte c)
        {
            return c == 0 || c == 9 || c == 10 || c == 12 || c == 13 || c == (byte)' ';
        }

        private static bool IsDelim(byte c)
        {
            return c == (byte)'(' || c == (byte)')' || c == (byte)'<' || c == (byte)'>'
                || c == (byte)'[' || c == (byte)']' || c == (byte)'{' || c == (byte)'}'
                || c == (byte)'/' || c == (byte)'%';
        }

        private static int SkipWs(byte[] b, int i, int end)
        {
            while (i < end)
            {
                byte c = b[i];
                if (c == (byte)'%')
                {
                    while (i < end && b[i] != (byte)'\n' && b[i] != (byte)'\r') i++;
                }
                else if (IsWhite(c))
                {
                    i++;
                }
                else
                {
                    break;
                }
            }
            return i;
        }

        private static object ParseValue(byte[] b, ref int i, int end)
        {
            i = SkipWs(b, i, end);
            if (i >= end) throw new EndOfStreamException();
            byte c = b[i];

            if (c == (byte)'<')
            {
                if (i + 1 < end && b[i + 1] == (byte)'<') return ParseDict(b, ref i, end);
                return ParseHexString(b, ref i, end);
            }
            if (c == (byte)'[') return ParseArray(b, ref i, end);
            if (c == (byte)'(') return ParseLiteralString(b, ref i, end);
            if (c == (byte)'/') return ReadName(b, ref i, end);
            if (c == (byte)'+' || c == (byte)'-' || c == (byte)'.' || (c >= (byte)'0' && c <= (byte)'9'))
            {
                double num = ReadNumber(b, ref i, end);
                int k = SkipWs(b, i, end);
                if (k < end && b[k] >= (byte)'0' && b[k] <= (byte)'9')
                {
                    double gen = ReadNumber(b, ref k, end);
                    int r = SkipWs(b, k, end);
                    if (r < end && b[r] == (byte)'R')
                    {
                        i = r + 1;
                        return new PdfRef { Number = (int)num, Generation = (int)gen };
                    }
                }
                return num;
            }

            string kw = ReadKeyword(b, ref i, end);
            if (kw == "true") return true;
            if (kw == "false") return false;
            if (kw == "null") return null;
            return kw;
        }

        private static string ReadName(byte[] b, ref int i, int end)
        {
            i++;
            int start = i;
            while (i < end && !IsWhite(b[i]) && !IsDelim(b[i]))
            {
                if (b[i] == (byte)'#')
                {
                    return NameWithEscapes(b, ref i, end, start);
                }
                i++;
            }
            return "/" + Latin1(b, start, i - start);
        }

        private static string NameWithEscapes(byte[] b, ref int i, int end, int start)
        {
            var sb = new StringBuilder();
            sb.Append(Latin1(b, start, i - start));
            while (i < end && !IsWhite(b[i]) && !IsDelim(b[i]))
            {
                if (b[i] == (byte)'#' && i + 2 < end)
                {
                    int hi = HexVal(b[i + 1]);
                    int lo = HexVal(b[i + 2]);
                    if (hi >= 0 && lo >= 0)
                    {
                        sb.Append((char)((hi << 4) | lo));
                        i += 3;
                        continue;
                    }
                }
                sb.Append((char)b[i]);
                i++;
            }
            return "/" + sb.ToString();
        }

        private static byte[] ParseLiteralString(byte[] b, ref int i, int end)
        {
            i++;
            var ms = new MemoryStream();
            while (i < end)
            {
                byte c = b[i];
                if (c == (byte)'\\')
                {
                    i++;
                    if (i >= end) break;
                    byte e = b[i];
                    if (e == (byte)'n') { ms.WriteByte((byte)'\n'); i++; }
                    else if (e == (byte)'r') { ms.WriteByte((byte)'\r'); i++; }
                    else if (e == (byte)'t') { ms.WriteByte((byte)'\t'); i++; }
                    else if (e == (byte)'b') { ms.WriteByte(8); i++; }
                    else if (e == (byte)'f') { ms.WriteByte(12); i++; }
                    else if (e == (byte)'(') { ms.WriteByte((byte)'('); i++; }
                    else if (e == (byte)')') { ms.WriteByte((byte)')'); i++; }
                    else if (e == (byte)'\\') { ms.WriteByte((byte)'\\'); i++; }
                    else if (e >= (byte)'0' && e <= (byte)'7')
                    {
                        int v = 0;
                        int digits = 0;
                        while (digits < 3 && i < end && b[i] >= (byte)'0' && b[i] <= (byte)'7')
                        {
                            v = v * 8 + (b[i] - (byte)'0');
                            i++;
                            digits++;
                        }
                        ms.WriteByte((byte)v);
                    }
                    else { ms.WriteByte(e); i++; }
                }
                else if (c == (byte)')') { i++; break; }
                else if (c == (byte)'(') { ms.WriteByte((byte)'('); i++; }
                else { ms.WriteByte(c); i++; }
            }
            return ms.ToArray();
        }

        private static byte[] ParseHexString(byte[] b, ref int i, int end)
        {
            i++;
            var list = new List<byte>();
            int hi = -1;
            while (i < end && b[i] != (byte)'>')
            {
                byte c = b[i];
                if (IsWhite(c)) { i++; continue; }
                int v = HexVal(c);
                if (v < 0) { i++; continue; }
                if (hi < 0) hi = v;
                else { list.Add((byte)((hi << 4) | v)); hi = -1; }
                i++;
            }
            if (hi >= 0) list.Add((byte)(hi << 4));
            if (i < end && b[i] == (byte)'>') i++;
            return list.ToArray();
        }

        private static Dictionary<string, object> ParseDict(byte[] b, ref int i, int end)
        {
            i += 2;
            var dict = new Dictionary<string, object>(StringComparer.Ordinal);
            while (i < end)
            {
                i = SkipWs(b, i, end);
                if (i >= end) break;
                if (b[i] == (byte)'>' && i + 1 < end && b[i + 1] == (byte)'>') { i += 2; break; }
                object key = ParseValue(b, ref i, end);
                if (key is string ks && ks.StartsWith("/", StringComparison.Ordinal))
                {
                    i = SkipWs(b, i, end);
                    object val = ParseValue(b, ref i, end);
                    dict[ks] = val;
                }
                else
                {
                    break;
                }
            }
            return dict;
        }

        private static List<object> ParseArray(byte[] b, ref int i, int end)
        {
            i++;
            var list = new List<object>();
            while (i < end)
            {
                i = SkipWs(b, i, end);
                if (i >= end) break;
                if (b[i] == (byte)']') { i++; break; }
                list.Add(ParseValue(b, ref i, end));
            }
            return list;
        }

        private static double ReadNumber(byte[] b, ref int i, int end)
        {
            int start = i;
            if (i < end && (b[i] == (byte)'+' || b[i] == (byte)'-')) i++;
            bool dot = false;
            while (i < end && ((b[i] >= (byte)'0' && b[i] <= (byte)'9') || (b[i] == (byte)'.' && !dot)))
            {
                if (b[i] == (byte)'.') dot = true;
                i++;
            }
            string s = Encoding.ASCII.GetString(b, start, i - start);
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d : 0;
        }

        private static string ReadKeyword(byte[] b, ref int i, int end)
        {
            int start = i;
            while (i < end && !IsWhite(b[i]) && !IsDelim(b[i])) i++;
            return Latin1(b, start, i - start);
        }

        private static bool PeekKeyword(byte[] b, int i, string kw)
        {
            if (i + kw.Length > b.Length) return false;
            for (int k = 0; k < kw.Length; k++)
                if (b[i + k] != (byte)kw[k]) return false;
            return true;
        }

        private static int FindKeyword(byte[] b, int start, string kw)
        {
            for (int i = start; i + kw.Length <= b.Length; i++)
            {
                bool ok = true;
                for (int k = 0; k < kw.Length; k++)
                {
                    if (b[i + k] != (byte)kw[k]) { ok = false; break; }
                }
                if (ok) return i;
            }
            return -1;
        }

        private static int HexVal(byte c)
        {
            if (c >= (byte)'0' && c <= (byte)'9') return c - (byte)'0';
            if (c >= (byte)'A' && c <= (byte)'F') return c - (byte)'A' + 10;
            if (c >= (byte)'a' && c <= (byte)'f') return c - (byte)'a' + 10;
            return -1;
        }

        // ------------------------------------------------------------------ page extraction

        private static Dictionary<string, object> ResolveDict(Dictionary<int, PdfObject> objects, object val)
        {
            if (val is Dictionary<string, object> d) return d;
            if (val is PdfRef r && objects.TryGetValue(r.Number, out PdfObject o))
                return o.Value as Dictionary<string, object>;
            return null;
        }

        private static PdfObject ResolveObject(Dictionary<int, PdfObject> objects, object val)
        {
            if (val is PdfRef r && objects.TryGetValue(r.Number, out PdfObject o)) return o;
            return null;
        }

        private static bool IsName(Dictionary<string, object> d, string key, string name)
        {
            return d.TryGetValue("/" + key, out object v) && v is string s && s.Equals("/" + name, StringComparison.Ordinal);
        }

        private static void CollectPages(Dictionary<int, PdfObject> objects, Dictionary<string, object> pagesDict, List<PdfObject> acc, int limit,
            HashSet<Dictionary<string, object>> visited = null)
        {
            if (visited == null) visited = new HashSet<Dictionary<string, object>>();
            if (!visited.Add(pagesDict)) return;
            if (acc.Count >= limit || !pagesDict.TryGetValue("/Kids", out object kids)) return;
            if (!(kids is List<object> kidsArr)) return;
            foreach (object kid in kidsArr)
            {
                if (acc.Count >= limit) return;
                PdfObject ko = ResolveObject(objects, kid);
                var kd = ko != null ? ko.Value as Dictionary<string, object> : null;
                if (kd == null) continue;
                if (IsName(kd, "Type", "Page")) acc.Add(ko);
                else if (IsName(kd, "Type", "Pages")) CollectPages(objects, kd, acc, limit, visited);
            }
        }

        private static string ExtractPageText(Dictionary<int, PdfObject> objects, PdfObject page)
        {
            if (!(page.Value is Dictionary<string, object> pdict)) return "";
            byte[] content = ResolveContents(objects, pdict);
            if (content == null || content.Length == 0) return "";
            Dictionary<string, Dictionary<int, string>> fontMaps = ResolveFontMaps(objects, pdict);
            return ExtractText(content, fontMaps);
        }

        private static byte[] ResolveContents(Dictionary<int, PdfObject> objects, Dictionary<string, object> page)
        {
            if (!page.TryGetValue("/Contents", out object c) || c == null) return null;
            var parts = new List<byte[]>();
            CollectStreams(objects, c, parts);
            if (parts.Count == 0) return null;
            using (var ms = new MemoryStream())
            {
                foreach (byte[] p in parts) ms.Write(p, 0, p.Length);
                return ms.ToArray();
            }
        }

        private static void CollectStreams(Dictionary<int, PdfObject> objects, object val, List<byte[]> acc)
        {
            if (val is PdfRef r)
            {
                if (objects.TryGetValue(r.Number, out PdfObject o) && o.Stream != null)
                {
                    byte[] d = DecodeStream(o);
                    if (d != null) acc.Add(d);
                }
                return;
            }
            if (val is List<object> arr)
            {
                foreach (object item in arr) CollectStreams(objects, item, acc);
            }
        }

        private static Dictionary<string, Dictionary<int, string>> ResolveFontMaps(Dictionary<int, PdfObject> objects, Dictionary<string, object> page)
        {
            var result = new Dictionary<string, Dictionary<int, string>>(StringComparer.Ordinal);
            object res = page.ContainsKey("/Resources") ? page["/Resources"] : null;
            Dictionary<string, object> resDict = ResolveDict(objects, res);
            if (resDict == null || !resDict.TryGetValue("/Font", out object f)) return result;
            Dictionary<string, object> fontDict = ResolveDict(objects, f);
            if (fontDict == null) return result;
            foreach (KeyValuePair<string, object> kvp in fontDict)
            {
                string fontName = kvp.Key.TrimStart('/');
                Dictionary<string, object> fontObj = ResolveDict(objects, kvp.Value);
                if (fontObj == null || !fontObj.TryGetValue("/ToUnicode", out object tu)) continue;
                byte[] cmap = ResolveStreamBytes(objects, tu);
                if (cmap == null) continue;
                Dictionary<int, string> map = ParseToUnicode(cmap);
                if (map.Count > 0) result[fontName] = map;
            }
            return result;
        }

        private static byte[] ResolveStreamBytes(Dictionary<int, PdfObject> objects, object val)
        {
            PdfObject o = ResolveObject(objects, val);
            if (o != null && o.Stream != null) return DecodeStream(o);
            return null;
        }

        // ------------------------------------------------------------------ stream decoding

        private static byte[] DecodeStream(PdfObject o)
        {
            if (o.Stream == null) return null;
            byte[] bytes = o.Stream;
            if (!(o.Value is Dictionary<string, object> d)) return bytes;
            object flt = d.ContainsKey("/Filter") ? d["/Filter"] : null;
            var filters = new List<string>();
            if (flt is string name) filters.Add(name.TrimStart('/'));
            else if (flt is List<object> arr)
            {
                foreach (object x in arr)
                    if (x is string s) filters.Add(s.TrimStart('/'));
            }
            foreach (string f in filters)
            {
                switch (f)
                {
                    case "FlateDecode":
                    case "Fl":
                        byte[] inflated = Inflate(bytes);
                        if (inflated != null) bytes = inflated;
                        break;
                    case "ASCIIHexDecode":
                    case "AHx":
                        byte[] hex = AsciiHexDecode(bytes);
                        if (hex != null) bytes = hex;
                        break;
                    case "ASCII85Decode":
                    case "A85":
                        byte[] a85 = Ascii85Decode(bytes);
                        if (a85 != null) bytes = a85;
                        break;
                    case "RunLengthDecode":
                    case "RL":
                        byte[] rl = RunLengthDecode(bytes);
                        if (rl != null) bytes = rl;
                        break;
                }
            }
            return bytes;
        }

        private static byte[] Inflate(byte[] data)
        {
            try
            {
                using (var ms = new MemoryStream(data, 2, data.Length - 2))
                using (var ds = new DeflateStream(ms, CompressionMode.Decompress))
                using (var outMs = new MemoryStream())
                {
                    ds.CopyTo(outMs);
                    return outMs.ToArray();
                }
            }
            catch
            {
                try
                {
                    using (var ms = new MemoryStream(data))
                    using (var ds = new DeflateStream(ms, CompressionMode.Decompress))
                    using (var outMs = new MemoryStream())
                    {
                        ds.CopyTo(outMs);
                        return outMs.ToArray();
                    }
                }
                catch { return null; }
            }
        }

        private static byte[] AsciiHexDecode(byte[] data)
        {
            var list = new List<byte>();
            int hi = -1;
            foreach (byte b in data)
            {
                if (b == (byte)'>') break;
                if (IsWhite(b)) continue;
                int v = HexVal(b);
                if (v < 0) continue;
                if (hi < 0) hi = v;
                else { list.Add((byte)((hi << 4) | v)); hi = -1; }
            }
            if (hi >= 0) list.Add((byte)(hi << 4));
            return list.ToArray();
        }

        private static byte[] Ascii85Decode(byte[] data)
        {
            using (var outMs = new MemoryStream())
            {
                long val = 0;
                int count = 0;
                foreach (byte b in data)
                {
                    if (b == (byte)'>') break;
                    if (b == (byte)'z' && count == 0)
                    {
                        for (int k = 0; k < 4; k++) outMs.WriteByte(0);
                        continue;
                    }
                    if (b < (byte)'!' || b > (byte)'u') continue;
                    val = val * 85 + (b - (byte)'!');
                    count++;
                    if (count == 5)
                    {
                        for (int k = 0; k < 4; k++) outMs.WriteByte((byte)((val >> (24 - k * 8)) & 0xFF));
                        val = 0;
                        count = 0;
                    }
                }
                if (count > 1)
                {
                    for (int k = count; k < 5; k++) val = val * 85 + 84;
                    for (int k = 0; k < count - 1; k++) outMs.WriteByte((byte)((val >> (24 - k * 8)) & 0xFF));
                }
                return outMs.ToArray();
            }
        }

        private static byte[] RunLengthDecode(byte[] data)
        {
            using (var outMs = new MemoryStream())
            {
                int i = 0;
                while (i < data.Length)
                {
                    int n = data[i];
                    i++;
                    if (n == 128) break;
                    if (n < 128)
                    {
                        int count = n + 1;
                        while (count > 0 && i < data.Length)
                        {
                            outMs.WriteByte(data[i]);
                            i++;
                            count--;
                        }
                    }
                    else
                    {
                        int count = 257 - n;
                        if (i >= data.Length) break;
                        byte v = data[i];
                        i++;
                        for (int k = 0; k < count; k++) outMs.WriteByte(v);
                    }
                }
                return outMs.ToArray();
            }
        }

        // ------------------------------------------------------------------ ToUnicode CMap

        private static Dictionary<int, string> ParseToUnicode(byte[] data)
        {
            var map = new Dictionary<int, string>();
            string t = Latin1(data);
            foreach (Match m in Regex.Matches(t, @"beginbfchar(.*?)endbfchar", RegexOptions.Singleline))
            {
                var hexes = new List<string>();
                foreach (Match h in Regex.Matches(m.Groups[1].Value, @"<([0-9A-Fa-f]+)>"))
                    hexes.Add(h.Groups[1].Value);
                for (int i = 0; i + 1 < hexes.Count; i += 2)
                    map[Convert.ToInt32(hexes[i], 16)] = HexToUnicode(hexes[i + 1]);
            }
            foreach (Match m in Regex.Matches(t, @"beginbfrange(.*?)endbfrange", RegexOptions.Singleline))
                ParseBfRange(m.Groups[1].Value, map);
            return map;
        }

        private static void ParseBfRange(string body, Dictionary<int, string> map)
        {
            int idx = 0;
            while (idx < body.Length && map.Count <= 65536)
            {
                Match m1 = Regex.Match(body.Substring(idx), @"^\s*<([0-9A-Fa-f]+)>\s*<([0-9A-Fa-f]+)>\s*");
                if (!m1.Success) break;
                string loHex = m1.Groups[1].Value;
                string hiHex = m1.Groups[2].Value;
                int restIdx = idx + m1.Length;

                Match mArr = Regex.Match(body.Substring(restIdx), @"^\s*\[(.*?)\]", RegexOptions.Singleline);
                if (mArr.Success)
                {
                    var dst = new List<string>();
                    foreach (Match h in Regex.Matches(mArr.Groups[1].Value, @"<([0-9A-Fa-f]+)>"))
                        dst.Add(h.Groups[1].Value);
                    int lo = Convert.ToInt32(loHex, 16);
                    int hi = Convert.ToInt32(hiHex, 16);
                    for (int k = 0; k <= hi - lo && k < dst.Count; k++)
                        map[lo + k] = HexToUnicode(dst[k]);
                    idx = restIdx + mArr.Length;
                    continue;
                }

                Match mDst = Regex.Match(body.Substring(restIdx), @"^\s*<([0-9A-Fa-f]+)>");
                if (!mDst.Success) break;
                byte[] d0 = HexBytes(mDst.Groups[1].Value);
                int lo2 = Convert.ToInt32(loHex, 16);
                int hi2 = Convert.ToInt32(hiHex, 16);
                if (d0.Length == 2)
                {
                    int start = (d0[0] << 8) | d0[1];
                    for (int code = lo2; code <= hi2; code++)
                        map[code] = new string((char)(start + (code - lo2)), 1);
                }
                else if (d0.Length == 1)
                {
                    int start = d0[0];
                    for (int code = lo2; code <= hi2; code++)
                        map[code] = new string((char)(start + (code - lo2)), 1);
                }
                idx = restIdx + mDst.Length;
            }
        }

        private static string HexToUnicode(string hex)
        {
            return BytesToUnicode(HexBytes(hex));
        }

        private static byte[] HexBytes(string hex)
        {
            int len = hex.Length;
            if (len % 2 == 1) len--;
            var bytes = new byte[len / 2];
            for (int k = 0; k < bytes.Length; k++)
                bytes[k] = (byte)Convert.ToInt32(hex.Substring(k * 2, 2), 16);
            return bytes;
        }

        private static string BytesToUnicode(byte[] b)
        {
            if (b == null || b.Length == 0) return "";
            if (b.Length == 1) return new string((char)b[0], 1);
            if (b.Length % 2 == 0)
            {
                var chars = new char[b.Length / 2];
                bool ok = true;
                for (int k = 0; k < chars.Length; k++)
                {
                    int u = (b[k * 2] << 8) | b[k * 2 + 1];
                    if (u == 0) { ok = false; break; }
                    chars[k] = (char)u;
                }
                if (ok) return new string(chars);
            }
            return Latin1(b);
        }

        // ------------------------------------------------------------------ text operators

        private static string ExtractText(byte[] content, Dictionary<string, Dictionary<int, string>> fontMaps)
        {
            var sb = new StringBuilder(content.Length);
            var operands = new List<object>();
            string curFont = null;
            int i = 0;
            int n = content.Length;
            while (i < n)
            {
                int iterStart = i;
                i = SkipWs(content, i, n);
                if (i >= n) break;
                byte c = content[i];
                if (c == (byte)'/' || c == (byte)'(' || c == (byte)'[' || c == (byte)'<'
                    || (c >= (byte)'0' && c <= (byte)'9') || c == (byte)'+' || c == (byte)'-' || c == (byte)'.')
                {
                    try { operands.Add(ParseValue(content, ref i, n)); }
                    catch { break; }
                    if (i <= iterStart) break;
                    continue;
                }
                string op = ReadOperator(content, ref i, n);
                if (op == null || i <= iterStart) break;
                switch (op)
                {
                    case "Tf":
                        for (int k = operands.Count - 1; k >= 0; k--)
                            if (operands[k] is string name) { curFont = name.TrimStart('/'); break; }
                        break;
                    case "Tj":
                        if (operands.Count > 0 && operands[operands.Count - 1] is byte[] bs)
                            AppendDecoded(sb, bs, curFont, fontMaps);
                        break;
                    case "'":
                    case "\"":
                        if (operands.Count > 0 && operands[operands.Count - 1] is byte[] bs1)
                        {
                            AppendDecoded(sb, bs1, curFont, fontMaps);
                            Newline(sb);
                        }
                        break;
                    case "TJ":
                        for (int k = operands.Count - 1; k >= 0; k--)
                        {
                            if (operands[k] is List<object> arr)
                            {
                                foreach (object item in arr)
                                {
                                    if (item is byte[] bs2) AppendDecoded(sb, bs2, curFont, fontMaps);
                                    else if (item is double dbl && dbl < -100) sb.Append(' ');
                                }
                                break;
                            }
                        }
                        break;
                    case "Td":
                    case "TD":
                    case "T*":
                    case "Tm":
                    case "BT":
                    case "ET":
                        Newline(sb);
                        break;
                }
                operands.Clear();
            }
            return sb.ToString().Trim('\n', ' ', '\r');
        }

        private static string ReadOperator(byte[] b, ref int i, int end)
        {
            int start = i;
            while (i < end)
            {
                byte c = b[i];
                bool ok = (c >= (byte)'a' && c <= (byte)'z') || (c >= (byte)'A' && c <= (byte)'Z')
                    || c == (byte)'*' || c == (byte)'\'' || c == (byte)'"';
                if (!ok) break;
                i++;
            }
            return Latin1(b, start, i - start);
        }

        private static void Newline(StringBuilder sb)
        {
            if (sb.Length == 0 || sb[sb.Length - 1] != '\n') sb.Append('\n');
        }

        private static void AppendDecoded(StringBuilder sb, byte[] bytes, string font, Dictionary<string, Dictionary<int, string>> fontMaps)
        {
            Dictionary<int, string> map = null;
            if (font != null && fontMaps != null)
                fontMaps.TryGetValue(font, out map);
            if (map == null || map.Count == 0)
            {
                foreach (byte b in bytes) sb.Append(FallbackChar(b));
                return;
            }
            bool wide = map.Any(kvp => kvp.Key > 255);
            int i = 0;
            while (i < bytes.Length)
            {
                if (wide && i + 1 < bytes.Length)
                {
                    int code2 = (bytes[i] << 8) | bytes[i + 1];
                    if (map.TryGetValue(code2, out string s2))
                    {
                        sb.Append(s2);
                        i += 2;
                        continue;
                    }
                }
                int code1 = bytes[i];
                if (map.TryGetValue(code1, out string s1)) sb.Append(s1);
                else sb.Append(FallbackChar((byte)code1));
                i++;
            }
        }

        private const string Cp1252High =
            "\u20AC\uFFFD\u201A\u0192\u201E\u2026\u2020\u2021\u02C6\u2030\u0160\u2039\u0152\uFFFD\u017D\uFFFD" +
            "\uFFFD\u2018\u2019\u201C\u201D\u2022\u2013\u2014\u02DC\u2122\u0161\u203A\u0153\uFFFD\u017E\u0178";

        private static char FallbackChar(byte b)
        {
            if (b < 0x20) return ' ';
            if (b < 0x80) return (char)b;
            if (b < 0xA0) return Cp1252High[b - 0x80];
            return (char)b;
        }

        // Latin-1 decoding (each byte maps to the same Unicode code point).
        private static string Latin1(byte[] b)
        {
            return Latin1(b, 0, b.Length);
        }

        private static string Latin1(byte[] b, int offset, int length)
        {
            var chars = new char[length];
            for (int i = 0; i < length; i++) chars[i] = (char)b[offset + i];
            return new string(chars);
        }
    }
}
