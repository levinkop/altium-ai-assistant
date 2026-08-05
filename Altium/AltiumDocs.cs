using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AI.Assistant
{
    public class DocsIndexEntry
    {
        public string Url { get; set; }
        public string Title { get; set; }
        public string File { get; set; }
        public string Added { get; set; }
    }

    public static class AltiumDocs
    {
        private const string DocsDomain = "www.altium.com/documentation";
        private static readonly HttpClient _http = CreateHttpClient();

        private static readonly object _lock = new object();

        public static string IndexPath => Path.Combine(MCPSettings.DocsDir, "index.json");

        private static HttpClient CreateHttpClient()
        {
            var handler = new HttpClientHandler
            {
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
                AllowAutoRedirect = true
            };
            var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(60) };
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0 Safari/537.36");
            client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8");
            client.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", "en-US,en;q=0.9");
            return client;
        }

        public static string Search(string query, int maxResults)
        {
            int max = Math.Max(1, maxResults);
            var terms = Tokenize(query);
            var index = LoadIndex();

            // Document frequency for IDF weighting.
            var docFreq = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var bodies = new Dictionary<string, Tuple<string, string>>(StringComparer.Ordinal);
            foreach (var entry in index.Values)
            {
                string file = Path.Combine(MCPSettings.DocsDir, entry.File);
                if (!File.Exists(file)) continue;
                string body;
                try { body = ReadContent(file); } catch { continue; }
                if (string.IsNullOrEmpty(body)) continue;
                bodies[entry.Url] = Tuple.Create(entry.Title ?? Path.GetFileNameWithoutExtension(entry.File), body);

                foreach (var t in terms)
                    if (body.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0)
                        docFreq[t] = (docFreq.TryGetValue(t, out int c) ? c : 0) + 1;
            }

            var hits = new List<JObject>();
            foreach (var kvp in bodies)
            {
                DocsIndexEntry entry = index[kvp.Key];
                string title = kvp.Value.Item1;
                string body = kvp.Value.Item2;

                double score = 0;
                foreach (var t in terms)
                {
                    double idf = Math.Log(1.0 + (double)Math.Max(1, bodies.Count) / (1 + (docFreq.TryGetValue(t, out int df) ? df : 0)));
                    int tf = CountOccurrences(body, t);
                    if (tf > 0) score += (1 + Math.Log(tf)) * idf;
                    if (title.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0) score += 3 * idf;
                }
                if (query.Length > 2 && body.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0) score += 5;
                if (score <= 0) continue;

                hits.Add(new JObject
                {
                    ["url"] = entry.Url,
                    ["title"] = title,
                    ["cached"] = true,
                    ["added"] = entry.Added,
                    ["score"] = score,
                    ["snippet"] = MakeSnippet(body, terms)
                });
            }

            hits = hits.OrderByDescending(h => (double)h["score"]).ToList();
            var result = new JObject
            {
                ["total_cached_articles"] = index.Count,
                ["results"] = new JArray(hits.Take(max).Select(h => { h.Remove("score"); return h; }))
            };

            if (hits.Count == 0)
            {
                result["web_results"] = SearchWeb(query, max);
                result["note"] = "No matches in the offline Altium docs cache. The web_results are NOT cached yet - call get_altium_docs_page with the article url to download it into the offline knowledge base.";
            }

            return JsonConvert.SerializeObject(result, Formatting.Indented);
        }

        public static string GetArticle(string url)
        {
            if (string.IsNullOrWhiteSpace(url))
                return "Error: url is required";

            url = url.Trim();
            if (url.StartsWith("//")) url = "https:" + url;
            if (!url.StartsWith("https://www.altium.com") && !url.StartsWith("http://www.altium.com"))
                return "Error: only www.altium.com/documentation URLs are supported";

            string normalized = NormalizeUrl(url);
            var index = LoadIndex();
            if (index.TryGetValue(normalized, out DocsIndexEntry cached))
            {
                string cachedPath = Path.Combine(MCPSettings.DocsDir, cached.File);
                if (File.Exists(cachedPath))
                    return "SOURCE: CACHE\n" + File.ReadAllText(cachedPath);
            }

            try
            {
                string html = _http.GetStringAsync(normalized).GetAwaiter().GetResult();
                var article = ExtractText(html);
                if (string.IsNullOrWhiteSpace(article.Content))
                    return "Error: could not extract article content from " + normalized + " (the page may be blocked or require a browser).";

                string fileName = MakeSlug(article.Title, normalized) + ".txt";
                string filePath = Path.Combine(MCPSettings.DocsDir, fileName);
                string saved = "URL: " + normalized +
                               "\nTITLE: " + article.Title +
                               "\nDATE: " + DateTime.Now.ToString("yyyy-MM-dd") +
                               "\n===CONTENT===\n" + article.Content;
                File.WriteAllText(filePath, saved, Encoding.UTF8);

                index[normalized] = new DocsIndexEntry
                {
                    Url = normalized,
                    Title = article.Title,
                    File = fileName,
                    Added = DateTime.Now.ToString("yyyy-MM-dd HH:mm")
                };
                SaveIndex(index);

                return "SOURCE: WEB (now cached locally)\n" + saved;
            }
            catch (Exception ex)
            {
                return "Error: failed to fetch " + normalized + ": " + ex.Message;
            }
        }

        /// <summary>
        /// Removes cached articles from the offline knowledge base. olderThanDays &lt; 0
        /// removes every cached article; 0 removes nothing; otherwise only articles whose
        /// 'Added' date is older than that many days are deleted. Returns removed counts.
        /// </summary>
        public static string Prune(int olderThanDays)
        {
            var index = LoadIndex();
            if (index.Count == 0) return "Docs cache is empty.";

            var toRemove = new List<string>();
            foreach (var kvp in index)
            {
                if (olderThanDays < 0) { toRemove.Add(kvp.Key); continue; }
                if (!DateTime.TryParse(kvp.Value.Added, out DateTime added)) continue;
                if (added < DateTime.Now.AddDays(-olderThanDays)) toRemove.Add(kvp.Key);
            }

            foreach (string url in toRemove)
            {
                if (!index.TryGetValue(url, out DocsIndexEntry e)) continue;
                string file = Path.Combine(MCPSettings.DocsDir, e.File);
                try { if (File.Exists(file)) File.Delete(file); } catch (Exception ex) { Catch.Log(ex); }
                index.Remove(url);
            }
            SaveIndex(index);

            string scope = olderThanDays < 0 ? "all" : (olderThanDays == 0 ? "none (olderThanDays=0)" : "older than " + olderThanDays + " day(s)");
            return "Docs cache: removed " + toRemove.Count + " article(s) (" + scope + "); remaining " + index.Count + " in " + MCPSettings.DocsDir + ".";
        }

        private static Dictionary<string, DocsIndexEntry> LoadIndex()
        {
            lock (_lock)
            {
                try
                {
                    if (File.Exists(IndexPath))
                        return JsonConvert.DeserializeObject<Dictionary<string, DocsIndexEntry>>(File.ReadAllText(IndexPath))
                               ?? new Dictionary<string, DocsIndexEntry>();
                }
                catch (Exception ex) { Catch.Log(ex); }
                return new Dictionary<string, DocsIndexEntry>();
            }
        }

        private static void SaveIndex(Dictionary<string, DocsIndexEntry> index)
        {
            lock (_lock)
            {
                try { File.WriteAllText(IndexPath, JsonConvert.SerializeObject(index, Formatting.Indented)); } catch (Exception ex) { Catch.Log(ex); }
            }
        }

        private static string ReadContent(string file)
        {
            string text = File.ReadAllText(file);
            int marker = text.IndexOf("===CONTENT===\n", StringComparison.Ordinal);
            return marker >= 0 ? text.Substring(marker + 13) : text;
        }

        private static int CountOccurrences(string text, string term)
        {
            int count = 0, idx = 0;
            while ((idx = text.IndexOf(term, idx, StringComparison.OrdinalIgnoreCase)) >= 0)
            {
                count++;
                idx += term.Length;
                if (count > 1000) break;
            }
            return count;
        }

        /// <summary>
        /// Splits cached articles into ~1200-char chunks and returns the chunks most
        /// relevant to the query (TF-IDF over chunks) with source URLs. This is the
        /// retrieval step of docs RAG: feed the returned chunks to the LLM as context.
        /// </summary>
        public static string RetrieveChunks(string query, int maxChunks)
        {
            int max = Math.Max(1, maxChunks);
            var terms = Tokenize(query);
            var index = LoadIndex();
            var chunks = new List<JObject>();

            foreach (var entry in index.Values)
            {
                string file = Path.Combine(MCPSettings.DocsDir, entry.File);
                if (!File.Exists(file)) continue;
                string body;
                try { body = ReadContent(file); } catch { continue; }
                if (string.IsNullOrEmpty(body)) continue;

                for (int start = 0; start < body.Length; start += 1000)
                {
                    int len = Math.Min(1200, body.Length - start);
                    string chunk = body.Substring(start, len);
                    double score = 0;
                    foreach (var t in terms)
                    {
                        int tf = CountOccurrences(chunk, t);
                        if (tf > 0) score += 1 + Math.Log(tf);
                    }
                    if (score <= 0) continue;
                    chunks.Add(new JObject
                    {
                        ["url"] = entry.Url,
                        ["title"] = entry.Title ?? "",
                        ["score"] = score,
                        ["text"] = chunk
                    });
                }
            }

            var top = chunks.OrderByDescending(c => (double)c["score"]).Take(max).ToList();
            foreach (var c in top) c.Remove("score");
            var result = new JObject
            {
                ["query"] = query,
                ["chunks"] = new JArray(top),
                ["note"] = top.Count == 0
                    ? "No relevant chunks in the offline cache. Use docs_get_page / docs_crawl to add articles first."
                    : "Use these chunks as the authoritative context for the answer; cite the url values."
            };
            return result.ToString(Formatting.Indented);
        }

        /// <summary>
        /// Downloads a documentation section page, extracts altium.com/documentation
        /// links from it and fetches up to maxPages of them into the offline cache.
        /// </summary>
        public static string Crawl(string sectionUrl, int maxPages)
        {
            if (string.IsNullOrWhiteSpace(sectionUrl))
                return "Error: sectionUrl is required";
            if (maxPages <= 0) maxPages = 20;
            if (maxPages > 100) maxPages = 100;

            string normalized = NormalizeUrl(sectionUrl.StartsWith("http") ? sectionUrl : "https://" + sectionUrl);
            string html;
            try { html = _http.GetStringAsync(normalized).GetAwaiter().GetResult(); }
            catch (Exception ex) { return "Error: failed to fetch " + normalized + ": " + ex.Message; }

            var links = new List<string>();
            foreach (Match m in Regex.Matches(html, @"href=""(?<u>https://www\.altium\.com/documentation/[^""#?]+)""", RegexOptions.IgnoreCase))
            {
                string u = NormalizeUrl(m.Groups["u"].Value);
                if (!links.Contains(u)) links.Add(u);
            }
            foreach (Match m in Regex.Matches(html, @"href=""(?<u>/documentation/[^""#?]+)""", RegexOptions.IgnoreCase))
            {
                string u = NormalizeUrl("https://www.altium.com" + m.Groups["u"].Value);
                if (!links.Contains(u)) links.Add(u);
            }

            int fetched = 0, failed = 0;
            var fetchedUrls = new List<string>();
            foreach (string u in links)
            {
                if (fetched >= maxPages) break;
                string r = GetArticle(u);
                if (ToolResult.From(r).IsError) failed++;
                else { fetched++; fetchedUrls.Add(u); }
            }

            var index = LoadIndex();
            return "Crawled " + normalized + ": found " + links.Count + " documentation links, cached "
                + fetched + " pages (" + failed + " failed). Total cached articles: " + index.Count + ".";
        }

        private static string[] Tokenize(string query)
        {
            if (string.IsNullOrWhiteSpace(query)) return new string[0];
            return Regex.Replace(query.ToLowerInvariant(), @"[^\w\- ]+", " ")
                .Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)
                .Where(t => t.Length > 1)
                .Distinct()
                .ToArray();
        }

        private static string MakeSnippet(string body, string[] terms)
        {
            if (string.IsNullOrEmpty(body)) return "";
            string[] lines = body.Split('\n');
            foreach (var line in lines)
            {
                foreach (var t in terms)
                {
                    int idx = line.IndexOf(t, StringComparison.OrdinalIgnoreCase);
                    if (idx >= 0)
                    {
                        int start = Math.Max(0, idx - 80);
                        string s = line.Substring(start, Math.Min(300, line.Length - start)).Trim();
                        return (start > 0 ? "..." : "") + s + (start + 300 < line.Length ? "..." : "");
                    }
                }
            }
            string first = lines.Length > 0 ? lines[0].Trim() : "";
            return first.Length > 200 ? first.Substring(0, 200) + "..." : first;
        }

        private static JArray SearchWeb(string query, int maxResults)
        {
            var results = new JArray();
            try
            {
                string url = "https://html.duckduckgo.com/html/?q=" +
                             Uri.EscapeDataString("site:altium.com/documentation " + query);
                string html = _http.GetStringAsync(url).GetAwaiter().GetResult();
                var matches = Regex.Matches(html,
                    @"class=""result__a""[^>]*href=""(?<href>[^""]+)""[^>]*>(?<title>.*?)</a>",
                    RegexOptions.Singleline | RegexOptions.IgnoreCase);

                int count = 0;
                foreach (Match m in matches)
                {
                    if (count >= maxResults) break;
                    string href = DecodeDdgUrl(WebUtility.HtmlDecode(m.Groups["href"].Value));
                    if (string.IsNullOrEmpty(href) || href.IndexOf("/documentation/", StringComparison.Ordinal) < 0)
                        continue;
                    string title = Regex.Replace(WebUtility.HtmlDecode(m.Groups["title"].Value), "<[^>]+>", "").Trim();
                    if (string.IsNullOrEmpty(title)) continue;
                    results.Add(new JObject
                    {
                        ["url"] = NormalizeUrl(href),
                        ["title"] = title,
                        ["cached"] = false
                    });
                    count++;
                }
            }
            catch (Exception ex) { Catch.Log(ex); }
            return results;
        }

        private static string DecodeDdgUrl(string href)
        {
            var m = Regex.Match(href, @"uddg=([^&]+)");
            if (m.Success)
            {
                try { return WebUtility.UrlDecode(m.Groups[1].Value); } catch (Exception ex) { Catch.Log(ex); }
            }
            return href;
        }

        private static string NormalizeUrl(string url)
        {
            url = url.Trim().TrimEnd('/');
            int hash = url.IndexOf('#');
            if (hash >= 0) url = url.Substring(0, hash);
            return url.ToLowerInvariant();
        }

        private static string MakeSlug(string title, string url)
        {
            var uri = new Uri(url);
            string[] segs = uri.AbsolutePath.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries)
                .Skip(1)
                .Select(s => Regex.Replace(s, @"[^a-zA-Z0-9\-_]+", "-").Trim('-'))
                .Where(s => s.Length > 0)
                .ToArray();
            string slug = string.Join("-", segs.Skip(Math.Max(0, segs.Length - 3)));
            if (string.IsNullOrEmpty(slug))
            {
                slug = Regex.Replace(title ?? "", @"[^a-zA-Z0-9\-_ ]+", "").Trim().Replace(' ', '-');
            }
            if (string.IsNullOrEmpty(slug)) slug = "article";
            if (slug.Length > 90) slug = slug.Substring(0, 90).TrimEnd('-');
            return slug;
        }

        private static ExtractedArticle ExtractText(string html)
        {
            string title = null;
            var mTitle = Regex.Match(html, @"<title[^>]*>(.*?)</title>", RegexOptions.Singleline | RegexOptions.IgnoreCase);
            if (mTitle.Success)
            {
                title = CleanWhitespace(WebUtility.HtmlDecode(mTitle.Groups[1].Value)).Trim();
                title = Regex.Replace(title, @"\s*[-|]\s*(Altium.*|Electronic Design Software.*)$", "").Trim();
            }

            string body = html;
            var mMain = Regex.Match(html, @"<main[^>]*>.*?</main>", RegexOptions.Singleline | RegexOptions.IgnoreCase);
            if (mMain.Success)
            {
                body = mMain.Value;
            }
            else
            {
                var mArt = Regex.Match(html, @"<article[^>]*>.*?</article>", RegexOptions.Singleline | RegexOptions.IgnoreCase);
                if (mArt.Success) body = mArt.Value;
            }

            body = Regex.Replace(body, @"<script.*?</script>", " ", RegexOptions.Singleline | RegexOptions.IgnoreCase);
            body = Regex.Replace(body, @"<style.*?</style>", " ", RegexOptions.Singleline | RegexOptions.IgnoreCase);
            body = Regex.Replace(body, @"<!--.*?-->", " ", RegexOptions.Singleline);
            body = Regex.Replace(body, @"<(nav|header|footer|aside|form)[^>]*>.*?</\1>", " ", RegexOptions.Singleline | RegexOptions.IgnoreCase);

            body = Regex.Replace(body, @"<(p|div|li|tr|h1|h2|h3|h4|h5|h6|section|table|pre|blockquote|ul|ol|br)[^>]*>", "\n", RegexOptions.IgnoreCase);
            body = Regex.Replace(body, @"</(p|div|li|tr|h1|h2|h3|h4|h5|h6|section|table|pre|blockquote|ul|ol)>", "\n", RegexOptions.IgnoreCase);
            body = Regex.Replace(body, @"<[^>]+>", " ");
            body = WebUtility.HtmlDecode(body);
            body = CleanWhitespace(body).Trim();

            return new ExtractedArticle { Title = title, Content = string.IsNullOrWhiteSpace(body) ? null : body };
        }

        private static string CleanWhitespace(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            text = text.Replace('\t', ' ').Replace('\r', ' ');
            text = Regex.Replace(text, @"[ \t]+", " ");
            text = Regex.Replace(text, @" ?\n ?", "\n");
            text = Regex.Replace(text, @"\n{3,}", "\n\n");
            return text;
        }

        private class ExtractedArticle
        {
            public string Title { get; set; }
            public string Content { get; set; }
        }
    }
}
