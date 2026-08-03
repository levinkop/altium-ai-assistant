using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AI.Assistant
{
    /// <summary>
    /// Shared helpers for building tool results: JSON serialization, error strings
    /// and offset-cursor paging for large lists.
    /// </summary>
    internal static class DesignJson
    {
        /// <summary>Serializes any result object to compact JSON.</summary>
        public static string ToJson(object value)
        {
            try { return JsonConvert.SerializeObject(value, Formatting.None); }
            catch (Exception ex) { return "{\"error\":\"serialization failed: " + ex.Message + "\"}"; }
        }

        /// <summary>Standard error result for tool handlers.</summary>
        public static string Error(string message)
        {
            return "Error: " + (message ?? "unknown");
        }

        /// <summary>Converts a JToken/Newtonsoft value into plain CLR types.</summary>
        public static object Plain(object value)
        {
            if (value is JToken jt) return JsonUtil.ConvertToken(jt);
            return value;
        }

        public static string Str(Dictionary<string, object> d, string key, string def = null)
        {
            if (d == null || !d.ContainsKey(key) || d[key] == null) return def;
            return Convert.ToString(Plain(d[key]), System.Globalization.CultureInfo.InvariantCulture);
        }

        public static double Num(Dictionary<string, object> d, string key, double def = 0)
        {
            if (d == null || !d.ContainsKey(key) || d[key] == null) return def;
            try { return Convert.ToDouble(Plain(d[key]), System.Globalization.CultureInfo.InvariantCulture); }
            catch { return def; }
        }

        public static int Int(Dictionary<string, object> d, string key, int def = 0)
        {
            if (d == null || !d.ContainsKey(key) || d[key] == null) return def;
            try { return Convert.ToInt32(Plain(d[key]), System.Globalization.CultureInfo.InvariantCulture); }
            catch { return def; }
        }

        public static bool Bool(Dictionary<string, object> d, string key, bool def = false)
        {
            if (d == null || !d.ContainsKey(key) || d[key] == null) return def;
            object v = Plain(d[key]);
            if (v is bool b) return b;
            bool parsed;
            return bool.TryParse(v.ToString(), out parsed) ? parsed : def;
        }

        public static List<object> List(Dictionary<string, object> d, string key)
        {
            if (d == null || !d.ContainsKey(key) || d[key] == null) return null;
            object v = Plain(d[key]);
            if (v is List<object> l) return l;
            if (v is JArray ja) return ja.ToObject<List<object>>();
            if (v is System.Collections.IEnumerable en && !(v is string))
            {
                var r = new List<object>();
                foreach (object o in en) r.Add(Plain(o));
                return r;
            }
            return null;
        }

        public static Dictionary<string, object> Dict(Dictionary<string, object> d, string key)
        {
            if (d == null || !d.ContainsKey(key) || d[key] == null) return null;
            object v = Plain(d[key]);
            if (v is Dictionary<string, object> dd) return dd;
            if (v is JObject jo) return jo.ToObject<Dictionary<string, object>>();
            return null;
        }
    }

    /// <summary>Offset-cursor paging for list tools.</summary>
    internal static class Paging
    {
        /// <summary>Default page size when the caller passes none; 0 means "no paging".</summary>
        public const int DefaultPageSize = 200;
        public const int MaxPageSize = 1000;

        public static int Offset(Dictionary<string, object> args)
        {
            string c = DesignJson.Str(args, "cursor");
            if (string.IsNullOrEmpty(c)) return 0;
            int n;
            return int.TryParse(c, out n) && n > 0 ? n : 0;
        }

        public static int PageSize(Dictionary<string, object> args)
        {
            int n = DesignJson.Int(args, "page_size", DefaultPageSize);
            if (n <= 0) return DefaultPageSize;
            return Math.Min(n, MaxPageSize);
        }

        /// <summary>
        /// Wraps a full item list into a page envelope: { items, offset, count, total, next_cursor }.
        /// next_cursor is null when the page is the last one.
        /// </summary>
        public static Dictionary<string, object> Wrap(IList<Dictionary<string, object>> all, Dictionary<string, object> args)
        {
            int offset = Offset(args);
            int size = PageSize(args);
            var page = new List<Dictionary<string, object>>();
            for (int i = offset; i < all.Count && page.Count < size; i++)
                page.Add(all[i]);
            int next = offset + page.Count;
            return new Dictionary<string, object>
            {
                ["items"] = page,
                ["offset"] = offset,
                ["count"] = page.Count,
                ["total"] = all.Count,
                ["next_cursor"] = next < all.Count ? next.ToString() : null
            };
        }
    }
}
