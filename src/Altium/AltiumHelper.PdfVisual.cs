using System;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AI.Assistant
{
    public static partial class AltiumHelper
    {
        /// <summary>Render a local or HTTP PDF page or crop. Region is JSON [x,y,width,height] in normalized top-left coordinates; empty means whole page. Returns an image path and dimensions.</summary>
        public static string PdfRenderPage(string path, int page, string region = null)
        {
            try
            {
                if (!EnsurePdfAvailable(path, out string localPath, out string error)) return error;
                path = localPath;
                if (!string.Equals(Path.GetExtension(path), ".pdf", StringComparison.OrdinalIgnoreCase)) return "Error: path must be a PDF.";
                if (new FileInfo(path).Length > ChatAttachment.MaxFileBytes) return "Error: PDF exceeds 10 MB.";
                double[] crop = { 0, 0, 1, 1 };
                if (!string.IsNullOrWhiteSpace(region))
                {
                    var values = JArray.Parse(region);
                    if (values.Count != 4) return "Error: region must contain [x,y,width,height].";
                    for (int i = 0; i < 4; i++) crop[i] = (double)values[i];
                }
                byte[] image = PdfPageRenderer.Render(path, page, crop[0], crop[1], crop[2], crop[3], 2200);
                string directory = Path.Combine(MCPSettings.DataDir, "attachments", "pdf-pages");
                Directory.CreateDirectory(directory);
                string output = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".png");
                File.WriteAllBytes(output, image);
                return JsonConvert.SerializeObject(new { imagePath = output,
                    page, region = crop,
                    totalPages = PdfPageRenderer.PageCount(path), note = "The image is sent to the agent for visual inspection." });
            }
            catch (Exception ex) { return "Error: PDF rendering failed: " + ex.GetBaseException().Message; }
        }
    }
}
