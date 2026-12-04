# Project files and document lifecycle

description: Create, locate, register, save and reopen Altium project documents and libraries without losing project context. Use when creating a project, adding files, organizing project folders or diagnosing missing documents.
tools: get_project_summary, get_project_documents, get_current_project_name, create_project, create_schematic_sheet, create_pcb_document, create_sch_library, create_pcb_library, project_add_document, open_document, save_document, save_all_documents

## Standalone library fast path
For library-only work read the focused library once if it may be the target. Otherwise
create at the user path or documented default and retain the returned absolute path.
Populate and verify named entries immediately. Skip project inventory, membership checks
and project memory when no saved project is involved. A file is not a component.

## Establish the target
1. Read the active project summary and document inventory. Record the full ProjectPath,
   ProjectDirectory and exact paths, document kinds, open state and disk existence.
   An open document is not necessarily a member of the target project. When multiple
   projects are open and the intended project is unclear, resolve it before editing.
2. For a new project use the user-specified destination; if none is given, create a
   dedicated Documents/AI Projects/<project name> directory. Create the project there,
   then re-read the full project path. Do not mix independent designs in a shared root.
3. Plan one actual path per requested document. Relative paths resolve from the project
   directory, including subfolders. Relative paths cannot escape it; use an explicit
   absolute path for another location. Match extension and kind (.SchDoc, .PcbDoc,
   .SchLib, .PcbLib). Preserve explicitly requested external/shared library locations.
   The creation helpers attempt to register libraries when a saved project is selected;
   inspect the result and inventory instead of assuming dependency or membership.

## Create, register and verify
1. Create each required file sequentially. Check the returned absolute path, then read
   the project inventory and confirm the exact document path, kind and disk existence.
   Existing files are opened and registered without overwriting; inspect their identity
   and contents before changing them. Do not create duplicates to hide a registration failure.
2. Keep the same target project throughout creation. Opening a newly created document
   changes focus; if project selection is ambiguous or has changed, stop and identify
   the project instead of adding subsequent documents to a different project.
3. For an existing file, use `project_add_document`, then re-read membership. Creating
   a document in the project directory by itself does not prove project membership.
   If registration succeeds but saving the project fails, report that membership is not
   durable; do not claim the project will reopen with that document.
4. Save the actual project and modified documents using `save_all_documents`. A failure
   or missing closed file needs investigation. `save_document` saves the focused file;
   verify focus and full path before using it. Never use Save As on the wrong document.
5. On reopening, explicitly open the saved project and resolve its documents from the
   current inventory. Use each complete path for subsequent operations, especially when
   names repeat. Re-read focus after opening a different document or child sheet.
6. For hierarchy, load hierarchy-and-buses. Ensure each sheet-symbol file reference
   resolves relative to its parent sheet or uses an absolute path for a different root.
   Verify the symbol reference and child project membership independently.

## Handoff
Report project path and each created/registered document path, distinguishing saved,
open, missing and unsaved project membership. Record durable project-specific decisions
with project memory only after confirming the correct project; global memory belongs to
explicitly global preferences. Do not move or delete user files without a requested scope.
