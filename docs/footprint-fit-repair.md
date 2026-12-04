# Footprint display, coordinate and latency repair

2026-12-04. Investigated the actual 18:42:40-18:45:13 agent run (153 seconds).
17 tool calls succeeded in creating a symbol and 48 pads, but subsequent graphics used
the wrong coordinate frame. The final screenshot failed while Altium was minimized.

## Root cause and changes

Altium normalizes a saved/reselected library footprint onto its internal editor origin.
The inspected file used origin (1270,1270) mm: pad 1 was at world (1265.75,1272.75) mm,
which correctly means local (-4.25,2.75) mm. PcbLibAddGraphics wrote local coordinates
such as (-3.3,-3.3) directly as world coordinates. Pads and graphics were separated by
about 1270 mm on both axes. Fitting this whole area made the actual footprint effectively
invisible. A pad count alone could not diagnose this defect.

- Library line/rectangle/arc/text/fill and 3D contour coordinates now add the editor
  origin. Bounds derived from existing pads subtract it before constructing local geometry.
- Graphics/model operations select the exact footprint with the verified library selection
  helper; silk/3D bounds use the selected board pads rather than detached component metadata.
- Removed the graphics helper's reference-point reset. Save through the focused editor,
  committing the current board rather than directly serializing library storage.
- Open/creation/graphics completion dispatch PCB:Zoom Action=All (the installed AdvPcb.rcs
  maps this exact command to Fit All Objects). Explicit object extents and padding keep
  all geometry visible in narrow document panes beside the assistant panel.
- Added pcb_lib_get_footprint for actual local pad coordinates, dimensions and world bounds.
- Screenshot capture restores a minimized main window and selects a valid visible process
  window. The engine now supplies successful editor captures as real image attachments.

## Latency

The logged run spent 133189 ms waiting for model responses and 19303 ms in tools.
In particular, generating the 48-pin JSON took 25541 ms and the 48-pad JSON took 40754 ms;
the actual pad creation tool took 1372 ms. Repeated sequential provider turns and verbose
regular geometry dominate this run, rather than SDK pad insertion.

pcb_lib_add_pads now also accepts a compact object with rows. Each row specifies first,
count, optional step, x/y, dx/dy and pad sizes. Four rows represent the exact LQFP48 pad
array; expansion and validation happen locally before editor mutations. Existing explicit
pad arrays remain supported. The tool hint and workflow prefer rows for regular geometry.
No end-to-end speedup claim is made without a fresh model run; the full pad JSON generation
is now avoidable. The symbol pin table still needs source-backed names and electrical types.

## Validation and repaired user asset

A separate validation assembly was loaded into running Altium 24.1.2 without replacing
the locked production plugin. First created a temporary 48-pad library using compact rows,
added graphics, closed/reopened and inspected the real editor. Then repaired the original
STM32F103C8T6_LQFP48 entry in the same user PcbLib using the verified ST geometry and exact
original graphic specifications. The previous file was backed up before replacement.

User library: C:/Users/ilevin/Documents/AI Projects/STM32F103C8T6.PcbLib
Backup: C:/Users/ilevin/Documents/AltiumMCP/checkpoints/footprint-fit-20261204-185147/
Evidence: C:/Users/ilevin/Documents/AltiumMCP/screenshots/stm32-footprint-repaired.png

After closing/reopening, all 48 pad names, local centers and copper dimensions match the
original verified source data. The image shows all four rows, pin-1 bevel and courtyard
centered together with visible margins. The temporary validation library was closed.
The user library is left open and saved. Production plugin changes require restart/deploy.

Release build passed without warnings/errors. Contract suite: 58 packaged skills,
231 tools, 194 regression checks. Compact-row tests cover exact numbering, row directions,
size orientation, legacy arrays and invalid input rejection. Installer configuration tests:
115 byte-preservation cases. Live validation does not establish full pad-stack, DRC,
silkscreen clearance or production release compliance.
