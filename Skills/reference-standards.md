# Engineering standards and design-for-manufacturing reference

description: Reference data for board fabrication and standards: trace current, clearances, E-series values, board thicknesses, copper weights, via sizes, IPC land patterns. Load when you need a number (current, clearance, standard value) or before a DFM check.

topics: standards, ipc, ipc-2221, ipc-7351, e-series, clearances, copper, trace-current, via, board-thickness, manufacturing, dfm

## When to use
The user asks for a number or rule: "how much current can a 0.5 mm trace carry?", "what clearance?", "standard resistor values", "which board thickness?". Or before running a DFM/manufacturing review. Never guess these numbers - read this skill or the datasheet.

## Trace current (IPC-2221, 1 oz / 35 µm copper, external layer, ~10 C rise)
| Trace width mm (mil) | Current (rule of thumb) |
|---|---|
| 0.25 (10) | ~0.3 A |
| 0.5 (20) | ~0.6 A |
| 1.0 (40) | ~1.2 A |
| 2.0 (80) | ~2.4 A |

- Precise formula (external): I = 0.048 * dT^0.44 * A^0.725, A = width x thickness in mil^2.
- Internal (buried) traces carry roughly HALF the external current for the same width/rise.
- Derate for long runs and hot environments; keep 2x margin for continuous loads.
- Copper weight: 1 oz = 35 um = 1.37 mil. 0.5 oz = 17.5 um, 2 oz = 70 um, 3 oz = 105 um.
- A 0.4-0.5 mm via carries ~1 A; use multiple parallel vias (stitching) for more.

## Clearances (IPC-2221, conductor-to-conductor, external, DC / <50 V)
- IPC Class 2 (standard): 0.2 mm (8 mil) minimum; IPC-2 high-density 0.15 mm (6 mil).
- IPC Class 3 (high reliability): 0.25 mm (10 mil).
- For mains/isolated voltages use the IPC table: 100 V -> 0.5 mm, 200 V -> 1.0 mm, 300 V -> 1.5 mm, 500 V -> 2.5 mm (creepage depends on pollution degree / material group - consult the standard).
- Silkscreen must not overlap pads (0.1 mm min gap typical). Solder mask expansion is normally 0.05-0.1 mm larger than the pad; solder paste is usually the pad size.

## Annular ring and vias
- Annular ring minimum: 0.13 mm (5 mil) standard, 0.076 mm (3 mil) for high-density.
- Via pad = drill + 2 x annular ring (drill 0.3 -> pad 0.6 mm typical).
- Standard drills: 0.2 (8 mil, HD), 0.3 (12 mil), 0.4 (16 mil), 0.5, 0.6, 0.8, 1.0 mm. Smaller drills cost more.
- Via-in-pad: needs plugging/capping for assembly; avoid for 0402 or smaller unless the fab supports it.

## Standard board thicknesses
- 0.8 / 1.0 / 1.2 / 1.6 / 2.0 / 2.4 / 3.2 mm. 1.6 mm is the most common default.
- Stackup dielectrics are typically 0.2 mm (prepreg) or multiples; a 1.6 mm 4-layer board is roughly 0.2/1.2/0.2 (core 1.2 mm) or 4 x 0.35 mm prepreg.

## E-series standard values (multiply by 10^n)
- E24 (5%): 10 11 12 13 15 16 18 20 22 24 27 30 33 36 39 43 47 51 56 62 68 75 82 91.
- E96 (1%): same decades with 96 values; common ones: 100 102 105 107 110 113 115 118 121 124 127 130 133 137 140 143 147 150 154 158 162 165 169 174 178 182 187 191 196 200 205 210 215 221 226 232 237 243 249 255 261 267 274 280 287 294 301 309 316 324 332 340 348 357 365 374 383 392 402 412 422 432 442 453 464 475 487 499 511 523 536 549 562 576 590 604 619 634 649 665 681 698 715 732 750 768 787 806 825 845 866 887 909 931 953 976.
- Use the standard series for the tolerance: E24 for 5%, E96 for 1%. If a user asks for "2 k", pick 2.2 k (E24) or 2.0 k (E96) and confirm.

## IPC-7351 land pattern naming (footprints)
- Format: PACKAGE[-OPTION][-PITCH]-FOOTPRINT-DENSITY, e.g. CAPC0603X60N, RESC0603X40N, SOIC127P600X175-8N.
- Density: N (nominal), L (least material, small), M (most material, large).
- Pads are named 1,2,3... for 2-pin passives pin 1 is the left/down (per datasheet).

## Board edge / manufacturing
- Keep copper 0.3-0.5 mm from the board edge (fab-dependent); route on a 0.5 mm edge keepout.
- Fiducials: 1 mm pad, bare copper, at least 5 mm from the edge, one per corner minimum.
- Minimum track/space by fab: standard 0.15/0.15 mm (6/6 mil), economical 0.2/0.2 mm (8/8 mil).

## Rules
- The exact values depend on the target fab - verify with their DFM/design rules and ask when in doubt.
- Never present a computed engineering number as exact without saying which rule/standard it comes from.
