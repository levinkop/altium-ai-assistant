# Agent skills and SDK contract audit

Date: 2026-11-12.

## Scope and result

All 26 workflow files under Skills were read. Their tool references, tools metadata,
named example arguments and required-skill references were checked against the built
MCP catalog: 226 tools and 269 inline tool references. The relevant schematic,
library, project, outline and routing implementations were inspected against the
available SDK signatures and the reference pages below.

This is a source and contract audit, not certification against all Altium SDK
documentation or all Altium versions. No running Altium process was available for
editor integration tests. A successful build cannot prove document registration,
electrical connectivity, undo, ECO execution, routing legality or library resolution.

## Corrected defects

- Schematic wire, bus and library polyline writers used zero-based vertex indices.
  They now share a one-based writer and check each stored point before adding the
  object. Wire updates preserve the existing object/UniqueId and use robot messages.
- Point parsing previously skipped malformed rows and converted null coordinates to
  zero. It now rejects invalid rows, nonnumeric/nonfinite values and out-of-range
  coordinates instead of creating a different path.
- Wire readback previously returned location/count only. It now returns every ordered
  vertex and start/end coordinates, reports incomplete geometry, and supports a
  UniqueId filter. Newly created wires return their UniqueId. Agent result budgets
  were raised for wire and symbol/component inspection.
- Library footprint links passed the wrong entity/file-kind arguments to
  AddDataFileLink. Schematic footprint assignment stored a path as a description
  instead of a data-file link. Both now share model configuration using
  AddDataFileLink(footprintName, libraryPath, "PCBLIB"). Model configuration errors
  propagate; component readback exposes data-file links.
- BOM/library/symbol workflows incorrectly used a Footprint text parameter as a model
  link. They now use sch_set_footprint and require model inspection.
- The documented sch_add_no_erc tool was registered as sch_add_no_e_r_c. Registration
  now matches the documented name and existing ECO operation.
- Invalid port directions silently became unspecified; assignment failures were
  logged and ignored. Port and sheet-entry directions are validated and assignment
  failures are reported. Sheet-entry sides use the SDK enum.
- Project creation reported success when Altium could not open/focus the project.
  These paths now report errors and focus is checked before success is reported.
- PCB update counted components only after dispatching the update command and blocked
  the UI thread with Sleep. It now captures the baseline first and reports dispatch
  as unverified completion, requiring ECO and connectivity/alignment checks.
- Outline input now rejects repeated vertices, zero area, nonfinite/out-of-range
  coordinates and intersections of nonadjacent edges. A repeated closing vertex is
  normalized. Existing vertex readback remains required.
- Routing validates all waypoints and signal-layer names before editing, checks that
  layers exist in the stack, preserves inherited layers, and avoids zero-length
  tracks at same-coordinate layer transitions. It reports partial construction.
  Track widths and via geometry receive basic validation.
- Differential pair offsets used gap as center spacing, producing too little edge
  clearance. Center spacing is now width + gap. The old arbitrary-bend approximation
  could not preserve spacing, so the helper rejects bent centerlines and explicitly
  supports straight Top-layer sections only. Pad escapes remain separate work.
- Routing cleanup no longer treats same-coordinate tracks on different nets or with
  different widths as duplicates.
- Instructions no longer equate a successful edit, clean pin audit, list of net names
  or empty findings list with proven electrical connectivity.
- Workflows now explain radial fanout limitations, actual rule priority, focused-file
  saving, explicit parent/child sheet paths, variant-output verification, and disk
  checkpoint limitations. Diagnosis minimizes a separate copy instead of deleting
  objects from the original project.
- DFM advice no longer recommends shrinking the outline to improve copper clearance
  or treats text as an electrical test point.
- Engineering references no longer assign universal clearance by IPC product class.
  The current table now matches its stated legacy formula; the E24 2.0 kohm example,
  copper squares calculation, USB3 impedance guidance and MOSFET gate-drive guidance
  were corrected. These remain engineering starting points, not normative standards.
- System instructions now allow repeated verification reads, completion of multi-step
  tasks, small verified batches, and explicit disclosure of verification gaps.

## Skills reviewed

Creation and editing: project-kickoff, symbol-from-datasheet,
footprint-from-datasheet, hierarchy-and-buses, edit-verify-loop, route-board,
rules-setup, library-audit.

Engineering and release: reference-standards, electrical-calc, component-selection,
high-speed-design, power-design, dfm-check, design-review, fab-release, variants,
review-bom, bom-enrich.

Diagnosis and collaboration: diagnose-design-issue, review-and-fix, research,
design-spec, handoff, grill-design, wait-what.

Passing the catalog audit means names and checked examples resolve; it does not mean
every instruction or engineering heuristic has been proven against a normative source.

## Validation

Build only, using the unsigned AD17 references required for universal deployment:

```powershell
dotnet build AI.Assistant.sln -c Release -p:InstallAllAltium=false -p:AltiumSDKPath=C:\GIT\altium-ai-assistant\SDK\AD17
powershell -NoProfile -ExecutionPolicy Bypass -File tools\Test-AgentContracts.ps1
```

Compile comparison with the locally available Current SDK in a separate output:

