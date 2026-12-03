# DbLib component database maintenance

description: Inspect and maintain component records in DbLib/SVNDbLib databases, including parameters and library references. Use for database-backed part catalogs and scoped record updates.
requires: edit-verify-loop
tools: cmp_db_tables, cmp_db_schema, cmp_db_query, cmp_db_add, cmp_db_update, cmp_db_delete

## Workflow
1. Identify the actual DbLib/SVNDbLib, backing data source and intended table.
   Read tables and schema before constructing filters or changes. Do not assume column
   names, primary keys or that MPN uniquely identifies a package variant.
2. Query the exact candidate rows and inspect part keys, manufacturer, lifecycle,
   symbol/footprint paths and configured field mappings in the DbLib. Verify referenced
   library entries exist using library-audit; a nonempty string is not a resolving link.
3. Prepare the minimum record change with source-backed values. Preview update/delete
   with the tool's dry_run option and inspect affected rows. Narrow unexpectedly broad
   predicates before executing. For additions, check duplicate keys first.
4. Back up the backing database using its supported mechanism before risky writes.
   A project checkpoint need not include an external database; make that scope explicit.
5. Execute authorized changes and requery by the stable record key. Confirm affected-row
   count, values and model references. Database tools do not automatically refresh placed
   schematic components; use Altium's documented database-update workflow and revalidate.

## Limits
OleDb provider availability/bitness and database permissions affect access. SVNDbLib
records do not imply that source-control commits occurred. Workspace/Altium 365 managed
components, lifecycle releases and cloud permissions are separate APIs and workflows.
