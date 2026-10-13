-- 2026-10-13: the user's own «مهامي» columns (TaskColumns + WorkTasks.ColumnId). Migration 20261013120657_AddTaskColumns.
-- Run AFTER AddTaskBoard.sql, with sqlcmd -I (the filtered unique index needs QUOTED_IDENTIFIER ON):
--   sqlcmd -S <server> -d <db> -I -i AddTaskColumns.sql
-- Idempotent (generated with dotnet ef migrations script --idempotent). No data step: everyone's three default
-- columns are created the first time they open «المهام».

BEGIN TRANSACTION;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261013120657_AddTaskColumns'
)
BEGIN
    ALTER TABLE [WorkTasks] ADD [ColumnId] int NULL;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261013120657_AddTaskColumns'
)
BEGIN
    CREATE TABLE [TaskColumns] (
        [Id] int NOT NULL IDENTITY,
        [UserId] nvarchar(450) NOT NULL,
        [Name] nvarchar(60) NULL,
        [Kind] nvarchar(20) NOT NULL DEFAULT N'Pending',
        [Position] float NOT NULL,
        [IsActive] bit NOT NULL DEFAULT CAST(1 AS bit),
        [CreatedAt] datetime2 NOT NULL,
        [CreatedBy] nvarchar(max) NULL,
        [UpdatedAt] datetime2 NULL,
        [UpdatedBy] nvarchar(max) NULL,
        CONSTRAINT [PK_TaskColumns] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_TaskColumns_AspNetUsers_UserId] FOREIGN KEY ([UserId]) REFERENCES [AspNetUsers] ([Id]) ON DELETE NO ACTION
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261013120657_AddTaskColumns'
)
BEGIN
    CREATE INDEX [IX_WorkTasks_ColumnId] ON [WorkTasks] ([ColumnId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261013120657_AddTaskColumns'
)
BEGIN
    CREATE INDEX [IX_TaskColumns_UserId_IsActive_Position] ON [TaskColumns] ([UserId], [IsActive], [Position]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261013120657_AddTaskColumns'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [IX_TaskColumns_UserId_Kind] ON [TaskColumns] ([UserId], [Kind]) WHERE [Name] IS NULL AND [IsActive] = 1');
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261013120657_AddTaskColumns'
)
BEGIN
    ALTER TABLE [WorkTasks] ADD CONSTRAINT [FK_WorkTasks_TaskColumns_ColumnId] FOREIGN KEY ([ColumnId]) REFERENCES [TaskColumns] ([Id]) ON DELETE NO ACTION;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261013120657_AddTaskColumns'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261013120657_AddTaskColumns', N'8.0.8');
END;
GO

COMMIT;
GO

