# New project kickoff

description: Start a new board from a clean slate: project structure, sheet layout, default rules and net classes, board outline, stackup and memory. Use when the user says "new project", "start a board", "create a design for X".

topics: kickoff, new-project, template, stackup, netclass, start, setup

requires: grill-design, edit-verify-loop, project-files

## When to use
The user wants a new project/board created. Run the requirements interview first (grill-design) unless the requirements are already concrete.

## Steps
1. Confirm the requirements are settled (grill-design if not): board purpose, outline, layers, power, interfaces. Ask the user for the missing essentials - do not invent the outline or layer count.
2. Read project-files. Choose a dedicated project directory beneath the user-selected parent;
   when no parent is specified use Documents/AI Projects/<project name>. Call
   `create_project(projectName, directory)` with that full directory. Record the returned
   absolute project path and check `get_project_summary` before creating documents.
3. Create requested schematic sheets using paths relative to that project directory (or
   explicit full paths); use functional names such as Power.SchDoc and MCU.SchDoc.
   Create only sheets justified by the request, and keep a path/membership inventory.
4. Create the PCB: `create_pcb_document(fullPath)`. Create and verify documents sequentially: after each call check `get_project_documents` for the exact path and kind. If creation or registration fails, stop and report the error; never assume an open or named document exists on disk or belongs to the project, and do not retry the same call repeatedly.
5. Read `get_board_info` and `pcb_get_outline_vertices` before setting the outline. Call `pcb_set_board_outline` with width and height to anchor the lower-left corner at the current origin. Explicit center and polygon coordinates are offsets from that origin. For example, origin (94, 77) and 10 x 30 mm gives absolute corners (94,77) through (104,107). Do not reset or move the origin. Verify the absolute corners with `pcb_get_outline_vertices` and dimensions with `pcb_get_board_shape` or `get_board_info`, allowing only coordinate-rounding tolerance. A success message alone does not verify the board. If readback differs, stop outline edits and report actual dimensions and failed verification; do not repeatedly retry or delete regions or other objects as an experiment.
   After setting the outline, refresh the PCB editor so Altium displays the rebuilt shape: focus the PCB document with `open_document`, then call `run_command(cmdId="PCB:Zoom", cmdParams="Action=Redraw")`. `pcb_set_board_outline` rebuilds the outline itself; the redraw refreshes its display. Check the command result and report any refresh failure separately from the geometry verification.
6. Set up rules and net classes (rules-setup): base clearance/width, Power class, high-speed class as needed. Do it before placing parts so DRC is meaningful.
7. Place and connect requested schematic components using the schematic-placement workflow in `edit-verify-loop`. Use electrically justified nets; ask for the intended circuit if connections are ambiguous. Verify connectivity before transferring to PCB.
8. Save everything: `save_all_documents`, or explicitly focus each document with
   `open_document` before `save_document`. The latter saves only the focused document.
   Verify project membership and saved files; opening a document alone does not add it
   to the project. Use `pcb_get_layer_stack` to verify the requested layer count and
   stackup; setting a board outline does not configure layers.
9. Record the decisions in memory: `memory_write(scope="project", content=<decisions>)` - outline, layers, classes, rules, interfaces. Later sessions reload with `memory_read`.
10. Hand back a short summary: project path, sheets, outline, layer count, what the user should confirm next.

## Rules
- The board outline, layer count and power architecture are user decisions - ask, never assume (grill-design).
- Set the rules before layout so DRC protects you from the start.
- Always save the documents and persist decisions to memory - a new session must be able to continue.
