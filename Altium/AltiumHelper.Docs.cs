using System;
using System.Collections.Generic;

namespace AI.Assistant
{
    /// <summary>
    /// Altium Designer documentation tools: offline knowledge base with TF-IDF search,
    /// page fetch (auto-caching), section crawling and RAG chunk retrieval.
    /// </summary>
    public static partial class AltiumHelper
    {
        /// <summary>
        /// Searches the offline Altium documentation cache (TF-IDF ranked). When nothing
        /// is cached, falls back to web results you can cache via docs_get_page.
        /// </summary>
        public static string DocsSearch(string query, int maxResults = 5)
        {
            if (string.IsNullOrWhiteSpace(query)) return "Error: query is required.";
            return AltiumDocs.Search(query, maxResults);
        }

        /// <summary>
        /// Downloads an altium.com/documentation article into the offline knowledge base
        /// (or returns the cached copy). Returns the article text.
        /// </summary>
        public static string DocsGetPage(string url)
        {
            return AltiumDocs.GetArticle(url);
        }

        /// <summary>
        /// RAG retrieval for documentation questions: returns the most relevant text
        /// chunks from the offline Altium docs cache with source URLs. Synthesize the
        /// answer from these chunks and cite the URLs.
        /// </summary>
        public static string DocsAsk(string question, int maxChunks = 6)
        {
            if (string.IsNullOrWhiteSpace(question)) return "Error: question is required.";
            return AltiumDocs.RetrieveChunks(question, maxChunks);
        }

        /// <summary>
        /// Crawls a documentation section page (e.g. https://www.altium.com/documentation/altium-designer/pcb)
        /// and caches up to maxPages linked articles into the offline knowledge base.
        /// </summary>
        public static string DocsCrawl(string sectionUrl, int maxPages = 20)
        {
            return AltiumDocs.Crawl(sectionUrl, maxPages);
        }

        /// <summary>Offline documentation cache status: article count and location.</summary>
        public static string DocsStatus()
        {
            int count = 0;
            try
            {
                var m = typeof(AltiumDocs).GetMethod("LoadIndex", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
                var index = m?.Invoke(null, null) as Dictionary<string, DocsIndexEntry>;
                count = index?.Count ?? 0;
            }
            catch (Exception ex) { Catch.Log(ex); }
            return "Docs cache: " + count + " articles in " + MCPSettings.DocsDir;
        }

        /// <summary>
        /// Docs cache maintenance: removes cached articles older than olderThanDays
        /// (negative = clear the whole cache, 0 = no-op). Returns removed/remaining counts.
        /// </summary>
        public static string DocsPrune(int olderThanDays = 30)
        {
            return AltiumDocs.Prune(olderThanDays);
        }
    }
}
