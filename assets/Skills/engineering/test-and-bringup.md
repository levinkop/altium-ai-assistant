# Test access and staged board bring-up

description: Plan test points, programming/debug access and staged first-power checks from circuit requirements. Use before fabrication or for a practical prototype bring-up plan.
topics: bringup, test, programming, debug, test-points, prototype
requires: engineering-design-basis
tools: sch_get_component, pcb_get_component_pins, pcb_get_net_info, pcb_list_primitives

## Design preparation
1. Identify rails, grounds, reset/enable, boot straps, clocks, programming/debug signals,
   serial diagnostics and critical analog nodes. Verify connector pinout and voltage.
2. Provide actual electrically connected probe pads/headers with assembly-side access,
   probe clearance and a nearby return. Text labels are not electrical test points.
   Avoid long stubs/loading on sensitive or high-speed nodes; use suitable probe methods.
3. Verify programmer power/reference, reset, boot-state behavior and recovery access.
   Check pull resistors and shared-pin loads against exact device documentation.
4. Plan current measurement/isolation links where justified and within requested scope.
   Record expected rail/current/reset/clock observations and permissible tolerances.

## Bring-up plan
Inspect assembly and unpowered shorts first. Use an appropriate current-limited source,
check input protection and rails in stages, then reset/clocks/debug, firmware and individual
interfaces. Define expected readings and stop conditions before energizing a prototype.
Hardware measurements require a person or real instrument integration; this plugin cannot
infer readings from design files or claim that a board has been powered successfully.

## Completion
Distinguish designed test access, CAD connectivity evidence, planned checks and actual
measured results. Store revision, test conditions and unresolved faults for the next run.
