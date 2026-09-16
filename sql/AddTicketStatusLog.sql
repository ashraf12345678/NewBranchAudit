-- ============================================================================
-- Adds the TicketStatusLogs table (per-ticket status history), introduced
-- 2026-09-14 alongside TicketStatusLog (Domain/Entities/TicketStatusLog.cs)
-- and TicketStatusLogConfiguration (Infrastructure/Persistence/Configurations
-- /TicketConfiguration.cs).
--
-- This repo has no EF Core "Migrations" folder yet (see CLAUDE.md's "Known
-- issue" section) -- the dev database was created/updated by some means
-- other than `dotnet ef migrations add` + `Update-Database`, so schema
-- changes are currently applied by hand, one script at a time. This script
-- follows that same pattern for just this one new table.
--
-- Safe to re-run: guarded with an IF NOT EXISTS check, does nothing if the
-- table already exists.
--
-- Run against the same SQL Server database this app's connection string
-- (appsettings.json / user secrets) points at.
-- ============================================================================

IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name = 'TicketStatusLogs')
BEGIN
    CREATE TABLE [dbo].[TicketStatusLogs]
    (
        [Id]          INT             IDENTITY (1, 1) NOT NULL,
        [TicketId]    INT             NOT NULL,
        [Status]      NVARCHAR (20)   NOT NULL,   -- stored as string, same convention as Tickets.Status
        [ChangedById] NVARCHAR (450)  NULL,        -- ASP.NET Identity user id (nullable: system-generated entries)
        [ChangedAt]   DATETIME2 (7)   NOT NULL,
        [Notes]       NVARCHAR (2000) NULL,

        -- BaseEntity columns (Id/CreatedAt/CreatedBy/UpdatedAt/UpdatedBy), same
        -- shape as every other entity table in this schema (e.g. Tickets, Audits)
        [CreatedAt]   DATETIME2 (7)   NOT NULL,
        [CreatedBy]   NVARCHAR (MAX)  NULL,
        [UpdatedAt]   DATETIME2 (7)   NULL,
        [UpdatedBy]   NVARCHAR (MAX)  NULL,

        CONSTRAINT [PK_TicketStatusLogs] PRIMARY KEY CLUSTERED ([Id] ASC),
        CONSTRAINT [FK_TicketStatusLogs_Tickets_TicketId] FOREIGN KEY ([TicketId])
            REFERENCES [dbo].[Tickets] ([Id]) ON DELETE CASCADE
    );

    CREATE NONCLUSTERED INDEX [IX_TicketStatusLogs_TicketId]
        ON [dbo].[TicketStatusLogs] ([TicketId] ASC);

    PRINT 'Created table dbo.TicketStatusLogs.';
END
ELSE
BEGIN
    PRINT 'dbo.TicketStatusLogs already exists -- nothing to do.';
END
GO
