using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using PCB;

namespace AI.Assistant
{
    /// <summary>
    /// Transactional batch executor for design-modifying operations ("ECO engine").
    /// Edit modules register named ops; the engine validates the batch, runs it on
    /// Altium's main thread inside Pre/PostProcess + undo brackets, repaints the
    /// affected views and audits every op to the log. Supports dry-run validation:
    /// handlers receive args["__dry"]=true and must report without mutating.
    /// </summary>
    public static class EcoEngine
    {
        private static readonly Dictionary<string, Func<Dictionary<string, object>, ToolResult>> _ops =
            new Dictionary<string, Func<Dictionary<string, object>, ToolResult>>(StringComparer.OrdinalIgnoreCase);
        private static bool _defaultsRegistered;

        /// <summary>
        /// True while a batch is being applied. Individual op handlers must not open their
        /// own Pre/PostProcess + undo brackets in that case (the engine already opened them
        /// for the whole batch) - see <see cref="AltiumHelper.WithPcbEdit"/>. Serialized by
        /// the main thread: batches and tool calls all run there one at a time.
        /// </summary>
        internal static bool IsInsideBatch { get; private set; }

        /// <summary>Registers a named ECO op handler (string-returning, wrapped into a ToolResult).</summary>
        public static void RegisterOp(string name, Func<Dictionary<string, object>, string> handler)
        {
            if (string.IsNullOrEmpty(name) || handler == null) return;
            _ops[name] = (args) => ToolResult.From(handler(args));
        }

        /// <summary>Registers a named ECO op handler returning a structured <see cref="ToolResult"/>.</summary>
        public static void RegisterOpResult(string name, Func<Dictionary<string, object>, ToolResult> handler)
        {
            if (string.IsNullOrEmpty(name) || handler == null) return;
            _ops[name] = handler;
        }

        /// <summary>Names of all registered ops (for tool schemas and help output).</summary>
        public static List<string> OpNames()
        {
            EnsureDefaults();
            var names = new List<string>(_ops.Keys);
            names.Sort(StringComparer.OrdinalIgnoreCase);
            return names;
        }

        /// <summary>Registers the built-in ops implemented by the edit modules.</summary>
        private static void EnsureDefaults()
        {
            if (_defaultsRegistered) return;
            _defaultsRegistered = true;
            AltiumHelper.RegisterSchEditOps();
            AltiumHelper.RegisterPcbEditOps();
        }

        /// <summary>True when the op name is registered.</summary>
        public static bool HasOp(string name)
        {
            EnsureDefaults();
            return name != null && _ops.ContainsKey(name);
        }