```powershell
dotnet build AI.Assistant.sln -c Release -p:InstallAllAltium=false -p:AltiumSDKPath=C:\GIT\altium-ai-assistant\SDK\Current -p:OutputPath=bin\SdkCurrentCheck\ -p:IntermediateOutputPath=obj\SdkCurrentCheck\
powershell -NoProfile -ExecutionPolicy Bypass -File tools\Test-AgentContracts.ps1 -BuildOutput bin\SdkCurrentCheck -SdkPath SDK\Current
```

Both builds: zero errors and warnings. Both test runs: 26 skills, 269 tool references,
226 registered tools, 37 regression checks passed. SDK proxies check vertex indexing,
readback failure handling and footprint-link arguments; other checks cover malformed
geometry, board outlines, routing layers, port directions and documented tool names.
These proxies do not simulate Altium's native implementation.

The working tree already contained unrelated edits, including build/install behavior.
The first build triggered its existing installer target, which failed because it
requires elevation. Subsequent builds explicitly disabled it. No successful deployment,
commit or restart of Altium was performed. The Current SDK build is a compile check,
not a universal deployment package; use the explicitly built AD17 Release output.

## Remaining integration gates

Run these on a disposable project in each supported Altium version. Record tool inputs,
readbacks, saved files and compiler/DRC reports. Any unavailable check is UNKNOWN.

1. Create/focus/save a project; create SchDoc, PcbDoc, SchLib and PcbLib; verify actual
   file kinds, paths, project membership and persistence after closing/reopening.
2. Build a known symbol and footprint from a manufacturer drawing. Verify pin numbers,
   electrical types, hidden/multi-part pins, package view, pad numbers, dimensions,
   origin and a resolvable current PCBLIB link. Transfer through ECO and verify pads.
3. Place symbols at nonzero coordinates; repeat with rotations and mirrors. Verify
   actual electrical pin endpoints in sheet coordinates. The current pin read tools
   do not provide a certified transform/endpoint contract for every symbol form.
4. Wire two pins with a bent path; re-read all vertices; update it and check UniqueId,
   undo/redo, save/reopen. Add a junction, label, power port and input/output ports.
   Verify the intended pin-to-net membership from Altium's compiled netlist.
5. Connect a parent sheet entry to a matching child port using explicit sheet paths;
   test mismatched names and bus members. Verify hierarchy scope and compiled nets.
   sch_list_nets currently enumerates names, not compiled electrical membership.
6. Set a rectangle at a known nonzero origin and a concave polygon. Verify ordered
   board-outline segments, dimensions, area, containment and save/reopen. Explicit
   center (0,0) remains ambiguous with the existing default-anchor API; use polygon
   points when that center is intended. Arc outline fidelity needs separate checks.
7. Apply schematic changes through ECO. Verify component unique links, footprints,
   pad-to-net assignments and removals; matching component counts are insufficient.
8. Route a known net on Top/Bottom with a layer transition; verify track/via nets,
   via span, pad contact, board containment, keepouts, widths and clearances. Routing
   helpers construct primitives and do not provide shove or obstacle avoidance.
9. Verify a straight differential section's edge gap and both pad escapes. Curved
   sections, length matching and propagation delay require dedicated verification;
   the track-sum report does not include all arcs, branches or electrical delays.
10. Check undo/redo, dirty flags, editor refresh and save/reopen after every mutation
    family. Exercise failure midway through a batch; batch execution is not guaranteed
    atomic and disk checkpoints do not include unsaved editor state.
11. Verify ERC/DRC actually executed with enabled, appropriate rules. Some existing
    iterator/read helpers log errors and return empty or partial data; absence of
    returned violations alone cannot certify a clean design.
12. Verify output jobs and variant-aware BOM/pick-and-place against actual files,
    including fitted quantities and resolved alternate components.

Universal claims such as "always without errors" remain unsupported until these
checks pass on the intended host versions, and still cannot guarantee arbitrary
LLM decisions or unspecified circuits. Manufacturing rules, datasheet interpretation
and controlled-impedance analysis require their own authoritative inputs.

## Sources consulted

- [Official schematic design-object interfaces](https://www.altium.com/documentation/altium-dxp-developer/schematic-api-design-objects-interfaces-reference):
  ISch_Polygon, ISch_Wire, ISch_Port, ISch_Implementation and ISch_ModelDatafileLink.
  AddDataFileLink is documented as (anEntityName, aLocation, aFileKind).
- [Official schematic system interfaces](https://www.altium.com/documentation/altium-dxp-developer/schematic-api-system-interfaces-reference).
- [Official PCB design-object interfaces](https://www.altium.com/documentation/altium-dxp-developer/pcb-api-design-objects-interfaces-reference).
- [Official PCB system interfaces](https://www.altium.com/documentation/altium-dxp-developer/pcb-api-system-interfaces-reference).
- Local SDK/AD17 and SDK/Current assembly metadata and compilation checks. Signatures
  validate member availability; they do not document every native behavioral contract.
- [Community AddWireStubsSch example](https://github.com/Altium-Designer-addons/scripts-libraries/blob/master/Scripts%20-%20SCH/AddWireStubsSch/AddWireStubsSch-Form.pas):
  corroborates one-based schematic vertices. This is a community example, not an
  official Altium guarantee; the official vertex entry gives signatures without a
  populated indexing explanation. Confirm indexing in the host integration gate.

No complete SDK manual set, licensed IPC/IEC text, or manufacturer-specific design
requirements were available. This report does not claim to have verified those sources.
