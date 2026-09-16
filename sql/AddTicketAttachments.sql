-- ============================================================================
-- Adds the TicketAttachments table (evidence photos attached when a Branch
-- Manager closes a ticket), introduced 2026-09-15 alongside TicketAttachment
-- (Domain/Entities/TicketAttachment.cs) and TicketAttachmentConfiguration
-- (Infrastructure/Persistence/Configurations/TicketConfiguration.cs).
--
-- This repo has no EF Core "Migrations" folder yet (see CLAUDE.md's "Known
-- issue" section) -- the dev database was created/updated by some means
-- other than `dotnet ef migrations add` + `Update-Database`, so schema
-- changes are currently applied by hand, one script at a time. This script
-- follows the same pattern already used for TicketStatusLogs
-- (sql/AddTicketStatusLog.sql).
--
-- Note: unlike TicketStatusLog, TicketAttachment does NOT inherit BaseEntity
-- (same as the existing AuditAnswerAttachment it mirrors) -- so there are no
-- CreatedAt/CreatedBy/UpdatedAt/UpdatedBy columns here.
--
-- Safe to re-run: guarded with an IF NOT EXISTS check, does nothing if the
-- table already exists.
--
-- Run against the same SQL Server database this app's connection string
-- (appsettings.json / user secrets) points at.
-- ============================================================================

IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name = 'TicketAttachments')
BEGIN
    CREATE TABLE [dbo].[TicketAttachments]
    (
        [Id]         INT             IDENTITY (1, 1) NOT NULL,
        [TicketId]   INT             NOT NULL,
        [FileUrl]    NVARCHAR (1000) NOT NULL,   -- relative URL under wwwroot, e.g. /uploads/audit-attachments/xyz.png
        [UploadedAt] DATETIME2 (7)   NOT NULL,

        CONSTRAINT [PK_TicketAttachments] PRIMARY KEY CLUSTERED ([Id] ASC),
        CONSTRAINT [FK_TicketAttachments_Tickets_TicketId] FOREIGN KEY ([TicketId])
            REFERENCES [dbo].[Tickets] ([Id]) ON DELETE CASCADE
    );

    CREATE NONCLUSTERED INDEX [IX_TicketAttachments_TicketId]
        ON [dbo].[TicketAttachments] ([TicketId] ASC);

    PRINT 'Created table dbo.TicketAttachments.';
END
ELSE
BEGIN
    PRINT 'dbo.TicketAttachments already exists -- nothing to do.';
END
GO
