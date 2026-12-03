# Chat attachments

Use the paperclip beside the send button to select one or more files. Ctrl+V in the
input field attaches copied files, clipboard images or rich-text document selections
(as extracted plain text). Ordinary plain-text clipboard content pastes into the input.
Attachment cards show names and image previews; remove a card with its close button
before sending. A message can contain attachments without typed text.

Supported content:

- PNG, JPEG, BMP, GIF and TIFF images; WebP when the installed Windows image codec
  supports it. Images become PNG, using the first frame and a maximum 2048-pixel edge.
- Original PDF files, including pages with connection lines, tables, symbols, drawings
  and scanned images. Windows renders the first three pages as images; the agent can
  request later pages and enlarged regions using pdf_render_page. Supplemental text
  comes from the built-in parser. Visual analysis requires an image-capable model.
  The renderer does not perform OCR or extract exact vector paths.
- DOCX paragraph text, XLSX worksheet cell values/formulas with shared strings resolved,
  and PPTX slide text. Embedded pictures, charts, layout and macros are not processed.
- Common plain-text, Markdown, CSV/TSV, JSON/XML, HTML, YAML, logs and source files.
  UTF-8 and Unicode byte-order marks are supported; HTML is supplied as text, not executed.

Limits: 8 files per request, 10 MB per original or converted file, 40 megapixels per
source image, 60,000 extracted characters per document and 20 MB of expanded Office
XML. Truncated text is marked in the model input. Provider/model request limits can
be lower, and image/PDF analysis requires a model that supports that input type.
If the Windows PDF renderer is unavailable or fails, the original PDF is sent using
native PDF input instead; this requires provider support for PDF file content. The
failure is included in the model input and PDF graphics are not silently discarded.

Only selected/explicitly pasted files are read. Copies live under
My Documents/AltiumMCP/attachments, so deleting the original does not break history.
Session display metadata and agent history retain the attachment names and copied paths.
Images are encoded into OpenAI-compatible image_url blocks or Anthropic image blocks
when a request is sent. PDF page images are normally sent as image blocks. When page
rendering fails, the original PDF uses OpenAI-compatible file/file_data blocks or
Anthropic document/base64 blocks. Extracted document
text is included as supplemental text blocks. Attachment
contents are sent to the configured provider as part of the chat request.

For supported file types, errors appear beside the composer and rejected files are
not attached. Missing stored images/PDFs produce an explicit request error rather than
silently sending only the typed prompt. Unsuitable binary formats are rejected.

For wires/junctions, tables, dimensions, symbols and complete document inventories,
the agent loads pdf-visual-analysis. It requires page-level evidence, explicit ambiguous
connections, table structure and a coverage report. Visual model interpretation is
distinct from lossless vector extraction or verified reconstruction of an Altium netlist.
