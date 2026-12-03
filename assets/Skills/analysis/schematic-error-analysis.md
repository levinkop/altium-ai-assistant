# Schematic errors, ERC and connectivity analysis

description: Diagnose schematic compile/ERC findings, hierarchy errors, pin mistakes and suspected opens or shorts. Use for checking circuit connectivity or explaining compile messages.
tools: project_compile, project_get_violations, sch_list_sheets, sch_get_component, sch_list_wires, sch_list_nets, sch_pin_audit

## Workflow
1. Identify all participating sheets and the intended circuit. Compile and capture
   current violations with their total count; increase the result limit as needed.
   Last-compile messages can be stale and compile failure is not a clean ERC result.
2. Check duplicate designators, missing/duplicate/unnamed pins, package variants,
   electrical pin types, hidden power pins and symbol/model identity. Compare critical
   pins with the actual datasheet rather than accepting a library name as evidence.
3. For each suspected connection, read component orientation and actual pin connection
   points, then ordered wire vertices, labels, junctions, ports and power objects.
   Inspect off-grid endpoints and crossings; use edit-verify-loop for coordinate rules.
4. Across sheets, compare sheet-symbol references, child paths, port/sheet-entry names,
   directions, bus labels and net identifier scope. Load hierarchy-and-buses as needed.
5. Review the enabled project error-reporting/connection-matrix settings, No-ERC markers
   and compile masks in the Altium UI if tools cannot read them. Missing diagnostics can
   reflect suppressed checks; never add suppression as a substitute for finding a cause.
6. Compare compiled pin-to-net membership/netlist with the intended circuit. The current
   `sch_list_nets` helper enumerates names, not compiled membership; `sch_pin_audit`
   and a clean compile cannot independently prove all connections. Request the specific
   Altium netlist inspection when unavailable through tools.

## Result
List confirmed circuit errors, ERC configuration concerns and unverified connections
separately. Include exact sheets, pins/nets and the evidence needed to close each item.
Analyze without changing the design unless the task also authorizes repairs.
