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
            string path;
            string err;
            if (!EnsurePdfAvailable(urlOrPath, out path, out err)) return err;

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
            string path;
            string err;
            if (!EnsurePdfAvailable(urlOrPath, out path, out err)) return err;

            var pageTexts = PdfExtractPages(path, out string pdfErr);
            if (pageTexts == null) return pdfErr;

            var pinPages = new List<string>();
            for (int i = 0; i < pageTexts.Count; i++)
            {
                string t = pageTexts[i];
                int score = 0;
                foreach (string kw in new[] { "pin description", "pin configuration", "pinout", "pin assignment", "terminal description", "pin function", "pin name", "pad description" })
                    if (t.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0) score += 3;
                if (Regex.IsMatch(t, @"\bpin\s*(no\.?|number|#)\b", RegexOptions.IgnoreCase)) score += 2;
                if (score >= 2) pinPages.Add("=== PAGE " + (i + 1) + " ===\n" + t);
                if (pinPages.Count >= maxPages) break;
            }

            if (pinPages.Count == 0)
                return "No obvious pin-table pages found in " + Path.GetFileName(path) + ". Use datasheet_fetch to inspect the document manually.";

            string joined = string.Join("\n\n", pinPages);
            if (joined.Length > 16000) joined = joined.Substring(0, 16000) + "\n... (truncated)";
            return "PIN TABLE PAGES of " + Path.GetFileName(path) + ":\n\n" + joined
                + "\n\nExtract the pins as JSON [{\"designator\":\"1\",\"name\":\"VCC\",\"electrical\":\"power|input|output|io|passive\",\"side\":\"left|right\"}] and pass them to schlib_add_symbol.";
        }

        /// <summary>
        /// Heuristic first-pass pin extraction from a datasheet PDF: scans the pin-table
        /// pages for lines matching "N PINNAME [description]" and returns structured JSON
        /// (designator/name/type). Always verify the result against the datasheet before
        /// building a symbol — OCR-free PDF text can contain table artifacts.
        /// </summary>
        public static string DatasheetPinParse(string urlOrPath, int maxPages = 8)
        {
            string path;
            string err;
            if (!EnsurePdfAvailable(urlOrPath, out path, out err)) return err;

            var pageTexts = PdfExtractPages(path, out string pdfErr);
            if (pageTexts == null) return pdfErr;

            var seen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            int pinPagesSeen = 0;
            foreach (string t in pageTexts)
            {
                int score = 0;
                foreach (string kw in new[] { "pin description", "pin configuration", "pinout", "pin assignment", "terminal description", "pin function", "pin name", "pad description" })
                    if (t.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0) score += 3;
                if (Regex.IsMatch(t, @"\bpin\s*(no\.?|number|#)\b", RegexOptions.IgnoreCase)) score += 2;
                if (score < 2) continue;
                pinPagesSeen++;

                foreach (string line in t.Split('\n'))
                {
                    var m = Regex.Match(line, @"^\s*(\d{1,3})\s+([A-Za-z_][A-Za-z0-9_\-/]*)(?:\s+(.+))?$");
                    if (!m.Success) continue;
                    string num = m.Groups[1].Value;
                    string name = m.Groups[2].Value;
                    if (name.Equals("pin", StringComparison.OrdinalIgnoreCase) || name.Equals("no", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!seen.ContainsKey(num))
                        seen[num] = name + (m.Groups[3].Success ? "|" + m.Groups[3].Value.Trim() : "");
                }
                if (pinPagesSeen >= maxPages) break;
                if (seen.Count >= 500) break;
            }

            var rows = new List<Dictionary<string, object>>();
            foreach (var kvp in seen.OrderBy(k => ParseInt(k.Key)).Take(200))
            {
                string[] parts = kvp.Value.Split('|');
                rows.Add(new Dictionary<string, object>
                {
                    ["designator"] = kvp.Key,
                    ["name"] = parts[0],
                    ["type"] = parts.Length > 1 ? parts[1] : ""
                });
            }

            return DesignJson.ToJson(new Dictionary<string, object>
            {
                ["source"] = Path.GetFileName(path),
                ["pins"] = rows,
                ["count"] = rows.Count,
                ["note"] = "Heuristic extraction - verify names and electrical types against the datasheet before building a symbol."
            });
        }

        /// <summary>
        /// Reads any PDF file (local path or http URL) and returns its text page by
        /// page. Optional fromPage/toPage select a page range; maxChars caps the
        /// response. General-purpose: datasheets, manuals, application notes, reports.
        /// </summary>
        public static string PdfRead(string urlOrPath, int fromPage = 1, int toPage = 0, int maxChars = 12000)
        {
            string path;
            string err;
            if (!EnsurePdfAvailable(urlOrPath, out path, out err)) return err;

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

        private static int ParseInt(string s)
        {
            int n;
            return int.TryParse(s, out n) ? n : int.MaxValue;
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
            Assembly asm = PdfAssembly();
            if (asm != null)
            {
                try { return PdfExtractPagesPdfPig(asm, path); }
                catch (Exception ex)
                {
                    ServerLog.Write("PDF", "PdfPig extraction failed, using built-in parser: " + ex.Message);
                }
            }

            List<string> builtin;
            if (PdfTextExtractor.TryExtract(path, out builtin, out error))
                return builtin;
            if (error == null) error = PdfMissing;
            return null;
        }

        private static List<string> PdfExtractPagesPdfPig(Assembly asm, string path)
        {
            Type docType = asm.GetType("UglyToad.PdfPig.PdfDocument");
            MethodInfo open = docType?.GetMethod("Open", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string) }, null);
            if (open == null) throw new InvalidOperationException("incompatible PdfPig assembly (no PdfDocument.Open)");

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
