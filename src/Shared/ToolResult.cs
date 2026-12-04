using System;

namespace AI.Assistant
{
    /// <summary>
    /// Structured outcome of a tool / ECO-op execution. Replaces the informal
    /// "Error: ..." string convention as the control-flow contract between tool
    /// handlers, the MCP layer, the ECO engine and the agent loop.
    /// Success carries the text payload; failure carries the error text.
    /// </summary>
    public readonly struct ToolResult
    {
        public bool Ok { get; }
        public string Text { get; }
        public string Error { get; }
        public bool IsError => !Ok;

        private ToolResult(bool ok, string text, string error)
        {
            Ok = ok;
            Text = text ?? "";
            Error = error ?? "";
        }

        public static ToolResult Success(string text)
        {
            return new ToolResult(true, text, null);
        }

        public static ToolResult Failure(string error)
        {
            return new ToolResult(false, null, error ?? "unknown error");
        }

        /// <summary>
        /// Interprets a legacy string result. Only known failure prefixes are treated
        /// as errors (e.g. "Error: ...", "Error creating/saving/executing ...",
        /// "SDK call failed..."); a plain "Error budget: 3%" or a net named "Error_..."
        /// is legitimate data and stays a success. This is the single choke point that
        /// converts old string conventions.
        /// </summary>
        public static ToolResult From(string legacyText)
        {
            if (legacyText != null)
            {
                string t = legacyText.TrimStart();
                if (t.StartsWith("Error:", StringComparison.OrdinalIgnoreCase) ||
                    t.Equals("Error", StringComparison.OrdinalIgnoreCase) ||
                    t.StartsWith("Error creating ", StringComparison.OrdinalIgnoreCase) ||
                    t.StartsWith("Error saving ", StringComparison.OrdinalIgnoreCase) ||
                    t.StartsWith("Error executing ", StringComparison.OrdinalIgnoreCase) ||
                    t.StartsWith("SDK call failed", StringComparison.OrdinalIgnoreCase) ||
                    t.StartsWith("sdk_invoke requires", StringComparison.OrdinalIgnoreCase))
                    return Failure(legacyText);
            }
            return Success(legacyText);
        }

        /// <summary>Text sent back to the caller / LLM: payload on success, error on failure.</summary>
        public override string ToString()
        {
            return Ok ? Text : Error;
        }
    }
}
