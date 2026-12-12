using System.Data;
using BranchAudit.Application.Inventory;
using BranchAudit.Application.Sales;
using BranchAudit.Domain.Common;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;

namespace BranchAudit.Infrastructure.Services;

/// <summary>
/// 2026-11-22: Inventory — the ledger (see <see cref="IStockLedgerService"/>). Scoped (one per request, same DbContext as
/// the caller), so the caller's changes and the movements land in the same SaveChanges / transaction.
/// </summary>
public class StockLedgerService : IStockLedgerService
{
    private readonly ApplicationDbContext _context;
    private readonly SalesOptions _salesOptions;

    public StockLedgerService(ApplicationDbContext context, IOptions<SalesOptions> salesOptions)
    {
        _context = context;
        _salesOptions = salesOptions.Value;
    }

    /// <summary>2026-11-28: the business day now — THE Sales rule (SalesBusinessDay + Sales:NightShiftCutoffHour).</summary>
    private DateOnly BusinessToday => SalesBusinessDay.For(AppClock.Now, _salesOptions.NightShiftCutoffHour);

    public Task<IDbContextTransaction> BeginAsync(CancellationToken ct) =>
        _context.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

    public async Task<int> MainWarehouseIdAsync(CancellationToken ct) =>
        await _context.StockLocations.AsNoTracking()
            .Where(l => l.Kind == StockLocationKind.Warehouse && l.IsActive)
            .OrderBy(l => l.Id)
            .Select(l => l.Id)
            .FirstAsync(ct);

    public async Task<int> BranchLocationIdAsync(int branchId, CancellationToken ct)
    {
        RequireTransaction();
        var id = await _context.StockLocations.Where(l => l.BranchId == branchId).Select(l => (int?)l.Id).FirstOrDefaultAsync(ct);
        if (id is int existing)
            return existing;

        var branch = await _context.Branches.AsNoTracking().Where(b => b.Id == branchId).Select(b => new { b.Name }).FirstAsync(ct);
        var location = new StockLocation { Name = branch.Name, Kind = StockLocationKind.Branch, BranchId = branchId, CreatedAt = DateTime.UtcNow };
        _context.StockLocations.Add(location);
        await _context.SaveChangesAsync(ct); // unique (BranchId) — a concurrent first receipt of the same branch fails here
        return location.Id;
    }

    public async Task<List<StockMovement>> PostAsync(IReadOnlyList<StockPosting> postings, string userId, CancellationToken ct)
    {
        RequireTransaction();
        var now = DateTime.UtcNow;
        var today = BusinessToday;
        var movements = new List<StockMovement>();
        // Rows already read / added in this call (an item posted twice must hit the same row, even a not-yet-saved one).
        var touched = new Dictionary<(int Location, int Item), StockBalance>();
        var startQty = new Dictionary<(int Location, int Item), decimal>();
        var dates = new BusinessDateResolver(_context);

        foreach (var p in postings)
        {
            CheckSign(p);

            // UPDLOCK + HOLDLOCK: the row (or the gap where it would be) stays locked until commit, so a second shipment of
            // the same item waits here and then sees the reduced quantity.
            if (!touched.TryGetValue((p.LocationId, p.ItemId), out StockBalance? balance))
            {
                balance = await _context.StockBalances
                    .FromSqlInterpolated($"SELECT * FROM [StockBalances] WITH (UPDLOCK, HOLDLOCK) WHERE [LocationId] = {p.LocationId} AND [ItemId] = {p.ItemId}")
                    .FirstOrDefaultAsync(ct);
                startQty[(p.LocationId, p.ItemId)] = balance?.Quantity ?? 0m;
            }

            var current = balance?.Quantity ?? 0m;
            var after = current + p.Quantity;

            if (balance is null)
            {
                balance = new StockBalance { LocationId = p.LocationId, ItemId = p.ItemId, Quantity = after, UpdatedAt = now };
                _context.StockBalances.Add(balance);
            }
            else
            {
                balance.Quantity = after;
                balance.UpdatedAt = now;
            }

            touched[(p.LocationId, p.ItemId)] = balance;

            var movement = new StockMovement
            {
                ItemId = p.ItemId, LocationId = p.LocationId, Quantity = p.Quantity, BalanceAfter = after, Type = p.Type,
                StockRequestId = p.StockRequestId, Reference = Trim(p.Reference, 100), Note = Trim(p.Note, 500),
                BusinessDate = await dates.ResolveAsync(p.LocationId, p.BusinessDate ?? today, ct),
                BranchInventoryDayId = p.BranchInventoryDayId, StockTransferId = p.StockTransferId, ReversalOfId = p.ReversalOfId,
                UserId = userId, CreatedAt = now
            };
            _context.StockMovements.Add(movement);
            movements.Add(movement);
        }

        // Never negative — checked on each balance after the whole call (it fails, it never goes negative; nothing saved).
        foreach (var (key, balance) in touched)
            if (balance.Quantity < 0)
            {
                var start = startQty[key];
                throw new InsufficientStockException(key.Item, start, start - balance.Quantity);
            }

        return movements;
    }

