using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace AI.Assistant
{
    /// <summary>
    /// A single long-running operation exposed through the MCP Tasks extension
    /// (<c>io.modelcontextprotocol/tasks</c>, protocol revision 2026-07-28).
    /// The server creates a durable handle instead of blocking the tool call;
    /// clients poll with <c>tasks/get</c> until a terminal status is reached.
    /// </summary>
    public sealed class McpTask
    {
        public string Id { get; set; }
        public string ToolName { get; set; }

        /// <summary>working | input_required | completed | failed | cancelled</summary>
        public string Status { get; set; } = "working";

        public JObject Result { get; set; }
        public JObject Error { get; set; }
        public JObject InputRequests { get; set; }
        public long TtlMs { get; set; } = 3600000;
        public long PollIntervalMs { get; set; } = 1000;

        public DateTimeOffset CreatedUtc { get; set; } = DateTimeOffset.UtcNow;
        public DateTimeOffset UpdatedUtc { get; set; } = DateTimeOffset.UtcNow;
        public CancellationTokenSource Cts { get; } = new CancellationTokenSource();

        public bool IsTerminal => Status == "completed" || Status == "failed" || Status == "cancelled";

        /// <summary>Serializes the task state as the MCP <c>Task</c> object.</summary>
        public JObject ToJson()
        {
            var obj = new JObject
            {
                ["taskId"] = Id,
                ["status"] = Status,
                ["ttlMs"] = TtlMs,
                ["pollIntervalMs"] = PollIntervalMs,
                ["createdAt"] = CreatedUtc.ToString("o"),
                ["updatedAt"] = UpdatedUtc.ToString("o")
            };
            if (Result != null) obj["result"] = Result;
            if (Error != null) obj["error"] = Error;
            if (InputRequests != null) obj["inputRequests"] = InputRequests;
            return obj;
        }
    }

    /// <summary>
    /// Process-wide registry of MCP tasks. Tasks are created when a client that
    /// declared the Tasks extension calls a tool marked as long-running, and are
    /// polled via <c>tasks/get</c> / cancelled via <c>tasks/cancel</c>. Expired
    /// tasks (past their TTL) are pruned lazily.
    /// </summary>
    public static class McpTaskManager
    {
        private static readonly ConcurrentDictionary<string, McpTask> Tasks =
            new ConcurrentDictionary<string, McpTask>(StringComparer.Ordinal);

        /// <summary>
        /// Starts <paramref name="runner"/> on a background thread and returns the
        /// durable task handle. The runner yields the tool's CallToolResult JSON.
        /// </summary>
        public static McpTask Start(string toolName, Func<CancellationToken, Task<JObject>> runner, long ttlMs = 3600000)
        {
            Prune();
            var task = new McpTask { Id = Guid.NewGuid().ToString("N"), ToolName = toolName, TtlMs = ttlMs };
            Tasks[task.Id] = task;

            Task.Run(async () =>
            {
                try
                {
                    JObject result = await runner(task.Cts.Token).ConfigureAwait(false);
                    task.Result = result;
                    task.Status = "completed";
                }
                catch (OperationCanceledException)
                {
                    task.Status = "cancelled";
                }
                catch (Exception ex)
                {
                    Catch.Log("McpTask." + toolName, ex);
                    task.Error = new JObject { ["code"] = -32603, ["message"] = ex.Message };
                    task.Status = "failed";
                }
                finally
                {
                    task.UpdatedUtc = DateTimeOffset.UtcNow;
                }
            });

            ServerLog.Write("MCP", "task " + task.Id + " created for " + toolName);
            return task;
        }

        public static McpTask Get(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            Prune();
            return Tasks.TryGetValue(id, out McpTask task) ? task : null;
        }

        /// <summary>Cooperative cancellation; returns the (possibly still running) task.</summary>
        public static McpTask Cancel(string id)
        {
            McpTask task = Get(id);
            if (task == null) return null;
            try { task.Cts.Cancel(); }
            catch (Exception ex) { Catch.Log("McpTaskManager.Cancel", ex); }
            return task;
        }

        /// <summary>
        /// Applies client-provided input responses. This server never moves a task
        /// into <c>input_required</c> (approval happens before the task is created),
        /// so this acknowledges and ignores unknown keys per the extension spec.
        /// </summary>
        public static bool Update(string id, JObject inputResponses)
        {
            _ = inputResponses; // Accepted for protocol compatibility; there are no pending inputs.
            McpTask task = Get(id);
            if (task == null) return false;
            task.UpdatedUtc = DateTimeOffset.UtcNow;
            ServerLog.Write("MCP", "tasks/update for " + id + " (no outstanding input requests)");
            return true;
        }

        private static void Prune()
        {
            try
            {
                DateTimeOffset now = DateTimeOffset.UtcNow;
                foreach (var kvp in Tasks)
                {
                    McpTask t = kvp.Value;
                    if (t.IsTerminal && (now - t.UpdatedUtc).TotalMilliseconds > t.TtlMs)
                    {
                        Tasks.TryRemove(kvp.Key, out McpTask removed);
                    }
                }
            }
            catch (Exception ex) { Catch.Log("McpTaskManager.Prune", ex); }
        }
    }
}
