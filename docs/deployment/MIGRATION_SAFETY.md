# Existing database: migration reconciliation gate

The two committed migrations are handwritten SQL. They were already used on a
Windows LocalDB database and are intentionally retained byte-for-byte; never
rewrite their identifiers, delete the history, use EnsureCreated, or drop the database.

The repository lacks an EF model snapshot. The SQL schema also differs from the
current model (for example catalog string lengths, FK/index names and some
indices/check constraints). A snapshot alone would conceal those differences.

**Do not scaffold and apply the next migration to the live database yet.**

1. Back up the existing KhatoonEquipmentDb. Restore to a separate disposable
   LocalDB database and confirm the connection string targets that copy.
2. Run `scripts/check-catalog-schema.sql` against the copy and compare the results
   with the committed migration SQL and current DbContext. Record actual columns,
   indices, check constraints, foreign keys, and migration history. Also validate
   rows that could violate proposed future constraints.
3. With the installed EF Core 10 tooling, generate a model snapshot and candidate
   migration in a temporary Git branch/worktree. The first scaffold without a
   snapshot can contain CreateTable operations for existing objects: **do not run
   that scaffold**. Review the generated model against the actual database, align
   table/column/constraint mappings, then retain only a manually reviewed,
   forward-only reconciliation migration with its generated snapshot.
4. Generate the idempotent SQL script, inspect for unintended drops, data updates,
   duplicate creates or changes to Identity columns, and test on the restored copy.
5. Verify the upgraded copy preserves old products, categories, variants, stock,
   Identity users, role membership, and migration history. Verify a fresh empty
   database from the same migrations as well. Only then review application to the
   intended development database.

This stabilization branch intentionally does not generate an unverified snapshot
or add a schema-changing migration. The existing startup behavior continues to
apply the known committed migrations in Development only. Turn off demo seeding
via `Catalog:SeedDemoData=false` before using real catalog data.

Production migrations remain a separately reviewed deployment operation.
