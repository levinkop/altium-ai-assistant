using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace AI.Assistant
{
    /// <summary>
    /// One-call datasheet-to-symbol pipeline: parse a PDF datasheet's pin table, add the
    /// symbol to a schematic library, generate (and link) a footprint in a PCB library.
    /// </summary>
    public static partial class AltiumHelper
    {
        /// <summary>
        /// Creates a symbol from a datasheet PDF: extracts the pin table (datasheet_pin_parse
        /// logic), adds the symbol to <paramref name="schLibrary"/> (empty = the currently
        /// open library), optionally generates a footprint for <paramref name="package"/>
        /// in <paramref name="pcbLibrary"/> and links it into the symbol.
        /// Example: {"urlOrPath":"C:\\Docs\\myic.pdf","symbolName":"STM32F103",
        /// "schLibrary":"C:\\Libs\\My.SchLib","designator":"U1","comment":"STM32F103C8T6",
        /// "pcbLibrary":"C:\\Libs\\My.PcbLib","footprintName":"LQFP48","package":"LQFP48"}.
        /// </summary>
        public static string CreateSymbolFromDatasheet(
            string urlOrPath, string symbolName,
            string schLibrary = "", string designator = "", string comment = "",
            string pcbLibrary = "", string footprintName = "", string package = "",
            string packageParamsJson = null)
        {
            if (string.IsNullOrWhiteSpace(symbolName)) return "Error: symbolName is required.";
            if (string.IsNullOrWhiteSpace(urlOrPath)) return "Error: urlOrPath is required.";

            string path;
            string err;
            if (!EnsurePdfAvailable(urlOrPath, out path, out err)) return err;

            var pageTexts = PdfExtractPages(path, out string pdfErr);
            if (pageTexts == null) return pdfErr;

            var rows = ExtractPinRows(pageTexts, 8);
            if (rows.Count == 0)
                return "Error: could not extract any pin rows from " + Path.GetFileName(path)
                    + ". Run datasheet_fetch to inspect the document, then add the symbol manually with sch_lib_add_symbol.";

            var pinsJson = Newtonsoft.Json.JsonConvert.SerializeObject(rows.Select(r => new Dictionary<string, object>
            {
                ["designator"] = r["designator"],
                ["name"] = r["name"],
                ["electrical"] = r["electrical"],
                ["side"] = "left"
            }).ToList());

            string fpName = string.IsNullOrWhiteSpace(footprintName) ? package : footprintName;
            var report = new StringBuilder();

            if (!string.IsNullOrWhiteSpace(package) && !string.IsNullOrWhiteSpace(pcbLibrary))
            {
                string fpResult = (string)MainThreadDispatcher.InvokeOrThrow(() =>
                    PcbLibGenerateFootprint(pcbLibrary, string.IsNullOrWhiteSpace(fpName) ? package : fpName, package, packageParamsJson));
                report.AppendLine("Footprint: " + fpResult);
            }
            else if (!string.IsNullOrWhiteSpace(package))
            {
                report.AppendLine("Footprint: skipped - package '" + package + "' given but pcbLibrary is empty. Pass a .PcbLib path to generate the footprint.");
            }

            string symResult = (string)MainThreadDispatcher.InvokeOrThrow(() =>
                SchLibAddSymbol(schLibrary, symbolName, pinsJson,
                    "Symbol auto-generated from datasheet " + Path.GetFileName(path),
                    designator, comment, fpName, pcbLibrary, true));

            report.AppendLine("Symbol: " + symResult);
            report.AppendLine("Pins: " + rows.Count + " extracted from " + Path.GetFileName(path) + ".");
            report.AppendLine("Note: verify pin names/electrical types in the library editor; adjust with sch_lib_apply_pin_data.");

            return report.ToString().TrimEnd();
        }
    }
}