    /// <summary>
    /// 2026-11-28: the business day of a movement. Warehouse: the given day. Branch location: a day the branch already
    /// CLOSED («جرد اليوم») never gets a new movement — it moves to the next business day that is not closed (so a closed
    /// snapshot never changes). Read inside the Serializable transaction, so a concurrent close waits for it.
    /// </summary>
    private sealed class BusinessDateResolver
    {
        private readonly ApplicationDbContext _context;
        private readonly Dictionary<int, int?> _branchOfLocation = new();
        private readonly Dictionary<int, HashSet<DateOnly>> _closedByBranch = new();

        public BusinessDateResolver(ApplicationDbContext context) => _context = context;

        public async Task<DateOnly> ResolveAsync(int locationId, DateOnly day, CancellationToken ct)
        {
            if (!_branchOfLocation.TryGetValue(locationId, out var branchId))
            {
                branchId = await _context.StockLocations.Where(l => l.Id == locationId).Select(l => l.BranchId).FirstOrDefaultAsync(ct);
                _branchOfLocation[locationId] = branchId;
            }
            if (branchId is not int b)
                return day;

            if (!_closedByBranch.TryGetValue(b, out var closed))
            {
                closed = (await _context.BranchInventoryDays
                    .Where(d => d.BranchId == b && d.Status == BranchInventoryDayStatus.Closed && d.BusinessDate >= day)
                    .Select(d => d.BusinessDate).ToListAsync(ct)).ToHashSet();
                _closedByBranch[b] = closed;
            }
            while (closed.Contains(day))
                day = day.AddDays(1);
            return day;
        }
    }

    private void RequireTransaction()
    {
        if (_context.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Stock ledger writes must run inside IStockLedgerService.BeginAsync's transaction.");
    }

    private static void CheckSign(StockPosting p)
    {
        if (decimal.Round(p.Quantity, 3) != p.Quantity)
            throw new ArgumentException("Stock quantities have at most 3 decimals.", nameof(p));
        // +1 = an inflow type, −1 = an outflow type, 0 = either sign (≠ 0).
        var sign = p.Type switch
        {
            StockMovementType.SupplierReceipt or StockMovementType.RequestReceipt or StockMovementType.TransferIn => 1,
            StockMovementType.Wastage or StockMovementType.RequestShipment or StockMovementType.BranchSale
                or StockMovementType.WastageOverStock or StockMovementType.WastageOverProduction or StockMovementType.ExternalDamage
                or StockMovementType.InternalDamage or StockMovementType.TransferOut => -1,
            StockMovementType.Adjustment or StockMovementType.CountAdjustment or StockMovementType.OpeningBalance => 0,
            _ => throw new ArgumentException($"Unknown movement type {p.Type}.", nameof(p))
        };
        if (p.ReversalOfId is not null)
            sign = -sign; // a reversal carries the opposite sign of its type
        var ok = p.Quantity != 0 && (sign == 0 || Math.Sign(p.Quantity) == sign);
        if (p.Type == StockMovementType.Adjustment && string.IsNullOrWhiteSpace(p.Note))
            ok = false;
        if (!ok)
            throw new ArgumentException($"Invalid {p.Type} posting of {p.Quantity}.", nameof(p));
    }

    private static string? Trim(string? s, int max)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Trim();
        return s.Length > max ? s[..max] : s;
    }
}
