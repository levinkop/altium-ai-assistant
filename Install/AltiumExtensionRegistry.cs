using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace AI.Assistant.Setup
{
    /// <summary>Edits only the AI Assistant entry without reserializing Altium's XML document.</summary>
    public static class AltiumExtensionRegistry
    {
        private const string ExtensionId = "F1E2D3C4-B5A6-7890-ABCD-EF1234567890";

        private sealed class Source
        {
            internal byte[] Bytes;
            internal Encoding Encoding;
            internal int Bom;
            internal string Text;
            internal XDocument Document;
        }

        private static Source Read(byte[] bytes)
        {
            Encoding detected;
            using (var stream = new MemoryStream(bytes))
            using (var reader = new XmlTextReader(stream) { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null })
            {
                if (!reader.Read()) throw new InvalidDataException("Empty Altium extension registry.");
                detected = reader.Encoding;
            }
            var encoding = Encoding.GetEncoding(detected.CodePage, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
            if (!encoding.IsSingleByte && !new[] { 65001, 1200, 1201, 12000, 12001 }.Contains(encoding.CodePage))
                throw new InvalidDataException("Cannot safely edit this XML encoding without changing existing bytes.");
            byte[] preamble = detected.GetPreamble();
            int bom = preamble.Length > 0 && bytes.Take(preamble.Length).SequenceEqual(preamble) ? preamble.Length : 0;
            string text = encoding.GetString(bytes, bom, bytes.Length - bom);
            if (!encoding.GetBytes(text).SequenceEqual(bytes.Skip(bom)))
                throw new InvalidDataException("Cannot preserve the original XML encoding.");
            XDocument document;
            using (var reader = XmlReader.Create(new StringReader(text), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
                document = XDocument.Load(reader, LoadOptions.PreserveWhitespace | LoadOptions.SetLineInfo);
            if (document.Root == null || document.Root.Name != "Extensions")
                throw new InvalidDataException("Unexpected Altium extension registry structure.");
            if (document.Root.Elements("Item").Count(e => (string)e.Attribute("HRID") == "AI Assistant") > 1)
                throw new InvalidDataException("Duplicate AI Assistant entries in the Altium extension registry.");
            return new Source { Bytes = bytes, Encoding = encoding, Bom = bom, Text = text, Document = document };
        }

        /// <summary>Validates XML and verifies lossless decoding without changing the file.</summary>
        public static void Validate(string path) { Read(File.ReadAllBytes(path)); }

        private static int ElementStart(string text, XElement element)
        {
            var info = (IXmlLineInfo)element;
            int position = 0;
            for (int line = 1; line < info.LineNumber; line++)
            {
                while (position < text.Length && text[position] != '\r' && text[position] != '\n') position++;
                if (position < text.Length && text[position++] == '\r' && position < text.Length && text[position] == '\n') position++;
            }
            // LINQ line information points at the element name, immediately after '<'.
            position += info.LinePosition - 2;
            if (position < 0 || text[position] != '<') throw new InvalidDataException("Cannot locate XML element safely.");
            return position;
        }

        private static int TagEnd(string text, int start)
        {
            char quote = '\0';
            for (int i = start + 1; i < text.Length; i++)
            {
                char c = text[i];
                if (quote != '\0') { if (c == quote) quote = '\0'; }
                else if (c == '\'' || c == '"') quote = c;
                else if (c == '>') return i + 1;
            }
            throw new InvalidDataException("Unterminated XML tag.");
        }

        private static int ElementEnd(string text, int start, out int closingStart)
        {
            int depth = 0;
            for (int p = start; p < text.Length;)
            {
                p = text.IndexOf('<', p);
                if (p < 0) break;
                string terminator = null;
                if (text.IndexOf("<!--", p, StringComparison.Ordinal) == p) terminator = "-->";
                else if (text.IndexOf("<![CDATA[", p, StringComparison.Ordinal) == p) terminator = "]]>";
                else if (text.IndexOf("<?", p, StringComparison.Ordinal) == p) terminator = "?>";
                if (terminator != null)
                {
                    int end = text.IndexOf(terminator, p + 2, StringComparison.Ordinal);
                    if (end < 0) throw new InvalidDataException("Unterminated XML node.");
                    p = end + terminator.Length;
                    continue;
                }
                int next = TagEnd(text, p);
                if (text[p + 1] == '/') depth--;
                else if (text[next - 2] != '/') depth++;
                if (depth == 0) { closingStart = p; return next; }
                p = next;
            }
            throw new InvalidDataException("Cannot locate XML element boundary.");
        }

        /// <summary>Updates the owned entry; preserves encoding, BOM and all bytes outside that entry.</summary>
        public static void Update(string path, string destination, string version, bool remove)
        {
            var source = Read(File.ReadAllBytes(path));
            var root = source.Document.Root;
            var item = root.Elements("Item").SingleOrDefault(e => (string)e.Attribute("HRID") == "AI Assistant");
            if (remove && (item == null || !string.Equals((string)item.Element("Path"), destination, StringComparison.OrdinalIgnoreCase))) return;
            int start, end, closing;
            string replacement;
            if (item != null)
            {
                start = ElementStart(source.Text, item);
                end = ElementEnd(source.Text, start, out closing);
                replacement = remove ? "" : CreateItem(new XElement(item), destination, version).ToString(SaveOptions.DisableFormatting);
            }
            else
            {
                int rootStart = ElementStart(source.Text, root);
                int rootEnd = ElementEnd(source.Text, rootStart, out closing);
                replacement = CreateItem(new XElement("Item", new XAttribute("HRID", "AI Assistant")), destination, version).ToString(SaveOptions.DisableFormatting);
                if (source.Text[rootEnd - 2] == '/')
                {
                    start = rootEnd - 2; end = rootEnd;
                    replacement = ">" + replacement + "</Extensions>";
                }
                else { start = closing; end = closing; }
            }
            // Encode only the replacement; existing bytes are copied, never serialized.
            byte[] fragment = source.Encoding.GetBytes(replacement);
            int byteStart = source.Bom + source.Encoding.GetByteCount(source.Text.Substring(0, start));
            int byteEnd = source.Bom + source.Encoding.GetByteCount(source.Text.Substring(0, end));
            byte[] candidate = source.Bytes.Take(byteStart).Concat(fragment).Concat(source.Bytes.Skip(byteEnd)).ToArray();
            var verified = Read(candidate);
            if (verified.Encoding.CodePage != source.Encoding.CodePage || verified.Bom != source.Bom)
                throw new InvalidDataException("XML encoding or BOM changed.");
            var expected = new XElement(root);
            var previous = expected.Elements("Item").SingleOrDefault(e => (string)e.Attribute("HRID") == "AI Assistant");
            if (previous != null) previous.Remove();
            var actual = new XElement(verified.Document.Root);
            var updated = actual.Elements("Item").SingleOrDefault(e => (string)e.Attribute("HRID") == "AI Assistant");
            if (remove ? updated != null : updated == null || (string)updated.Element("Path") != destination || (string)updated.Element("Version") != version)
                throw new InvalidDataException("AI Assistant entry validation failed.");
            if (updated != null) updated.Remove();
            // Removing an element can leave adjacent text nodes; parsing merges them.
            expected = XElement.Parse(expected.ToString(SaveOptions.DisableFormatting), LoadOptions.PreserveWhitespace);
            actual = XElement.Parse(actual.ToString(SaveOptions.DisableFormatting), LoadOptions.PreserveWhitespace);
            if (!expected.Nodes().Any()) expected.Value = "";
            if (!actual.Nodes().Any()) actual.Value = "";
            if (!XNode.DeepEquals(expected, actual)) throw new InvalidDataException("Unrelated XML content changed.");
            if (candidate.SequenceEqual(source.Bytes)) return;
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            string backup = path + ".ai-assistant." + DateTime.UtcNow.ToString("yyyyMMddHHmmssfff", CultureInfo.InvariantCulture) + "." + Guid.NewGuid().ToString("N") + ".bak";
            try
            {
                using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                { output.Write(candidate, 0, candidate.Length); output.Flush(true); }
                Read(File.ReadAllBytes(temporary));
                if (!File.ReadAllBytes(path).SequenceEqual(source.Bytes)) throw new IOException("Altium extension registry changed during installation; retry with Altium closed.");
                // Atomic replacement retains a byte-for-byte recovery copy beside the original.
                File.Replace(temporary, path, backup);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }

        private static XElement CreateItem(XElement item, string destination, string version)
        {
            item.SetAttributeValue("Guid", ExtensionId);
            var values = new Dictionary<string, string> {
                { "Path", destination }, { "Status", "0" }, { "CreatedBy", "AI Assistant" },
                { "CategoryGuid", "793A1F67-0B22-4E01-A5DE-3176A1E8C60D" }, { "Title", "AI Assistant" },
                { "ShortDescription", "AI assistant and MCP server for Altium Designer" },
                { "Version", version }, { "VersionGuid", ExtensionId },
                { "ReleasedDate", DateTime.Now.ToOADate().ToString("R", CultureInfo.InvariantCulture) },
                { "DateInstalled", DateTime.Now.ToOADate().ToString("R", CultureInfo.InvariantCulture) }
            };
            foreach (var value in values) item.SetElementValue(value.Key, value.Value);
            foreach (string name in new[] { "VaultGuid", "CategoryName", "ReadMe", "Help", "Requirements", "LongDescription", "SmallImage", "LargeImage", "ReleaseNotes" })
                if (item.Element(name) == null) item.Add(new XElement(name));
            if (item.Element("PlatformVersions") == null)
                item.Add(new XElement("PlatformVersions", new XElement("DXP", new XAttribute("BuildNumber", "1.0.4.0")),
                    new XElement("EDP", new XAttribute("BuildNumber", "10.0.4.0")), new XElement("MaxDXP", new XAttribute("BuildNumber", "0.0.0.0")),
                    new XElement("MaxEDP", new XAttribute("BuildNumber", "0.0.0.0"))));
            return item;
        }
    }
}
