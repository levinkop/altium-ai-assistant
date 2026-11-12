# New project kickoff

description: Start a new board from a clean slate: project structure, sheet layout, default rules and net classes, board outline, stackup and memory. Use when the user says "new project", "start a board", "create a design for X".

topics: kickoff, new-project, template, stackup, netclass, start, setup

requires: grill-design

## When to use
The user wants a new project/board created. Run the requirements interview first (grill-design) unless the requirements are already concrete.

## Steps
1. Confirm the requirements are settled (grill-design if not): board purpose, outline, layers, power, interfaces. Ask the user for the missing essentials - do not invent the outline or layer count.
2. Create the project: `create_project(projectName, directory)` (empty directory = Documents folder).
3. Create a schematic sheet per functional block (power, MCU, interfaces, analog) with `create_schematic_sheet(fullPath)`; name them clearly (Power.SchDoc, MCU.SchDoc, ...).
4. Create the PCB: `create_pcb_document(fullPath)`.
5. Set the board outline early: `pcb_set_board_outline(width_mm, height_mm)` (or points polygon) - components stay inside it.
6. Set up rules and net classes (rules-setup): base clearance/width, Power class, high-speed class as needed. Do it before placing parts so DRC is meaningful.
7. Add the default rails as net labels / power ports on the Power sheet (sch_add_power_port) - the real components come later.
8. Save everything: `save_document` for each open document.
9. Record the decisions in memory: `memory_write(scope="project", content=<decisions>)` - outline, layers, classes, rules, interfaces. Later sessions reload with `memory_read`.
10. Hand back a short summary: project path, sheets, outline, layer count, what the user should confirm next.

## Rules
- The board outline, layer count and power architecture are user decisions - ask, never assume (grill-design).
- Set the rules before layout so DRC protects you from the start.
- Always save the documents and persist decisions to memory - a new session must be able to continue.
