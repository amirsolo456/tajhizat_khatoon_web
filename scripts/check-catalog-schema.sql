-- Read-only inspection. Execute against the intended database in SSMS.
-- Does not create, drop, migrate, or modify any objects or data.
SELECT DB_NAME() AS DatabaseName, SERVERPROPERTY('ProductVersion') AS SqlVersion;

IF OBJECT_ID(N'dbo.__EFMigrationsHistory', N'U') IS NOT NULL
    SELECT MigrationId, ProductVersion FROM dbo.__EFMigrationsHistory ORDER BY MigrationId;
ELSE
    SELECT N'Migration history not found; stop and inspect before migrating.' AS Warning;

SELECT t.name AS TableName, c.column_id, c.name AS ColumnName, ty.name AS DataType,
       c.max_length, c.precision, c.scale, c.is_nullable, c.is_identity, dc.definition AS DefaultDefinition
FROM sys.tables t
JOIN sys.schemas s ON s.schema_id = t.schema_id
JOIN sys.columns c ON c.object_id = t.object_id
JOIN sys.types ty ON c.user_type_id = ty.user_type_id
LEFT JOIN sys.default_constraints dc ON dc.object_id = c.default_object_id
WHERE s.name = N'dbo'
ORDER BY t.name, c.column_id;

SELECT t.name AS TableName, i.name AS IndexName, i.is_unique, i.is_primary_key,
       i.filter_definition, ic.key_ordinal, c.name AS ColumnName
FROM sys.tables t
JOIN sys.schemas s ON s.schema_id = t.schema_id
JOIN sys.indexes i ON i.object_id = t.object_id AND i.index_id > 0
JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id
JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
WHERE s.name = N'dbo'
ORDER BY t.name, i.name, ic.key_ordinal;

SELECT OBJECT_NAME(parent_object_id) AS TableName, name AS ConstraintName, definition, is_disabled, is_not_trusted
FROM sys.check_constraints WHERE SCHEMA_NAME(schema_id) = N'dbo';

SELECT OBJECT_NAME(parent_object_id) AS TableName, name AS ForeignKeyName,
       OBJECT_NAME(referenced_object_id) AS ReferencedTable,
       delete_referential_action_desc, is_disabled, is_not_trusted
FROM sys.foreign_keys WHERE SCHEMA_NAME(schema_id) = N'dbo';
