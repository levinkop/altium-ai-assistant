# Research

description: Investigate a question against high-trust primary sources and capture cited findings. Use when the user wants a part, datasheet, specification, or Altium capability researched or verified.

## When to use
The user asks a research question: "is this part right for my design?", "what does this
signal need?", "how is impedance defined here?", "which Altium feature does this?" — or
asks you to find and verify facts from datasheets and official documentation.

## Steps
1. State the question. If it is about a component, name the exact MPN first.
2. Go to primary sources, not secondary write-ups:
   - part facts: `datasheet_fetch(url)` + `datasheet_pin_parse`/`datasheet_pin_table`
     for the manufacturer's PDF; `web_search("<MPN> datasheet")` to find it;
   - Altium behavior: `docs_ask(question)` / `docs_search` (offline Altium docs cache),
     then `web_fetch` the official Altium page the docs point to;
   - electrical/correctness questions: the part's own datasheet (absolute max ratings,
     recommended operating conditions, application notes) — follow every claim back to
     the source that owns it.
3. Cross-check numbers against the source text. Never infer a rating, footprint or
   pinout that the source does not state.
4. Capture the findings as a cited summary: claim + source. If the user wants it kept,
   write it with `memory_write(scope="project", content=<findings with source URLs>)`
   and report where it was saved.

## Rules
- Cite every claim to its source (datasheet page/section or docs URL). Unverifiable
  claims are marked "unverified", not asserted.
- Prefer the manufacturer's datasheet over distributor or forum pages.
- If two sources disagree, present both with their provenance and say which is primary.
