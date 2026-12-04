using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace AI.Assistant
{
    /// <summary>
    /// Web and datasheet tools: fetch web pages as text, web search, download and
    /// extract PDF datasheets (pin tables, reference circuits) for symbol/schematic
    /// generation. PDF extraction uses UglyToad.PdfPig when its DLL is deployed next
    /// to the plugin (optional dependency, loaded by reflection).
    /// </summary>
    public static partial class AltiumHelper
    {
        private static readonly HttpClient _webHttp = CreateWebClient();

        private static HttpClient CreateWebClient()
        {
            var handler = new HttpClientHandler
            {
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
                AllowAutoRedirect = true
            };
            var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(60) };
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0 Safari/537.36");
            client.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", "en-US,en;q=0.9");
            return client;
        }

        /// <summary>Fetches a web page and returns its text content (scripts/styles stripped).</summary>
        public static string WebFetch(string url, int maxChars = 12000)
        {
            if (string.IsNullOrWhiteSpace(url)) return "Error: url is required.";
            try
            {
                if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                    url = "https://" + url;
                string html = _webHttp.GetStringAsync(url).GetAwaiter().GetResult();
                string text = HtmlToText(html);
                if (string.IsNullOrWhiteSpace(text))
                    return "Error: could not extract text from " + url;
                if (text.Length > maxChars) text = text.Substring(0, maxChars) + "\n... (truncated)";
                return "URL: " + url + "\n" + text;
            }
            catch (Exception ex)
            {
                return "Error: fetch failed: " + ex.Message;
            }
        }

        internal static string HtmlToText(string html)
        {
            string body = html;
            var mMain = Regex.Match(html, @"<main[^>]*>.*?</main>", RegexOptions.Singleline | RegexOptions.IgnoreCase);
            if (mMain.Success) body = mMain.Value;
            body = Regex.Replace(body, @"<script.*?</script>", " ", RegexOptions.Singleline | RegexOptions.IgnoreCase);
            body = Regex.Replace(body, @"<style.*?</style>", " ", RegexOptions.Singleline | RegexOptions.IgnoreCase);
            body = Regex.Replace(body, @"<!--.*?-->", " ", RegexOptions.Singleline);
            body = Regex.Replace(body, @"<(nav|header|footer|aside|form)[^>]*>.*?</\1>", " ", RegexOptions.Singleline | RegexOptions.IgnoreCase);
            body = Regex.Replace(body, @"<(p|div|li|tr|h1|h2|h3|h4|h5|h6|section|table|pre|blockquote|ul|ol|br|td|th)[^>]*>", "\n", RegexOptions.IgnoreCase);
            body = Regex.Replace(body, @"<[^>]+>", " ");
            body = WebUtility.HtmlDecode(body);
            body = body.Replace('\t', ' ').Replace('\r', ' ');
            body = Regex.Replace(body, @"[ ]+", " ");
            body = Regex.Replace(body, @" ?\n ?", "\n");
            body = Regex.Replace(body, @"\n{3,}", "\n\n");
            return body.Trim();
        }

        /// <summary>General web search (DuckDuckGo). Returns titles + URLs + snippets.</summary>
        public static string WebSearch(string query, int maxResults = 8)
        {
            if (string.IsNullOrWhiteSpace(query)) return "Error: query is required.";
            try
            {
                string url = "https://html.duckduckgo.com/html/?q=" + Uri.EscapeDataString(query);
                string html = _webHttp.GetStringAsync(url).GetAwaiter().GetResult();
                var results = new List<Dictionary<string, object>>();
                foreach (Match m in Regex.Matches(html,
                    @"class=""result__a""[^>]*href=""(?<href>[^""]+)""[^>]*>(?<title>.*?)</a>",
                    RegexOptions.Singleline | RegexOptions.IgnoreCase))
                {
                    if (results.Count >= maxResults) break;
                    string href = WebUtility.HtmlDecode(m.Groups["href"].Value);
                    var um = Regex.Match(href, @"uddg=([^&]+)");
                    if (um.Success) href = WebUtility.UrlDecode(um.Groups[1].Value);
                    string title = Regex.Replace(WebUtility.HtmlDecode(m.Groups["title"].Value), "<[^>]+>", "").Trim();
                    if (string.IsNullOrEmpty(title) || string.IsNullOrEmpty(href)) continue;
                    results.Add(new Dictionary<string, object> { ["title"] = title, ["url"] = href });
                }
                if (results.Count == 0) return "No results (search provider may be blocked from this machine).";
                return DesignJson.ToJson(results);
            }
            catch (Exception ex)
            {
                return "Error: search failed: " + ex.Message;
            }
        }

        /// <summary>
        /// Downloads a PDF datasheet (or uses a local .pdf path), extracts its text and
        /// returns page count + the first pages' text. The PDF is cached locally.
        /// </summary>
        public static string DatasheetFetch(string urlOrPath, int maxChars = 8000)
        {
            if (!EnsurePdfAvailable(urlOrPath, out string path, out string err)) return err;

            string text = PdfExtractAll(path, out int pages, out string pdfErr);
            if (text == null) return pdfErr;

            string head = "DATASHEET: " + Path.GetFileName(path) + " (" + pages + " pages, cached at " + path + ")\n";
            if (text.Length > maxChars) text = text.Substring(0, maxChars) + "\n... (truncated; use datasheet_pin_table for pin data)";
            return head + text;
        }

        /// <summary>
        /// Extracts pages likely containing the pin table / pinout of a PDF datasheet
        /// (pages mentioning "pin", "pinout", "terminal", "pad" near a table).
        /// Returns the text of those pages for LLM pin extraction.
        /// </summary>
        public static string DatasheetPinTable(string urlOrPath, int maxPages = 8)
        {
            if (!EnsurePdfAvailable(urlOrPath, out string path, out string err)) return err;

            var pageTexts = PdfExtractPages(path, out string pdfErr);
            if (pageTexts == null) return pdfErr;

            var pinPages = new List<string>();
            var pageNumbers = new List<int>();
            for (int i = 0; i < pageTexts.Count; i++)
            {
                string t = pageTexts[i];
                if (IsTocPage(t)) continue;
                int score = 0;
                foreach (string kw in new[] { "pin description", "pin configuration", "pinout", "pin assignment", "terminal description", "pin function", "pin name", "pad description" })
                    if (t.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0) score += 3;
                if (Regex.IsMatch(t, @"\bpin\s*(no\.?|number|#)\b", RegexOptions.IgnoreCase)) score += 2;
                if (score >= 2)
                {
                    pageNumbers.Add(i + 1);
                    if (pinPages.Count < Math.Max(1, maxPages)) pinPages.Add("=== PAGE " + (i + 1) + " ===\n" + t);
                }
            }

            if (pinPages.Count == 0)
                return "No obvious pin-table pages found in " + Path.GetFileName(path) + ". Use datasheet_fetch to inspect the document manually.";

            string joined = string.Join("\n\n", pinPages);
            if (joined.Length > 16000) joined = joined.Substring(0, 16000) + "\n... (truncated)";
            return "PIN TABLE PAGES of " + Path.GetFileName(path) + ":\nPhysical PDF pages: "
                + string.Join(", ", pageNumbers) + ". Use pdf_find_text for the exact package variant, then pdf_read/pdf_render_page on those pages.\n\n" + joined
                + "\n\nExtract the pins as JSON [{\"designator\":\"1\",\"name\":\"VCC\",\"electrical\":\"power|input|output|io|passive\",\"side\":\"left|right\"}] and pass them to sch_lib_add_symbol.";
        }

        /// <summary>
        /// Heuristic first-pass pin extraction from a datasheet PDF: scans the pin-table
        /// pages for lines matching "N PINNAME [description]" and returns structured JSON
        /// (designator/name/type). Always verify the result against the datasheet before
        /// building a symbol — OCR-free PDF text can contain table artifacts.
        /// </summary>
        public static string DatasheetPinParse(string urlOrPath, int maxPages = 8)
        {
            if (!EnsurePdfAvailable(urlOrPath, out string path, out string err)) return err;

            var pageTexts = PdfExtractPages(path, out string pdfErr);
            if (pageTexts == null) return pdfErr;

            var rows = ExtractPinRows(pageTexts, maxPages);

            return DesignJson.ToJson(new Dictionary<string, object>
            {
                ["source"] = Path.GetFileName(path),
                ["pins"] = rows,
                ["count"] = rows.Count,
                ["note"] = "Heuristic extraction - verify names and electrical types against the datasheet before building a symbol."
            });
        }

        /// <summary>
        /// Scans the pin-table pages of a PDF (skipping TOC/front matter) and returns pin
        /// rows (designator/name/type, mapped to Altium electrical types) in numeric order.
        /// </summary>
        private static List<Dictionary<string, object>> ExtractPinRows(List<string> pageTexts, int maxPages)
        {
            var seen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            int pinPagesSeen = 0;
            foreach (string t in pageTexts)
            {
                if (IsTocPage(t)) continue;
                int score = 0;
                foreach (string kw in new[] { "pin description", "pin configuration", "pinout", "pin assignment", "terminal description", "pin function", "pin name", "pad description" })
                    if (t.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0) score += 3;
                if (Regex.IsMatch(t, @"\bpin\s*(no\.?|number|#)\b", RegexOptions.IgnoreCase)) score += 2;
                if (score < 2) continue;
                pinPagesSeen++;

                foreach (string line in t.Split('\n'))
                {
                    if (!TryParsePinRow(line, out string num, out string name, out string type)) continue;
                    if (!seen.ContainsKey(num))
                        seen[num] = name + (type.Length > 0 ? "|" + MapPinType(type) : "");
                }
                if (pinPagesSeen >= maxPages) break;
                if (seen.Count >= 500) break;
            }

            var rows = new List<Dictionary<string, object>>();
            foreach (var kvp in seen.OrderBy(k => ParseInt(k.Key)).Take(200))
            {
                string[] parts = kvp.Value.Split('|');
                string mapped = parts.Length > 1 ? parts[1] : "";
                rows.Add(new Dictionary<string, object>
                {
                    ["designator"] = kvp.Key,
                    ["name"] = parts[0],
                    ["type"] = mapped,
                    ["electrical"] = mapped
                });
            }
            return rows;
        }

        /// <summary>
        /// True for pages that look like a table of contents or an index (a "contents"/
        /// "index" heading combined with bare page numbers, or many dotted-leader lines
        /// ending in a page number). The pin scanners must skip these so TOC entries are
        /// not mistaken for pin rows.
        /// </summary>
        private static bool IsTocPage(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            string head = text.Length > 200 ? text.Substring(0, 200) : text;
            bool explicitHeading = Regex.IsMatch(head, @"\b(table\s+of\s+)?contents\b|\bindex\b", RegexOptions.IgnoreCase);
            int leaderLines = 0;
            int numberedEntryLines = 0;
            int bareNumberLines = 0;
            foreach (string raw in text.Replace("\r\n", "\n").Split('\n'))
            {
                string l = raw.Trim();
                // Dotted leaders ending in a page number. PDF extraction often splits
                // the dots with spaces (". . . . 42"), so tolerate optional spaces.
                if (Regex.IsMatch(l, @".{3,}(?:\.\s*){2,}\.?\s*\d{1,3}\s*$")) leaderLines++;
                // "4 Pinouts and pin description ... 42": a numbered title made of words
                // followed by a trailing page number. Deliberately requires the title to
                // contain letters only (no digits) so multi-package pin rows like
                // "49 A2 76 109 A14 137" are not counted.
                else if (Regex.IsMatch(l, @"^\d{1,3}\s+[A-Za-z][A-Za-z ]{3,}\s*\.?\s*\d{1,3}\s*$")) numberedEntryLines++;
                else if (Regex.IsMatch(l, @"^\d{1,3}\s*$") && l.Length <= 4) bareNumberLines++;
            }
            bool manyLeaders = leaderLines >= 6;
            bool manyEntries = numberedEntryLines >= 10;
            bool headingWithNumbers = explicitHeading && (leaderLines >= 2 || numberedEntryLines >= 3 || bareNumberLines >= 4);
            return manyLeaders || manyEntries || headingWithNumbers;
        }

        private static readonly string[] PinRowStopwords =
        {
            "pin", "no", "number", "name", "description", "type", "signal", "function",
            "designator", "symbol", "package", "part", "table", "output", "input"
        };

        /// <summary>
        /// Recognizes a datasheet pin-table row: "&lt;number&gt; &lt;NAME&gt; [&lt;type&gt;] ..."
        /// (1-3 digit pin number, an alphabetic pin name, then an optional short type
        /// token). Rejects headers, separators, bare numbers (page/column numbers) and
        /// TOC-style entries.
        /// </summary>
        private static bool TryParsePinRow(string line, out string number, out string name, out string type)
        {
            number = null;
            name = null;
            type = "";
            string l = line.Trim();
            if (l.Length == 0) return false;
            if (Regex.IsMatch(l, @"^[-=_.\s]+$")) return false;

            var m = Regex.Match(l, @"^(\d{1,3})\s+([A-Za-z][A-Za-z0-9_\-/]{0,20})(?:\s+(.+))?$");
            if (!m.Success) return false;
            string nm = m.Groups[2].Value;
            if (PinRowStopwords.Contains(nm, StringComparer.OrdinalIgnoreCase)) return false;

            string rest = m.Groups[3].Success ? m.Groups[3].Value.Trim() : "";
            string firstRest = rest.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
            if (firstRest.Length >= 1 && firstRest.Length <= 8 &&
                Regex.IsMatch(firstRest, @"^[A-Za-z][A-Za-z0-9_/]*$"))
            {
                // A lowercase word right after the name marks a title-like line
                // (e.g. "4 Pinouts AND pin description"), not a pin-table row.
                if (firstRest == firstRest.ToLowerInvariant()) return false;
                type = firstRest;
            }

            number = m.Groups[1].Value;
            name = nm;
            return true;
        }

        /// <summary>
        /// Maps a datasheet pin-table type token to an Altium electrical type used by
        /// sch_lib_add_symbol (power|input|output|io|passive|open_collector|...).
        /// </summary>
        private static string MapPinType(string token)
        {
            if (string.IsNullOrEmpty(token)) return "";
            string t = token.Trim().ToUpperInvariant();
            if (t == "P" || t == "PWR" || t == "PWRIN" || t == "VCC" || t == "VDD" || t == "VBAT" ||
                t == "VDDIO" || t == "VCCA" || t == "AVCC" || t.StartsWith("VDD") || t.StartsWith("VCC"))
                return "power";
            if (t == "GND" || t == "VSS" || t == "VEE" || t == "AGND") return "power";
            if (t == "I" || t == "IN" || t == "INPUT" || t == "A" || t == "AN" || t == "ANLG" || t == "AI" || t == "D" || t == "DI")
                return "input";
            if (t == "O" || t == "OUT" || t == "OUTPUT" || t == "DO" || t == "AO" || t == "DA")
                return "output";
            if (t == "IO" || t == "I/O" || t == "BIDIR" || t == "BIDI" || t == "B" || t == "INOUT" || t == "DIO")
                return "io";
            if (t == "NC") return "passive";
            if (t == "OD" || t == "OC" || t == "OPENCOLLECTOR" || t == "OPEN") return "open_collector";
            if (t == "OE" || t == "OPENEMITTER") return "open_emitter";
            if (t == "HIZ" || t == "TRI") return "hiz";
            return t.ToLowerInvariant();
        }

        /// <summary>
        /// Reads any PDF file (local path or http URL) and returns its text page by
        /// page. Optional fromPage/toPage select a page range; maxChars caps the
        /// response. General-purpose: datasheets, manuals, application notes, reports.
        /// </summary>
        public static string PdfRead(string urlOrPath, int fromPage = 1, int toPage = 0, int maxChars = 12000)
        {
            if (!EnsurePdfAvailable(urlOrPath, out string path, out string err)) return err;

            var pageTexts = PdfExtractPages(path, out string pdfErr);
            if (pageTexts == null) return pdfErr;

            int pages = pageTexts.Count;
            if (fromPage < 1) fromPage = 1;
            if (toPage <= 0 || toPage > pages) toPage = pages;
            if (fromPage > toPage)
                return "Error: fromPage (" + fromPage + ") is after toPage (" + toPage + ").";

            var sb = new StringBuilder();
            sb.Append("PDF: ").Append(Path.GetFileName(path)).Append(" (").Append(pages)
              .Append(" pages, pages ").Append(fromPage).Append("-").Append(toPage).Append(")\n\n");
            for (int p = fromPage; p <= toPage; p++)
            {
                sb.Append("=== PAGE ").Append(p).Append(" ===\n").Append(pageTexts[p - 1]).Append("\n\n");
                if (sb.Length > maxChars) break;
            }
            string result = sb.ToString().TrimEnd();
            if (result.Length > maxChars)
                result = result.Substring(0, maxChars)
                    + "\n... (truncated; read the rest with pdf_read using a narrower fromPage/toPage range)";
            return result;
        }

        /// <summary>Finds PDF pages containing any literal query term separated by |, with context and actual PDF page numbers.</summary>
        public static string PdfFindText(string urlOrPath, string query, int maxMatches = 12)
        {
            if (string.IsNullOrWhiteSpace(query)) return "Error: query is required.";
            if (!EnsurePdfAvailable(urlOrPath, out string path, out string error)) return error;
            var pages = PdfExtractPages(path, out error);
            if (pages == null) return error;
            return FindPdfText(pages, query, maxMatches);
        }

        private static string FindPdfText(List<string> pages, string query, int maxMatches)
        {
            var terms = (query ?? "").Split('|').Select(t => t.Trim()).Where(t => t.Length > 0).ToArray();
            if (terms.Length == 0) return "Error: query must contain a search term.";
            maxMatches = Math.Max(1, Math.Min(maxMatches, 30));
            var result = new StringBuilder("PDF search (1-based physical PDF pages; printed page labels may differ; contents/index pages omitted):\n");
            int matches = 0;
            for (int i = 0; i < pages.Count; i++)
            {
                string text = pages[i] ?? "";
                if (IsTocPage(text)) continue;
                int first = int.MaxValue;
                foreach (string term in terms)
                {
                    int position = text.IndexOf(term, StringComparison.OrdinalIgnoreCase);
                    if (position >= 0) first = Math.Min(first, position);
                }
                if (first == int.MaxValue) continue;
                int start = Math.Max(0, first - 120);
                result.Append("=== PAGE ").Append(i + 1).Append(" ===\n")
                    .Append(text.Substring(start, Math.Min(650, text.Length - start))).Append("\n\n");
                if (++matches >= maxMatches)
                {
                    result.Append("Match limit reached; narrow the query if needed.\n");
                    break;
                }
            }
            if (matches == 0) result.Append("No text matches. Scanned pages require visual inspection.\n");
            result.Append("Use pdf_read or pdf_render_page on the matching physical pages; search excerpts do not verify table alignment.");
            return result.ToString();
        }

        private static int ParseInt(string s)
        {
            return int.TryParse(s, out int n) ? n : int.MaxValue;
        }

        private static bool EnsurePdfAvailable(string urlOrPath, out string path, out string error)
        {
            path = null;
            error = null;
            if (string.IsNullOrWhiteSpace(urlOrPath))
            {
                error = "Error: urlOrPath is required.";
                return false;
            }

            if (urlOrPath.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                string fileName = Regex.Replace(urlOrPath, @"[^a-zA-Z0-9]+", "_").Trim('_');
                if (fileName.Length > 80) fileName = fileName.Substring(0, 80);
                path = Path.Combine(MCPSettings.CacheDir, fileName + ".pdf");
                if (!File.Exists(path))
                {
                    try
                    {
                        byte[] data = _webHttp.GetByteArrayAsync(urlOrPath).GetAwaiter().GetResult();
                        if (data.Length < 1000 || !(data[0] == '%' && data[1] == 'P'))
                        {
                            error = "Error: the URL did not return a PDF document (" + data.Length + " bytes).";
                            return false;
                        }
                        File.WriteAllBytes(path, data);
                    }
                    catch (Exception ex)
                    {
                        error = "Error: PDF download failed: " + ex.Message;
                        return false;
                    }
                }
            }
            else
            {
                path = urlOrPath;
                if (!File.Exists(path))
                {
                    error = "Error: file not found: " + path;
                    return false;
                }
            }
            return true;
        }

        // ------------------------------------------------------------------ PDF via PdfPig (optional, reflection)

        private static Assembly _pdfAsm;
        private static bool _pdfTried;

        private sealed class PdfPageCacheEntry
        {
            public long Length;
            public DateTime LastWriteUtc;
            public List<string> Pages;
        }

        private static readonly Dictionary<string, PdfPageCacheEntry> _pageCache =
            new Dictionary<string, PdfPageCacheEntry>(StringComparer.OrdinalIgnoreCase);
        private static readonly object _pageCacheLock = new object();

        private static Assembly PdfAssembly()
        {
            if (_pdfTried) return _pdfAsm;
            _pdfTried = true;
            try
            {
                string dir = Path.GetDirectoryName(typeof(AltiumHelper).Assembly.Location);
                string candidate = Path.Combine(dir, "UglyToad.PdfPig.dll");
                if (File.Exists(candidate))
                    _pdfAsm = Assembly.LoadFrom(candidate);
            }
            catch (Exception ex) { ServerLog.Write("PDF", "PdfPig load failed: " + ex.Message); }
            return _pdfAsm;
        }

        private const string PdfMissing =
            "Error: PDF support needs UglyToad.PdfPig.dll deployed next to AI.Assistant.dll " +
            "(download the UglyToad.PdfPig NuGet package, .NET Framework build, and copy the DLL into the extension folder).";

        private static string PdfExtractAll(string path, out int pages, out string error)
        {
            var pageTexts = PdfExtractPages(path, out error);
            pages = pageTexts?.Count ?? 0;
            if (pageTexts == null) return null;
            var sb = new StringBuilder();
            for (int i = 0; i < pageTexts.Count; i++)
                sb.Append("=== PAGE ").Append(i + 1).Append(" ===\n").Append(pageTexts[i]).Append("\n\n");
            return sb.ToString();
        }

        private static List<string> PdfExtractPages(string path, out string error)
        {
            error = null;

            try
            {
                var fi = new FileInfo(path);
                lock (_pageCacheLock)
                {
                    if (_pageCache.TryGetValue(path, out PdfPageCacheEntry entry) &&
                        entry.Length == fi.Length && entry.LastWriteUtc == fi.LastWriteTimeUtc)
                        return entry.Pages;
                }
            }
            catch { }

            List<string> pages = null;
            Assembly asm = PdfAssembly();
            if (asm != null)
            {
                try { pages = PdfExtractPagesPdfPig(asm, path); }
                catch (Exception ex)
                {
                    ServerLog.Write("PDF", "PdfPig extraction failed, using built-in parser: " + ex.Message);
                }
            }

            if (pages == null)
            {
                if (PdfTextExtractor.TryExtract(path, out List<string> builtin, out error))
                    pages = builtin;
                else if (error == null) error = PdfMissing;
            }

            if (pages != null)
            {
                try
                {
                    var fi2 = new FileInfo(path);
                    lock (_pageCacheLock)
                    {
                        _pageCache[path] = new PdfPageCacheEntry
                        {
                            Length = fi2.Length,
                            LastWriteUtc = fi2.LastWriteTimeUtc,
                            Pages = pages
                        };
                    }
                }
                catch { }
            }
            return pages;
        }

        private static List<string> PdfExtractPagesPdfPig(Assembly asm, string path)
        {
            Type docType = asm.GetType("UglyToad.PdfPig.PdfDocument");
            MethodInfo open = (docType?.GetMethod("Open", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string) }, null)) ?? throw new InvalidOperationException("incompatible PdfPig assembly (no PdfDocument.Open)");
            using (IDisposable doc = (IDisposable)open.Invoke(null, new object[] { path }))
            {
                var texts = new List<string>();
                MethodInfo getPages = docType.GetMethod("GetPages", BindingFlags.Public | BindingFlags.Instance);
                foreach (object page in (System.Collections.IEnumerable)getPages.Invoke(doc, null))
                {
                    string text = page.GetType().GetProperty("Text")?.GetValue(page, null) as string ?? "";
                    texts.Add(text);
                }
                return texts;
            }
        }
    }
}
