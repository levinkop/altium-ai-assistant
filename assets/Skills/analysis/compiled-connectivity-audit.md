# Compiled schematic connectivity audit

description: Verify intended circuit connections against compiled component-pin-to-net membership, including hierarchy, hidden power pins and bus members. Use when connectivity must be proven beyond ERC or visible wires.
requires: schematic-error-analysis, altium-help
tools: project_compile, project_get_violations, sch_get_component, sch_list_nets, sch_list_wires, sch_list_sheets

## Workflow
1. Establish the exact project, sheets and expected connection table: source pin,
   destination pin, net, rail voltage and intentional unconnected pins. Derive it from
   the circuit specification/datasheet; a net name alone is not a connection requirement.
2. Compile the current saved design and inspect all relevant messages. Record failures
   and truncation. Inspect physical pin locations and wiring using schematic-error-analysis.
3. Obtain the compiled netlist or compiled connectivity view using the documented
   procedure for the installed Altium version. Read altium-help before naming commands.
   Current tools do not expose complete compiled pin membership: guide this UI step
   and inspect the resulting data only through available file/view tools or supplied evidence.
4. Compare sets of (sheet instance, component identity, pin number) for every expected
   net. Resolve hierarchical instances, global power names, bus expansion, hidden pins
   and repeated channel designators. Flag unexpected members as possible shorts and
   missing members as opens. Do not equate sheet-local names without checking net scope.
5. Cross-check important pin numbers with the exact package variant. Distinguish an
   intentionally unused pin from an accidental floating input or missing power pin.
6. Report mismatches with expected versus actual membership and evidence location.
   After an authorized correction, recompile and repeat the same membership comparison.

## Completion
Mark each inspected net as verified, mismatched or unverified. An absent netlist reader,
incomplete export or unavailable compiled view leaves that portion unverified.
`sch_list_nets` and a clean ERC result cannot substitute for compiled connectivity.
