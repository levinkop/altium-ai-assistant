using System;
using AI.Assistant;

internal static class Program
{
    private static int Main()
    {
        try
        {
            foreach (string text in new[] { "Error", "  error: failed", "Error creating board",
                "Error saving file", "Error executing command", "SDK call failed: unavailable",
                "sdk_invoke requires a method" })
            {
                ToolResult result = ToolResult.From(text);
                Check(result.IsError && result.Error == text && result.ToString() == text,
                    "Expected an error: " + text);
            }

            foreach (string text in new[] { "Error budget: 3%", "Error_net", "No errors", "" })
            {
                ToolResult result = ToolResult.From(text);
                Check(result.Ok && result.Text == text && result.ToString() == text,
                    "Expected successful data: " + text);
            }

            Check(ToolResult.From(null).Ok && ToolResult.From(null).Text == "", "Null input should be empty success.");
            Check(ToolResult.Failure(null).Error == "unknown error", "Null error should have a fallback.");
            Check(ToolResult.Success(null).ToString() == "", "Null success should have an empty payload.");
            Console.WriteLine("ToolResult tests passed.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