        /// <summary>
        /// Executes a batch of ops. Each op is a dict with "op" plus its parameters.
        /// When dryRun is true every op is validated only (no mutation).
        /// Returns a JSON array of per-op results.
        /// </summary>
        public static string ApplyBatch(List<object> ops, bool dryRun, bool stopOnError)
        {
            EnsureDefaults();
            if (ops == null || ops.Count == 0)
                return DesignJson.Error("ops array is empty");
            if (ops.Count > 500)
                return DesignJson.Error("batch too large (max 500 ops)");

            var results = new JArray();
            var toRun = new List<Dictionary<string, object>>(ops.Count);
            for (int i = 0; i < ops.Count; i++)
            {
                Dictionary<string, object> od = AsDict(ops[i]);
                string opName = od == null ? null : DesignJson.Str(od, "op");
                if (od == null || string.IsNullOrEmpty(opName))
                {
                    results.Add(Fail(i, null, "op entry must be an object with an 'op' field"));
                    if (stopOnError) return Report(results, dryRun, true);
                    continue;
                }
                if (!_ops.ContainsKey(opName))
                {
                    results.Add(Fail(i, opName, "unknown op '" + opName + "'. Registered: " + string.Join(", ", OpNames())));
                    if (stopOnError) return Report(results, dryRun, true);
                    continue;
                }
                toRun.Add(od);
                results.Add(null);
            }

            bool aborted = false;
            if (dryRun)
            {
                for (int i = 0, k = 0; i < results.Count; i++)
                {
                    if (results[i] != null) continue;
                    var od = toRun[k++];
                    results[i] = RunOne(_ops[DesignJson.Str(od, "op")], od, true);
                }
                return Report(results, true, false);
            }

            IPCB_Board board = AltiumHelper.GetCurrentBoard();
            object pcbServer = null;
            try { pcbServer = AltiumHelper.GetPcbServerObject(); } catch (Exception ex) { Catch.Log(ex); }

            try { if (pcbServer != null) ((IPCB_ServerInterface)pcbServer).PreProcess(); } catch (Exception ex) { Catch.Log(ex); }
            try { if (board != null) board.NewUndo(); } catch (Exception ex) { Catch.Log(ex); }

            IsInsideBatch = true;
            try
            {
                for (int i = 0, k = 0; i < results.Count && !aborted; i++)
                {
                    if (results[i] != null) continue;
                    var od = toRun[k++];
                    var r = RunOne(_ops[DesignJson.Str(od, "op")], od, false);
                    results[i] = r;
                    if (stopOnError && r["status"].ToString() == "error") aborted = true;
                }
            }
            finally
            {
                IsInsideBatch = false;
            }

            try { if (board != null) board.EndUndo(); } catch (Exception ex) { Catch.Log(ex); }
            try { if (pcbServer != null) ((IPCB_ServerInterface)pcbServer).PostProcess(); } catch (Exception ex) { Catch.Log(ex); }
            if (board != null)
            {
                try { board.ViewManager_FullUpdate(); } catch (Exception ex) { Catch.Log(ex); }
                try { board.Update_PCBGraphicalView(false, true); } catch (Exception ex) { Catch.Log(ex); }
            }

            return Report(results, false, aborted);
        }

        private static JObject RunOne(Func<Dictionary<string, object>, ToolResult> handler, Dictionary<string, object> od, bool dry)
        {
            var args = new Dictionary<string, object>(od, StringComparer.OrdinalIgnoreCase);
            if (dry) args["__dry"] = true;
            string name = DesignJson.Str(od, "op");
            try
            {
                ToolResult r = handler(args);
                string text = r.ToString();
                bool isErr = r.IsError;
                ServerLog.Write("ECO", (dry ? "[dry] " : "") + name + " -> " + (text.Length > 300 ? text.Substring(0, 300) + "..." : text));
                return new JObject
                {
                    ["op"] = name,
                    ["status"] = isErr ? "error" : (dry ? "validated" : "ok"),
                    ["detail"] = text
                };
            }
            catch (Exception ex)
            {
                ServerLog.Write("ECO", name + " threw: " + ex.Message);
                return new JObject { ["op"] = name, ["status"] = "error", ["detail"] = "Error: " + ex.Message };
            }
        }

        private static JObject Fail(int index, string op, string why)
        {
            return new JObject { ["index"] = index, ["op"] = op ?? "", ["status"] = "error", ["detail"] = "Error: " + why };
        }

        private static string Report(JArray results, bool dryRun, bool aborted)
        {
            int ok = 0, err = 0;
            foreach (var t in results)
            {
                if (t == null) { err++; continue; }
                if (t["status"].ToString() == "error") err++; else ok++;
            }
            var root = new JObject
            {
                ["mode"] = dryRun ? "dry_run" : "applied",
                ["total"] = results.Count,
                ["succeeded"] = ok,
                ["failed"] = err,
                ["aborted"] = aborted,
                ["results"] = results
            };
            return root.ToString(Newtonsoft.Json.Formatting.None);
        }

        private static Dictionary<string, object> AsDict(object o)
        {
            if (o is Dictionary<string, object> d) return d;
            if (o is JObject jo) return JsonUtil.ToDictionary(jo);
            return null;
        }
    }
}
