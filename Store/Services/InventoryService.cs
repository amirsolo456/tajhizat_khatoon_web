using Microsoft.EntityFrameworkCore;
using Store.Data;

namespace Store.Services;

public sealed class InventoryService(KhatoonDbContext db)
{
    public async Task AdjustAsync(long variantId, long warehouseId, long quantityDelta, string reason, CancellationToken cancellationToken = default)
    {
        if (quantityDelta == 0) throw new ArgumentOutOfRangeException(nameof(quantityDelta));
        if (string.IsNullOrWhiteSpace(reason)) throw new ArgumentException("دلیل تغییر موجودی الزامی است.", nameof(reason));
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var balance = await db.InventoryBalances.SingleOrDefaultAsync(x => x.ProductVariantId == variantId && x.WarehouseId == warehouseId, cancellationToken);
        if (balance is null)
        {
            if (quantityDelta < 0) throw new InvalidOperationException("برای موجودی ثبت‌نشده کاهش موجودی مجاز نیست.");
            balance = new InventoryBalance { ProductVariantId = variantId, WarehouseId = warehouseId, OnHandQuantity = quantityDelta };
            db.InventoryBalances.Add(balance);
        }
        else
        {
            var next = checked(balance.OnHandQuantity + quantityDelta);
            if (next < balance.ReservedQuantity) throw new InvalidOperationException("موجودی فیزیکی نمی‌تواند کمتر از موجودی رزروشده باشد.");
            balance.OnHandQuantity = next;
        }
        db.InventoryTransactions.Add(new InventoryTransaction { ProductVariantId = variantId, WarehouseId = warehouseId, QuantityDelta = quantityDelta, TransactionType = "Adjustment", Reference = reason });
        try { await db.SaveChangesAsync(cancellationToken); await transaction.CommitAsync(cancellationToken); }
        catch (DbUpdateConcurrencyException) { await transaction.RollbackAsync(cancellationToken); throw new InvalidOperationException("موجودی همزمان تغییر کرده است. صفحه را تازه‌سازی و دوباره تلاش کنید."); }
    }
}
