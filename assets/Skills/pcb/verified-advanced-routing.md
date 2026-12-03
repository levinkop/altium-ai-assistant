# Verified differential, dense and length-critical routing

description: Plan and validate difficult routing with obstacles, differential bends, dense escapes and electrical length targets. Use when basic primitive routing cannot establish a valid route on its own.
requires: route-board, high-speed-design, constraint-coverage-audit
tools: pcb_get_component_pins, pcb_net_topology, pcb_list_primitives, pcb_list_diff_pairs, pcb_length_report, pcb_net_length_target, pcb_run_drc, pcb_list_unrouted

## Workflow
1. Establish actual endpoints, branch topology, pair polarity, permitted layers/via
   spans and constraints from the controller and fabricator. Inspect existing routes,
   obstacles, keepouts, board edges and reference-plane continuity.
2. Verify effective rules before choosing widths/gaps. For length/skew constraints,
   distinguish geometric total from the relevant source-to-load electrical path;
   include branches, arcs, vias and package delays when required by the specification.
3. Plan dense escapes and pair transitions from real pad connection points. Inspect
   every transition's spacing, polarity, return path and manufacturability. Do not
   assume a fanout helper avoids obstacles or that arbitrary bends maintain pair gap.
4. Use Altium's documented interactive routing/tuning UI where shove, collision handling
   or general differential bends are required. Basic route helpers create primitives;
   their success does not imply obstacle avoidance, snapping or rule enforcement.
5. For tool-assisted segments, follow route-board's verified endpoint/waypoint workflow.
   Reinspect copper after each bounded change and run the relevant DRC/unrouted checks.
6. Validate pair separation through bends, pads/vias, intra/inter-pair skew and topology.
   Track-sum reports are supporting evidence, not proof of complete electrical delay.
   Use an appropriate solver or timing model when the requirement is electrical.

## Completion
Report verified endpoints, constraints, route/path measurements, DRC and residual opens.
Label unavailable geometry/delay checks explicitly. Never weaken a rule or add meanders
solely to match an incorrect aggregate length measurement.
